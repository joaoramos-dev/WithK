using WithK.Application.Abstractions;
using WithK.Application.Pipeline.Context;
using WithK.Domain.Classification;
using WithK.Domain.Cleanup;
using WithK.Domain.Files;
using WithK.Domain.Fingerprinting;

namespace WithK.Application.Cleanup;

/// <summary>
/// As condições para um arquivo poder sair, sobre uma foto atual do sistema. A revisão e a execução usam as mesmas:
/// não há caminho mais curto na hora de mover.
/// </summary>
internal sealed class RemovalCheck(IFileHolder holder, PreparedContext context, AnalysisScope scope)
{
    /// <summary>A aplicação dona da regra está aberta agora, ou um programa aberto usa a pasta do item.</summary>
    public bool IsOwnerRunning(ItemFacts facts) =>
        (facts.Verdict.CatalogRuleId is { } id && context.Policy.FindRule(id)?.IsRunning(context.System) == true)
        || (facts.IsFromCatalog && context.Policy.IsUsedByProcess(facts.Path))
        // A sugestão valeu porque os navegadores abertos foram conferidos: sem poder repetir isso, a pasta fica.
        || (facts.IsThrowawayProfile && !context.Policy.BrowserFoldersKnown);

    /// <summary>Condições que dependem só do caminho.</summary>
    /// <param name="catalogRuleId">Regra que liberou o item na análise; precisa ser a mesma agora.</param>
    public RemovalRefusal? Path(string path, FileAttributes attributes, string? catalogRuleId)
    {
        if (PathSafety.Problem(path) is not null || !scope.Contains(path))
            return RemovalRefusal.OutOfScope;
        var verdict = context.Policy.Evaluate(path, attributes);
        if (verdict.IsProtected)
            return RemovalRefusal.Protected;
        return string.Equals(verdict.CatalogRuleId, catalogRuleId, StringComparison.OrdinalIgnoreCase) ? null : RemovalRefusal.RuleChanged;
    }

    /// <summary>Prende o arquivo e confere tudo por ele. Quem recebe o arquivo o libera.</summary>
    /// <param name="stamp">O que a análise viu. Null quando <paramref name="identity"/> basta.</param>
    /// <param name="links">Quantos caminhos deste mesmo arquivo a análise conhece.</param>
    public HoldResult Hold(string path, FileStamp? stamp, FileIdentity? identity, int links, string? catalogRuleId)
    {
        // Antes de abrir: um caminho protegido ou fora do escopo nem é tocado.
        if (Path(path, FileAttributes.Normal, catalogRuleId) is { } early)
            return HoldResult.Fail(early);
        var held = holder.Hold(path, HoldMode.Move);
        if (held.File is not { } file)
            return held;
        if (Refusal(file, path, stamp, identity, links, catalogRuleId) is not { } refusal)
            return held;
        file.Dispose();
        return HoldResult.Fail(refusal);
    }

    /// <summary>Prende uma cópia que ficará. Ela pode estar em local protegido, mas não pode ser um link.</summary>
    public static HoldResult Keep(IFileHolder holder, PlannedFile copy)
    {
        var held = holder.Hold(copy.Path, HoldMode.Keep);
        if (held.File is not { } file || (IsSamePath(file.FinalPath, copy.Path) && file.Identity.SameContentStamp(copy.Identity)))
            return held;
        file.Dispose();
        return HoldResult.Fail(RemovalRefusal.Changed);
    }

    private RemovalRefusal? Refusal(IHeldFile file, string path, FileStamp? stamp, FileIdentity? identity, int links, string? catalogRuleId)
    {
        if (!IsSamePath(file.FinalPath, path))
            return RemovalRefusal.Link;
        if ((stamp is null && identity is null)
            || (stamp is { } s && file.Stamp != s)
            || (identity is { } i && !file.Identity.SameContentStamp(i)))
            return RemovalRefusal.Changed;
        if (file.Identity.LinkCount != links)
            return RemovalRefusal.OtherLinks;
        return Path(path, file.Attributes, catalogRuleId);
    }

    private static bool IsSamePath(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
}
