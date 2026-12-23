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

    private PreparedItems(IReadOnlyList<ResultItemViewModel> all, MarkRequests marks)
    {
        All = all;
        Marks = marks;
        Groups = SafeGroupViewModel.CreateAll(all);
        // OrderBy mantém a ordem entre iguais: dentro de cada recomendação, do maior para o menor.
        Open = [.. all.Where(i => !i.IsBlocked).OrderByDescending(i => i.Action)];
        Categories = [.. all.Select(i => i.Item.Category).Distinct().Order()];
        // Os itens já vêm do maior para o menor.
        Priorities = [.. With(RecommendedAction.CanGo).Concat(With(RecommendedAction.Review)).Take(PriorityCount)];
    }

    public static PreparedItems Empty { get; } = Create([]);

    /// <summary>Do maior para o menor.</summary>
    public IReadOnlyList<ResultItemViewModel> All { get; }

    /// <summary>Sem os protegidos e em uso, o que pode sair primeiro: o que a lista mostra sem nenhum filtro.</summary>
    public IReadOnlyList<ResultItemViewModel> Open { get; }

    public IReadOnlyList<SafeGroupViewModel> Groups { get; }

    public IReadOnlyList<ItemCategory> Categories { get; }

    public IReadOnlyList<ResultItemViewModel> Priorities { get; }

    /// <summary>Quem atende os pedidos de marcar destes itens.</summary>
    internal MarkRequests Marks { get; }

    public static PreparedItems Create(IReadOnlyList<ClassifiedItem> items)
    {
        var marks = new MarkRequests();
        return new PreparedItems(ResultItemViewModel.CreateAll(items, marks), marks);
    }

    private IEnumerable<ResultItemViewModel> With(RecommendedAction action) => All.Where(i => i.Action == action);
}

/// <summary>Um só destino para os pedidos de todos os itens de uma análise.</summary>
internal sealed class MarkRequests
{
    public Action<ResultItemViewModel>? Handler { get; set; }
}
