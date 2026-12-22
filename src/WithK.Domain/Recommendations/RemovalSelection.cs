using WithK.Domain.Classification;
using WithK.Domain.Risk;

namespace WithK.Domain.Recommendations;

/// <summary>
/// Itens que o usuário marcou, entre os de uma única análise. Começa vazia e faz valer as regras em qualquer
/// caminho de entrada: nada bloqueado entra, e todo grupo de duplicados mantém pelo menos uma cópia.
/// Estar aqui não autoriza nada: cada item será validado de novo antes de qualquer remoção.
/// </summary>
public sealed class RemovalSelection
{
    private readonly HashSet<ClassifiedItem> _known;
    private readonly Dictionary<string, List<ClassifiedItem>> _groups;
    private readonly HashSet<ClassifiedItem> _marked = new(ReferenceEqualityComparer.Instance);
    private readonly long[] _bytes = new long[Enum.GetValues<Confidence>().Length];

    public RemovalSelection(IEnumerable<ClassifiedItem> items)
    {
        ArgumentNullException.ThrowIfNull(items);
        _known = new HashSet<ClassifiedItem>(items, ReferenceEqualityComparer.Instance);
        _groups = _known.Where(i => i.DuplicateGroup is not null)
            .GroupBy(i => i.DuplicateGroup!, StringComparer.Ordinal)
            .ToDictionary(g => g.Key, g => g.ToList(), StringComparer.Ordinal);
    }

    public IReadOnlyCollection<ClassifiedItem> Items => _marked;

    public int Count => _marked.Count;

    /// <summary>Espaço estimado. Como sempre resta uma cópia, não depende de qual duplicado foi mantido.</summary>
    public long Bytes => _bytes.Sum();

    public long BytesOf(Confidence confidence) => _bytes[(int)confidence];

    public bool Contains(ClassifiedItem item) => _marked.Contains(item);

    /// <summary>Marca um item. Devolve o motivo da recusa, ou null se o item está marcado.</summary>
    public string? Add(ClassifiedItem item)
    {
        ArgumentNullException.ThrowIfNull(item);
        if (!_known.Contains(item))
            return "Este item não é da análise atual.";
        if (_marked.Contains(item))
            return null;
        if (item.Confidence is not { } confidence)
            return item.Facts.Verdict.IsProtected ? "Itens protegidos não podem ser marcados." : "Itens em uso não podem ser marcados.";
        if (!item.IsSelectable)
            return "Pastas abandonadas são só informativas: avalie os arquivos dentro delas.";
        if (item.DuplicateGroup is { } group && !_groups[group].Any(c => Stays(c) && !ReferenceEquals(c, item)))
            return "Pelo menos uma cópia precisa ficar. Para trocar qual, desmarque outra antes.";
        _marked.Add(item);
        _bytes[(int)confidence] += item.OwnBytes;
        return null;
    }

    public bool Remove(ClassifiedItem item)
    {
        ArgumentNullException.ThrowIfNull(item);
        if (!_marked.Remove(item))
            return false;
        _bytes[(int)item.Confidence!.Value] -= item.OwnBytes;
        return true;
    }

    public void Clear()
    {
        _marked.Clear();
        Array.Clear(_bytes);
    }

    /// <summary>Uma cópia em cache ou em pasta temporária pode sumir: não garante o conteúdo.</summary>
    private bool Stays(ClassifiedItem copy) => !_marked.Contains(copy) && !copy.Facts.IsFromCatalog;
}
