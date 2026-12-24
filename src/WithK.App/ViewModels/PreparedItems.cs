using WithK.Application.Analysis;
using WithK.Domain.Classification;
using WithK.Domain.Recommendations;

namespace WithK.App.ViewModels;

/// <summary>
/// Tudo o que as páginas precisam dos itens de uma análise, calculado de uma vez fora do thread da interface: percorrer
/// dezenas de milhares de itens nele travaria a janela no instante em que a análise termina.
/// </summary>
public sealed class PreparedItems
{
    private const int PriorityCount = 6;

    private PreparedItems(IReadOnlyList<ResultItemViewModel> all, MarkRequests marks, DateTimeOffset now)
    {
        All = all;
        Marks = marks;
        var items = all.Select(i => i.Item).ToList();
        Groups = SafeGroupViewModel.CreateAll(all, ProfileGrowth.Of(items, now));
        var almost = Domain.Recommendations.AlmostFree.Of(items, now);
        AlmostFree = [.. almost.Select(g => new AlmostFreeViewModel(g))];
        AlmostFreeBytes = almost.Sum(g => g.Bytes);
        // OrderBy mantém a ordem entre iguais: dentro de cada recomendação, do maior para o menor.
        var open = all.Where(i => !i.IsBlocked).OrderByDescending(i => i.Action).ToList();
        OpenCount = open.Count;
        Open = [.. open.Where(i => !i.IsSmallDuplicate)];
        Categories = [.. all.Select(i => i.Item.Category).Distinct().Order()];
        // Os itens já vêm do maior para o menor.
        Priorities = [.. With(RecommendedAction.CanGo).Concat(With(RecommendedAction.Review)).Take(PriorityCount)];
    }

    public static PreparedItems Empty { get; } = Create([], DateTimeOffset.MinValue);

    /// <summary>Do maior para o menor.</summary>
    public IReadOnlyList<ResultItemViewModel> All { get; }

    /// <summary>
    /// Sem os protegidos, os em uso e os duplicados pequenos, o que pode sair primeiro: o que a lista mostra sem nenhum
    /// filtro.
    /// </summary>
    public IReadOnlyList<ResultItemViewModel> Open { get; }

    /// <summary>Quantos não são protegidos nem estão em uso, com os duplicados pequenos.</summary>
    public int OpenCount { get; }

    /// <summary>O que um impedimento passageiro mantém fora das recomendações.</summary>
    public IReadOnlyList<AlmostFreeViewModel> AlmostFree { get; }

    public long AlmostFreeBytes { get; }

    public IReadOnlyList<SafeGroupViewModel> Groups { get; }

    public IReadOnlyList<ItemCategory> Categories { get; }

    public IReadOnlyList<ResultItemViewModel> Priorities { get; }

    /// <summary>Quem atende os pedidos de marcar destes itens.</summary>
    internal MarkRequests Marks { get; }

    /// <summary>As idades são contadas do fim da análise: é a foto que os itens descrevem.</summary>
    public static PreparedItems Create(AnalysisReport report)
    {
        ArgumentNullException.ThrowIfNull(report);
        return Create(report.Items, report.Summary.CompletedUtc);
    }

    private static PreparedItems Create(IReadOnlyList<ClassifiedItem> items, DateTimeOffset now)
    {
        var marks = new MarkRequests();
        return new PreparedItems(ResultItemViewModel.CreateAll(items, marks), marks, now);
    }

    private IEnumerable<ResultItemViewModel> With(RecommendedAction action) => All.Where(i => i.Action == action);
}

/// <summary>Um só destino para os pedidos de todos os itens de uma análise.</summary>
internal sealed class MarkRequests
{
    public Action<ResultItemViewModel>? Handler { get; set; }
}
