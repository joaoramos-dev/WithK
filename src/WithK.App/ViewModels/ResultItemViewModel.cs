using WithK.App.Design;
using WithK.Domain.Classification;
using WithK.Domain.Protection;
using WithK.Domain.Risk;

namespace WithK.App.ViewModels;

/// <summary>Um item da lista. Só apresenta o que a análise decidiu.</summary>
public sealed class ResultItemViewModel
{
    /// <summary>Evidência que melhor explica cada categoria.</summary>
    private static readonly Dictionary<ItemCategory, string[]> MainEvidence = new()
    {
        [ItemCategory.Temporary] = [EvidenceCodes.Idle, EvidenceCodes.Old],
        [ItemCategory.Cache] = [EvidenceCodes.AppRecognized],
        [ItemCategory.Orphan] = [EvidenceCodes.AppNotFound],
        [ItemCategory.Residue] = [EvidenceCodes.Kind],
        [ItemCategory.Duplicate] = [EvidenceCodes.SameContent],
        [ItemCategory.Old] = [EvidenceCodes.Old],
        [ItemCategory.Large] = [EvidenceCodes.Large],
        [ItemCategory.AbandonedFolder] = [EvidenceCodes.Old],
    };

    private readonly Func<ResultItemViewModel, IReadOnlyList<string>> _copies;

    public ResultItemViewModel(ClassifiedItem item, Func<ResultItemViewModel, IReadOnlyList<string>>? copies = null)
    {
        ArgumentNullException.ThrowIfNull(item);
        Item = item;
        Confidence = item.Confidence;
        _copies = copies ?? (_ => []);
    }

    public ClassifiedItem Item { get; }

    /// <summary>Guardada porque filtros e ordenação a consultam em todos os itens. Null quando bloqueado.</summary>
    public Confidence? Confidence { get; }

    // Calculados só quando aparecem: a lista pode ter dezenas de milhares de itens.
    public string Name => field ??= DisplayName(Item);

    public string Folder => field ??= System.IO.Path.GetDirectoryName(Item.Path) ?? "";

    public string Path => Item.Path;

    public string Reason => field ??= MainReason(Item);

    public bool IsFolder => Item.Facts.Kind != ItemKind.File;

    public bool IsBlocked => Confidence is null;

    public string SizeText => Formatting.Size(Item.Facts.SizeBytes);

    public string CategoryText => Formatting.Name(Item.Category);

    /// <summary>De 1 a 3; zero quando bloqueado.</summary>
    public int ConfidenceLevel => Confidence is { } c ? (int)c + 1 : 0;

    public string ConfidenceText => Confidence is { } c ? Formatting.Name(c)
        : Item.Risks.Any(r => r.Code == RiskCodes.Protected) ? "Protegido" : "Em uso";

    public string ConfidenceLabel => IsBlocked ? "Situação" : "Confiança";

    public string AccessibleName => $"{Name}, {SizeText}, {CategoryText}, {(IsBlocked ? "" : "confiança ")}{ConfidenceText}";

    public string RecoverableText => Item switch
    {
        { Confidence: null } => "Nenhum: não pode ser removido.",
        { Facts.Kind: ItemKind.Folder } => "Item informativo: o conteúdo não entra nos totais.",
        { Facts.IsReferenceCopy: true } => "Nenhum: é a cópia tomada como referência do grupo.",
        { RecoverableBytes: 0, OtherPaths.Count: > 0 } => "Nenhum: há outros caminhos para os mesmos dados fora desta análise.",
        _ => Formatting.Size(Item.RecoverableBytes),
    };

    public string ContentText => !IsFolder ? "" : Formatting.Count(Item.FileCount, "arquivo", "arquivos")
        + (Item.ProtectedFileCount > 0 ? $", mais {Formatting.Count(Item.ProtectedFileCount, "protegido", "protegidos")} fora do total" : "");

    public string ActivityText => Item.Facts.ActivityUtc.Year is < 1980 or > 9000 ? "Não foi possível determinar"
        : Formatting.DateAndTime(Item.Facts.ActivityUtc);

    public string ProtectionText => Item.Facts.Verdict switch
    {
        { IsProtected: true } v => "Protegido. " + v.Reason,
        { RuleId: ProtectionRules.Default } => "Nenhuma regra de proteção se aplica.",
        { IsUserData: true } => "Nenhuma regra bloqueia, mas é um dado pessoal: confira antes de decidir.",
        var v => v.Reason,
    };

    public IReadOnlyList<Evidence> Evidence => Item.Classification.Evidence;

    /// <summary>
    /// O bloqueio por proteção já aparece em <see cref="ProtectionText"/>. O uso de um item protegido nem é
    /// consultado, então não é um cuidado a mostrar.
    /// </summary>
    public IReadOnlyList<RiskFactor> Risks =>
        [.. Item.Risks.Where(r => r.Code != RiskCodes.Protected && !(Item.Facts.Verdict.IsProtected && r.Code == RiskCodes.UsageUnverified))];

    public IReadOnlyList<string> Copies => _copies(this);

    public IReadOnlyList<string> OtherPaths => Item.OtherPaths;

    /// <summary>Pastas de cache costumam se chamar só "Cache": sem o nome da aplicação não dá para distinguir.</summary>
    private static string DisplayName(ClassifiedItem item)
    {
        var name = System.IO.Path.GetFileName(item.Path) is { Length: > 0 } n ? n : item.Path;
        return item.Facts is { Kind: ItemKind.CacheFolder, Verdict.OwnerApp: { Length: > 0 } app } ? $"{name} ({app})" : name;
    }

    /// <summary>Itens de uma análise, do maior para o menor, ligados às outras cópias de cada duplicado. Pode rodar fora do thread da interface.</summary>
    public static IReadOnlyList<ResultItemViewModel> CreateAll(IReadOnlyList<ClassifiedItem> items)
    {
        ArgumentNullException.ThrowIfNull(items);
        var all = new List<ResultItemViewModel>(items.Count);
        Func<ResultItemViewModel, IReadOnlyList<string>> copies = item => item.Item.DuplicateGroup is { } group
            ? [.. all.Where(i => i.Item.DuplicateGroup == group && !ReferenceEquals(i, item)).Select(i => i.Path)]
            : [];
        all.AddRange(items.OrderByDescending(i => i.Facts.SizeBytes).Select(i => new ResultItemViewModel(i, copies)));
        return all;
    }

    private static string MainReason(ClassifiedItem item)
    {
        if (item.Confidence is null)
            return item.Risks.First(r => r.Level == RiskLevel.Blocked).Text;
        var evidence = item.Classification.Evidence;
        if (MainEvidence.TryGetValue(item.Category, out var codes) && evidence.FirstOrDefault(e => codes.Contains(e.Code)) is { } main)
            return main.Text;
        return "Sem evidência suficiente para classificar.";
    }
}
