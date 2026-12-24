using WithK.Domain.Classification;
using WithK.Domain.Files;
using WithK.Domain.Risk;

namespace WithK.Domain.Recommendations;

/// <summary>
/// Etapa 6 do pipeline: transforma a classificação e o risco em uma sugestão explicada. Função pura, com textos
/// fixos. Não cria confiança: a sugestão nunca é mais forte do que a confiança do item.
/// </summary>
public static class RecommendationEngine
{
    /// <summary>Evidência que melhor explica cada categoria.</summary>
    private static readonly Dictionary<ItemCategory, string[]> MainEvidence = new()
    {
        [ItemCategory.Temporary] = [EvidenceCodes.Throwaway, EvidenceCodes.Idle, EvidenceCodes.Old],
        [ItemCategory.Cache] = [EvidenceCodes.AppRecognized],
        [ItemCategory.Orphan] = [EvidenceCodes.AppNotFound],
        [ItemCategory.Residue] = [EvidenceCodes.Kind],
        [ItemCategory.Duplicate] = [EvidenceCodes.SameContent],
        [ItemCategory.Old] = [EvidenceCodes.Old],
        [ItemCategory.Large] = [EvidenceCodes.Large],
        [ItemCategory.AbandonedFolder] = [EvidenceCodes.Old],
    };

    public static RecommendedAction ActionFor(ClassifiedItem item)
    {
        ArgumentNullException.ThrowIfNull(item);
        return item.Confidence switch
        {
            null => RecommendedAction.DoNotTouch,
            _ when item.Facts.Kind == ItemKind.Folder => RecommendedAction.Informational,
            _ when item.RecoverableBytes <= 0 => RecommendedAction.Keep,
            Confidence.High => RecommendedAction.CanGo,
            Confidence.Moderate => RecommendedAction.Review,
            _ => RecommendedAction.Keep,
        };
    }

    public static Recommendation For(ClassifiedItem item)
    {
        var action = ActionFor(item);
        return new Recommendation(action, Why(item, action), Effect(item, action), Check(item, action));
    }

    /// <summary>O fato principal por trás da classificação, em uma frase.</summary>
    public static string MainReason(ClassifiedItem item)
    {
        ArgumentNullException.ThrowIfNull(item);
        if (item.Confidence is null)
            return Worst(item);
        return MainEvidence.TryGetValue(item.Category, out var codes) && item.Classification.Evidence.FirstOrDefault(e => codes.Contains(e.Code)) is { } main
            ? main.Text
            : "Sem evidência suficiente para classificar.";
    }

    private static string Worst(ClassifiedItem item) => item.Risks.MaxBy(r => r.Level)?.Text ?? "Não pôde ser avaliado.";

    private static string Why(ClassifiedItem item, RecommendedAction action)
    {
        if (action != RecommendedAction.Keep)
            return MainReason(item);
        if (item.Facts.IsReferenceCopy)
            return "É a cópia sugerida para ficar. As outras têm o mesmo conteúdo.";
        if (item.OwnBytes <= 0)
            return item.Facts.SizeBytes <= 0 ? "Está vazio: a saída não libera espaço."
                : "Há outros caminhos para os mesmos dados fora desta análise: a saída não libera espaço.";
        return item.Risk == RiskLevel.High
            ? "Há um risco alto. " + Worst(item)
            : "Faltam evidências de que ele seja desnecessário.";
    }

    private static string Effect(ClassifiedItem item, RecommendedAction action)
    {
        var facts = item.Facts;
        var app = facts.Verdict.OwnerApp ?? "A aplicação";
        if (action == RecommendedAction.DoNotTouch)
        {
            return facts.Verdict.IsProtected
                ? "O Windows ou um programa pode deixar de funcionar, ou dados importantes podem se perder."
                : "O programa que está usando o item pode falhar ou perder dados.";
        }
        if (action == RecommendedAction.Informational)
            return "Esta pasta não pode ser marcada: o conteúdo é avaliado arquivo a arquivo.";
        if (item.DuplicateGroup is not null)
            return "O conteúdo continua na cópia que ficar. Atalhos e programas que usam este caminho deixam de encontrá-lo.";
        return item.Category switch
        {
            ItemCategory.Temporary when facts.IsThrowawayProfile => "A ferramenta cria outro perfil quando precisa. Sessões abertas dentro deste se perdem.",
            ItemCategory.Temporary => "Programas criam novos arquivos temporários quando precisam.",
            ItemCategory.Cache => $"{app} recria este conteúdo. " + (facts.Verdict.CatalogRuleId switch
            {
                "npm" => "Ferramentas abertas pelo npx podem demorar mais para abrir ou precisar de internet, porque os pacotes são baixados de novo.",
                "nuget" or "pip" => "A próxima instalação de pacotes precisa de internet, porque eles são baixados de novo.",
                _ => "Os primeiros acessos podem ficar mais lentos.",
            }),
            ItemCategory.Orphan => $"Se {app} ainda for usado, em versão portátil por exemplo, terá de recriar este conteúdo.",
            ItemCategory.Residue => facts.FileKind switch
            {
                FileKind.Installer => "Para instalar ou reparar o programa, será preciso obter este arquivo de novo.",
                FileKind.Log => "Perde-se o registro do que aconteceu até aqui.",
                FileKind.Dump => "Perdem-se os dados que ajudariam a investigar aquela falha.",
                _ => "O download ou a gravação que ficou pela metade não poderá ser retomado.",
            },
            _ => "O conteúdo deixa de estar disponível. A análise não confirmou outra cópia dele.",
        };
    }

    private static string Check(ClassifiedItem item, RecommendedAction action)
    {
        if (action == RecommendedAction.DoNotTouch)
        {
            return item.Facts.Verdict.IsProtected
                ? "Nada a fazer: itens protegidos não podem ser marcados."
                : "Se quiser liberar este espaço, feche o programa e faça uma nova análise.";
        }
        if (action == RecommendedAction.Informational)
            return "Abra a pasta no Explorer e veja se o conteúdo ainda é útil.";

        var checks = item.Risks.Select(r => CheckFor(r, item)).OfType<string>().ToList();
        if (item.DuplicateGroup is not null)
            checks.Add("Escolha qual cópia fica e veja se ela está no lugar certo.");
        if (item.OtherPaths.Count > 0)
            checks.Add("Os mesmos dados aparecem em mais de um caminho: veja os outros abaixo.");
        if (item.Category == ItemCategory.Orphan)
            checks.Add("Confirme que você não usa mais esta aplicação.");
        if (checks.Count == 0)
            checks.Add(item.Category switch
            {
                ItemCategory.Temporary or ItemCategory.Cache => "Nenhum cuidado específico foi encontrado.",
                _ => "Confirme que você não precisa mais do conteúdo.",
            });
        return string.Join(" ", checks.Distinct(StringComparer.Ordinal));
    }

    private static string? CheckFor(RiskFactor risk, ClassifiedItem item) => risk.Code switch
    {
        RiskCodes.AppRunning when item.Facts.FolderInUse => "Feche o programa que usa esta pasta e faça uma nova análise.",
        RiskCodes.AppRunning => $"Feche {item.Facts.Verdict.OwnerApp ?? "a aplicação"} e faça uma nova análise.",
        RiskCodes.InProject => "Veja se o projeto ainda depende deste arquivo.",
        RiskCodes.UserData => "É um dado pessoal: abra e confirme que você não precisa dele.",
        RiskCodes.RecentActivity or RiskCodes.RecentAccess => item.Category == ItemCategory.Cache
            ? "O uso recente é normal em um cache."
            : "Houve uso recente: confirme que ninguém depende dele.",
        RiskCodes.UsageUnverified => "Feche os programas que possam estar usando o item.",
        _ => null,
    };
}
