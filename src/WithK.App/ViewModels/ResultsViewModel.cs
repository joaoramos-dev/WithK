using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using WithK.App.Design;
using WithK.App.Services;
using WithK.Application.Abstractions;
using WithK.Domain.Classification;
using WithK.Domain.Risk;

namespace WithK.App.ViewModels;

public enum ResultSort
{
    Size,
    Name,
    Confidence,
}

/// <summary>Opção de filtro. <see cref="Value"/> nulo significa todos.</summary>
public sealed partial class FilterOption<T>(T? value, string text, bool isSelected = false) : ObservableObject
    where T : struct
{
    [ObservableProperty]
    private bool _isSelected = isSelected;

    public T? Value { get; } = value;

    public string Text { get; } = text;
}

/// <summary>Lista somente leitura dos itens da última análise. Recomendação e seleção chegam na Fase 08.</summary>
public sealed partial class ResultsViewModel : PageViewModel
{
    private readonly AnalysisSession _session;
    private readonly IFileRevealer _revealer;
    private IReadOnlyList<ResultItemViewModel> _all = [];
    private ItemCategory? _category;
    private Confidence? _confidence;

    [ObservableProperty]
    private string _search = "";

    [ObservableProperty]
    private bool _showProtected;

    [ObservableProperty]
    private IReadOnlyList<ResultItemViewModel> _items = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasSelection))]
    private ResultItemViewModel? _selected;

    [ObservableProperty]
    private IReadOnlyList<FilterOption<ItemCategory>> _categories = [];

    [ObservableProperty]
    private ResultSort _sort = ResultSort.Size;

    [ObservableProperty]
    private bool _descending = true;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasMessage))]
    private string _message = "";

    public ResultsViewModel(AnalysisSession session, IFileRevealer revealer)
        : base(PageKey.Results, "Resultados")
    {
        ArgumentNullException.ThrowIfNull(session);
        _session = session;
        _revealer = revealer;
        session.Changed += (_, _) => Load();
        Load();
    }

    public event EventHandler? SearchFocusRequested;

    /// <summary>Verdadeiro até a página atender o pedido: ela pode ainda não existir.</summary>
    public bool WantsSearchFocus { get; set; }

    public IReadOnlyList<FilterOption<Confidence>> Confidences { get; } =
    [
        new(null, "Toda confiança", isSelected: true),
        new(Confidence.High, "Alta"),
        new(Confidence.Moderate, "Moderada"),
        new(Confidence.Low, "Baixa"),
    ];

    public bool HasReport => _session.Report is not null;

    public bool HasSelection => Selected is not null;

    public bool HasMessage => Message.Length > 0;

    public bool IsEmpty => HasReport && Items.Count == 0;

    public string EmptyTitle => _session.Summary is null ? "Nenhuma análise ainda" : "A lista não fica gravada";

    public string EmptyText => _session.Summary is null
        ? "Faça uma análise para ver o que ocupa espaço, com o motivo de cada classificação."
        : "Só o resumo da última análise é guardado, porque os arquivos podem ter mudado. Faça uma nova análise para ver os itens.";

    public string CountText => Items.Count == _all.Count
        ? Formatting.Count(Items.Count, "item", "itens")
        : $"{Formatting.Count(Items.Count)} de {Formatting.Count(_all.Count, "item", "itens")}";

    public string TotalText
    {
        get
        {
            var good = Items.Where(i => i.Confidence is Confidence.High or Confidence.Moderate).Sum(i => i.Item.RecoverableBytes);
            var low = Items.Where(i => i.Confidence is Confidence.Low).Sum(i => i.Item.RecoverableBytes);
            return $"{Formatting.Size(good)} potencialmente recuperáveis" + (low > 0 ? $", mais {Formatting.Size(low)} em confiança baixa" : "");
        }
    }

    public string ProtectedText => $"Mostrar protegidos e em uso ({Formatting.Count(_all.Count(i => i.IsBlocked))})";

    public void RequestSearchFocus()
    {
        WantsSearchFocus = true;
        SearchFocusRequested?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Abre a lista só com uma categoria (a partir da visão geral).</summary>
    public void ShowCategory(ItemCategory category)
    {
        ClearFilters();
        if (Categories.FirstOrDefault(c => c.Value == category) is { } option)
            SelectCategory(option);
    }

    /// <summary>Abre a lista completa com os detalhes de um item.</summary>
    public void ShowItem(ResultItemViewModel item)
    {
        ClearFilters();
        Selected = Items.Contains(item) ? item : null;
    }

    [RelayCommand]
    private void SelectCategory(FilterOption<ItemCategory> option)
    {
        foreach (var c in Categories)
            c.IsSelected = ReferenceEquals(c, option);
        _category = option.Value;
        Refresh();
    }

    [RelayCommand]
    private void SelectConfidence(FilterOption<Confidence> option)
    {
        foreach (var c in Confidences)
            c.IsSelected = ReferenceEquals(c, option);
        _confidence = option.Value;
        Refresh();
    }

    [RelayCommand]
    private void SortBy(ResultSort sort)
    {
        // Na primeira vez, o mais útil primeiro: maiores, mais confiáveis, ou nomes de A a Z.
        Descending = Sort == sort ? !Descending : sort != ResultSort.Name;
        Sort = sort;
        Refresh();
    }

    [RelayCommand]
    private void CloseDetails() => Selected = null;

    [RelayCommand]
    private void ClearFilters()
    {
        Search = "";
        SelectConfidence(Confidences[0]);
        SelectCategory(Categories[0]);
    }

    [RelayCommand]
    private void NewAnalysis() => NavigateTo(PageKey.Analysis);

    [RelayCommand]
    private async Task RevealAsync(ResultItemViewModel item) =>
        Message = await _revealer.RevealAsync(item.Path) ? "" : "Não foi possível mostrar o item. Ele pode ter sido movido ou removido.";

    partial void OnSearchChanged(string value) => Refresh();

    partial void OnShowProtectedChanged(bool value) => Refresh();

    partial void OnSelectedChanged(ResultItemViewModel? value) => Message = "";

    private void Load()
    {
        _all = _session.Items;
        _category = null;
        Categories =
        [
            new(null, "Tudo", isSelected: true),
            .. _all.GroupBy(i => i.Item.Category).OrderBy(g => g.Key).Select(g => new FilterOption<ItemCategory>(g.Key, Formatting.Name(g.Key))),
        ];
        Selected = null;
        Refresh();
        OnPropertyChanged(nameof(HasReport));
        OnPropertyChanged(nameof(EmptyTitle));
        OnPropertyChanged(nameof(EmptyText));
        OnPropertyChanged(nameof(ProtectedText));
    }

    private void Refresh()
    {
        var text = Search.Trim();
        var filtered = _all.Where(i =>
            (ShowProtected || !i.IsBlocked)
            && (_category is null || i.Item.Category == _category)
            && (_confidence is null || i.Confidence == _confidence)
            && (text.Length == 0 || i.Path.Contains(text, StringComparison.OrdinalIgnoreCase)));
        // A origem já vem do maior para o menor, e OrderBy mantém essa ordem entre iguais.
        var ordered = (Sort, Descending) switch
        {
            (ResultSort.Name, false) => filtered.OrderBy(i => i.Name, StringComparer.CurrentCultureIgnoreCase),
            (ResultSort.Name, true) => filtered.OrderByDescending(i => i.Name, StringComparer.CurrentCultureIgnoreCase),
            (ResultSort.Confidence, true) => filtered.OrderByDescending(i => i.ConfidenceLevel),
            (ResultSort.Confidence, false) => filtered.OrderBy(i => i.ConfidenceLevel),
            (_, false) => filtered.Reverse(),
            _ => filtered,
        };
        var selected = Selected;
        Items = [.. ordered];
        // A lista visual limpa a seleção ao trocar de conteúdo; o item continua aberto se ainda aparece.
        Selected = selected is not null && Items.Contains(selected) ? selected : null;
        OnPropertyChanged(nameof(CountText));
        OnPropertyChanged(nameof(TotalText));
        OnPropertyChanged(nameof(IsEmpty));
    }
}
