using CommunityToolkit.Mvvm.ComponentModel;
using WithK.App.Design;
using WithK.Domain.Classification;
using WithK.Domain.Protection;
using WithK.Domain.Recommendations;
using WithK.Domain.Risk;

namespace WithK.App.ViewModels;

/// <summary>Um item da lista. Só apresenta o que a análise decidiu e se o usuário o marcou.</summary>
public sealed partial class ResultItemViewModel : ObservableObject
{
    private const long SmallDuplicateLimit = 1024 * 1024;

    private readonly Func<ResultItemViewModel, IReadOnlyList<ResultItemViewModel>> _copies;
    private readonly MarkRequests? _marks;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(AccessibleName), nameof(IsChecked))]
    private bool _isMarked;

    internal ResultItemViewModel(ClassifiedItem item, Func<ResultItemViewModel, IReadOnlyList<ResultItemViewModel>>? copies = null, MarkRequests? marks = null)
    {
        ArgumentNullException.ThrowIfNull(item);
        Item = item;
        Confidence = item.Confidence;
        Action = RecommendationEngine.ActionFor(item);
        _copies = copies ?? (_ => []);
        _marks = marks;
    }

    public ClassifiedItem Item { get; }

    /// <summary>Guardada porque filtros e ordenação a consultam em todos os itens. Null quando bloqueado.</summary>
    public Confidence? Confidence { get; }

    /// <summary>Guardada pelo mesmo motivo que <see cref="Confidence"/>.</summary>
    public RecommendedAction Action { get; }

    // Calculados só quando aparecem: a lista pode ter dezenas de milhares de itens.
    public string Name => field ??= DisplayName(Item);

    public string Folder => field ??= System.IO.Path.GetDirectoryName(Item.Path) ?? "";

    public string Path => Item.Path;

    public string Reason => field ??= RecommendationEngine.MainReason(Item);

    public Recommendation Recommendation => field ??= RecommendationEngine.For(Item);

    public string RecommendationText => Formatting.Name(Action);

    /// <summary>O espaço volta depois? Null se o item não é recomendado.</summary>
    public Comeback? Comeback => Comebacks.Of(Item);

    public string ComebackText => Comeback is { } c ? Formatting.Name(c) : "";

    /// <summary>Cabe na coluna da lista.</summary>
    public string ShortComebackText => Comeback is Domain.Recommendations.Comeback.WhileToolIsUsed ? "Pode voltar" : ComebackText;

    /// <summary>Duplicado que a recomendação manda manter e que quase não ocupa espaço: a lista o recolhe.</summary>
    public bool IsSmallDuplicate => Item.DuplicateGroup is not null && Action == RecommendedAction.Keep && Item.Facts.SizeBytes < SmallDuplicateLimit;

    /// <summary>Tem caixa para marcar. Itens protegidos e em uso mostram um cadeado no lugar dela.</summary>
    public bool CanMark => Item.IsSelectable;

    /// <summary>
    /// Estado da caixa. Mudá-lo é um pedido, que a seleção pode recusar. Não é um comando de clique porque leitores
    /// de tela mudam o estado sem clicar.
    /// </summary>
    public bool IsChecked
    {
        get => IsMarked;
        set
        {
            if (value != IsMarked)
                _marks?.Handler?.Invoke(this);
        }
    }

    public string MarkName => "Marcar " + Name;

    public bool IsSuggestedCopy => Item.Facts.IsReferenceCopy;

    public bool IsFolder => Item.Facts.Kind != ItemKind.File;

    public bool IsBlocked => Confidence is null;

    public string SizeText => Formatting.Size(Item.Facts.SizeBytes);

    public string CategoryText => Formatting.Name(Item.Category);

    /// <summary>De 1 a 3; zero quando bloqueado.</summary>
    public int ConfidenceLevel => Confidence is { } c ? (int)c + 1 : 0;

    public string ConfidenceText => Confidence is { } c ? Formatting.Name(c)
        : Item.Risks.Any(r => r.Code == RiskCodes.Protected) ? "Protegido" : "Em uso";

    public string ConfidenceLabel => IsBlocked ? "Situação" : "Confiança";

    public string AccessibleName => $"{Name}, {SizeText}, {CategoryText}, {(IsBlocked ? "" : "confiança ")}{ConfidenceText}, {RecommendationText}{(Comeback is null ? "" : ", " + ComebackText)}{(IsMarked ? ", marcado" : "")}";

    public string RecoverableText => Item switch
    {
        { Confidence: null } => "Nenhum: não pode ser removido.",
        { Facts.Kind: ItemKind.Folder } => "Item informativo: o conteúdo não entra nos totais.",
        { Facts.IsReferenceCopy: true } => "Não entra no total: é a cópia sugerida para ficar.",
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

    /// <summary>Todas as cópias do grupo, inclusive esta, para escolher qual fica. Vazia se não for um duplicado.</summary>
    public IReadOnlyList<ResultItemViewModel> Copies => _copies(this);

    public IReadOnlyList<string> OtherPaths => Item.OtherPaths;

    /// <summary>Faz a caixa voltar ao estado real depois de uma recusa.</summary>
    internal void RefreshMark() => OnPropertyChanged(nameof(IsChecked));

    /// <summary>Pastas de cache costumam se chamar só "Cache": sem o nome da aplicação não dá para distinguir.</summary>
    internal static string DisplayName(ClassifiedItem item)
    {
        var name = System.IO.Path.GetFileName(item.Path) is { Length: > 0 } n ? n : item.Path;
        return item.Facts is { Kind: ItemKind.CacheFolder, Verdict.OwnerApp: { Length: > 0 } app } ? $"{name} ({app})" : name;
    }

    /// <summary>Itens de uma análise, do maior para o menor, ligados às cópias de cada duplicado. Pode rodar fora do thread da interface.</summary>
    internal static IReadOnlyList<ResultItemViewModel> CreateAll(IReadOnlyList<ClassifiedItem> items, MarkRequests? marks = null)
    {
        ArgumentNullException.ThrowIfNull(items);
        var all = new List<ResultItemViewModel>(items.Count);
        Func<ResultItemViewModel, IReadOnlyList<ResultItemViewModel>> copies = item => item.Item.DuplicateGroup is { } group
            ? [.. all.Where(i => i.Item.DuplicateGroup == group)]
            : [];
        all.AddRange(items.OrderByDescending(i => i.Facts.SizeBytes).Select(i => new ResultItemViewModel(i, copies, marks)));
        return all;
    }
}
