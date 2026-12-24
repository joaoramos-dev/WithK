using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using WithK.App.Design;
using WithK.App.Services;
using WithK.Application.Abstractions;
using WithK.Domain.Classification;
using WithK.Domain.Recommendations;
using WithK.Domain.Risk;

namespace WithK.App.ViewModels;

public enum ResultSort
{
    /// <summary>O que pode sair primeiro e, em cada recomendação, do maior para o menor.</summary>
    Recommendation,

    Size,
    Name,
    Confidence,
}

/// <summary>
/// Opção de filtro. <see cref="Value"/> nulo significa todos. Age quando passa a ser a escolhida, e não por um
/// comando de clique: leitores de tela mudam o estado sem clicar.
/// </summary>
public sealed partial class FilterOption<T>(T? value, string text, Action<FilterOption<T>> chosen, bool isSelected = false) : ObservableObject
    where T : struct
{
    [ObservableProperty]
    private bool _isSelected = isSelected;

    public T? Value { get; } = value;

    public string Text { get; } = text;

    partial void OnIsSelectedChanged(bool value)
    {
        if (value)
            chosen(this);
    }
}

/// <summary>O que o painel ao lado da lista mostra quando não são os detalhes de um item.</summary>
public enum ResultsPanel
{
    None,
    Groups,
    AlmostFree,
    CopyList,
}

/// <summary>Lista dos itens da última análise, com a recomendação de cada um e o que o usuário marcou.</summary>
public sealed partial class ResultsViewModel : PageViewModel
{
    private readonly AnalysisSession _session;
    private readonly RemovalViewModel _removal;
    private readonly IFileRevealer _revealer;
    private IReadOnlyList<ResultItemViewModel> _all = [];
    private ItemCategory? _category;
    private RecommendedAction? _action;
    private (int Count, long Bytes) _small;
    private bool _refreshing;

    [ObservableProperty]
    private string _search = "";

    [ObservableProperty]
    private bool _showProtected;

    /// <summary>Mostra só os itens marcados, sem outros filtros.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(OnlyMarkedText))]
    private bool _onlyMarked;

    /// <summary>Esconde o que volta a ocupar espaço, e o que não é recomendado.</summary>
    [ObservableProperty]
    private bool _onlyGoneForGood;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(SmallDuplicatesAction))]
    private bool _showSmallDuplicates;

    /// <summary>O painel lateral, no lugar dos detalhes.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowGroups), nameof(ShowAlmostFree), nameof(ShowCopyList))]
    private ResultsPanel _panel;

    [ObservableProperty]
    private IReadOnlyList<ResultItemViewModel> _items = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasSelection))]
    private ResultItemViewModel? _selected;

    [ObservableProperty]
    private IReadOnlyList<FilterOption<ItemCategory>> _categories = [];

    [ObservableProperty]
    private ResultSort _sort = ResultSort.Recommendation;

    [ObservableProperty]
    private bool _descending = true;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasMessage))]
    private string _message = "";

    public ResultsViewModel(AnalysisSession session, SelectionViewModel selection, RemovalViewModel removal, IFileRevealer revealer, QuestionViewModel question, CopyListViewModel copyList)
        : base(PageKey.Results, "Resultados")
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(selection);
        ArgumentNullException.ThrowIfNull(question);
        _session = session;
        _removal = removal;
        _revealer = revealer;
        Question = question;
        CopyList = copyList ?? throw new ArgumentNullException(nameof(copyList));
        Actions =
        [
            new(null, "Toda recomendação", ApplyAction, isSelected: true),
            .. new[] { RecommendedAction.CanGo, RecommendedAction.Review, RecommendedAction.Keep, RecommendedAction.Informational }
                .Select(a => new FilterOption<RecommendedAction>(a, Formatting.Name(a), ApplyAction)),
        ];
        Selection = selection;
        selection.Changed += (_, _) => OnSelectionChanged();
        session.Changed += (_, _) => Load();
        session.ActivityChanged += (_, _) => ReviewCommand.NotifyCanExecuteChanged();
        Load();
    }

    public SelectionViewModel Selection { get; }

    /// <summary>Pergunta à IA opcional sobre o item aberto. Nada daqui lê a resposta.</summary>
    public QuestionViewModel Question { get; }

    /// <summary>Texto para colar em outra IA. Nada daqui usa a rede.</summary>
    public CopyListViewModel CopyList { get; }

    public bool ShowGroups => Panel == ResultsPanel.Groups;

    public bool ShowAlmostFree => Panel == ResultsPanel.AlmostFree;

    public bool ShowCopyList => Panel == ResultsPanel.CopyList;

    public IReadOnlyList<AlmostFreeViewModel> AlmostFree => _session.Prepared.AlmostFree;

    public string AlmostFreeText => $"Quase liberado: {Formatting.Size(_session.Prepared.AlmostFreeBytes)}";

    /// <summary>Há duplicados pequenos nesta lista, visíveis ou recolhidos. Na busca e nos marcados tudo aparece.</summary>
    public bool HasSmallDuplicates => _small.Count > 0;

    public string SmallDuplicatesText => $"{Formatting.Count(_small.Count, "duplicado com menos de 1 MB", "duplicados com menos de 1 MB cada")}, {Formatting.Size(_small.Bytes)} ao todo. Melhor manter.";

    public string SmallDuplicatesAction => ShowSmallDuplicates ? "Recolher" : "Mostrar";

    private bool IsSearching => !string.IsNullOrWhiteSpace(Search);

    public event EventHandler? SearchFocusRequested;

    /// <summary>Verdadeiro até a página atender o pedido: ela pode ainda não existir.</summary>
    public bool WantsSearchFocus { get; set; }

    public IReadOnlyList<FilterOption<RecommendedAction>> Actions { get; }

    public bool HasReport => _session.Report is not null;

    public bool HasSelection => Selected is not null;

    public bool HasMessage => Message.Length > 0;

    public bool IsEmpty => HasReport && Items.Count == 0 && !HasSmallDuplicates;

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

    public string ProtectedText => $"Mostrar protegidos e em uso ({Formatting.Count(_all.Count - _session.Prepared.OpenCount)})";

    public string OnlyMarkedText => OnlyMarked ? "Ver todos" : "Ver marcados";

    /// <summary>Marcados que a lista atual não mostra: ninguém deve esquecer um deles por causa de um filtro.</summary>
    public string HiddenMarksText => Selection.Marked.Count(i => !Matches(i)) is > 0 and var n
        ? Formatting.Count(n, "marcado está oculto pelos filtros", "marcados estão ocultos pelos filtros") + "."
        : "";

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
            option.IsSelected = true;
    }

    /// <summary>Abre a lista completa com os detalhes de um item.</summary>
    public void ShowItem(ResultItemViewModel item)
    {
        ClearFilters();
        ShowSmallDuplicates |= item.IsSmallDuplicate;
        Selected = Items.Contains(item) ? item : null;
    }

    private void ApplyCategory(FilterOption<ItemCategory> option)
    {
        foreach (var c in Categories)
            c.IsSelected = ReferenceEquals(c, option);
        OnlyMarked = false;
        _category = option.Value;
        Refresh();
    }

    private void ApplyAction(FilterOption<RecommendedAction> option)
    {
        foreach (var c in Actions)
            c.IsSelected = ReferenceEquals(c, option);
        OnlyMarked = false;
        _action = option.Value;
        Refresh();
    }

    [RelayCommand]
    private void SortBy(ResultSort sort)
    {
        // Na primeira vez, o mais útil primeiro: o que pode sair, maiores, mais confiáveis, ou nomes de A a Z.
        Descending = Sort == sort ? !Descending : sort != ResultSort.Name;
        Sort = sort;
        Refresh();
    }

    [RelayCommand]
    private void CloseDetails()
    {
        Selected = null;
        Panel = ResultsPanel.None;
    }

    [RelayCommand]
    private void OpenGroups() => Toggle(ResultsPanel.Groups);

    [RelayCommand]
    private void OpenAlmostFree() => Toggle(ResultsPanel.AlmostFree);

    [RelayCommand]
    private void OpenCopyList() => Toggle(ResultsPanel.CopyList);

    private void Toggle(ResultsPanel panel) => Panel = Panel == panel ? ResultsPanel.None : panel;

    [RelayCommand]
    private void ToggleSmallDuplicates() => ShowSmallDuplicates = !ShowSmallDuplicates;

    [RelayCommand]
    private void ToggleOnlyMarked()
    {
        var show = !OnlyMarked;
        ClearFilters();
        OnlyMarked = show;
    }

    [RelayCommand]
    private void ClearFilters()
    {
        OnlyMarked = false;
        OnlyGoneForGood = false;
        Search = "";
        Actions[0].IsSelected = true;
        Categories[0].IsSelected = true;
    }

    private bool CanReview() => Selection.HasMarks && _session.Activity == SessionActivity.None;

    /// <summary>Abre a revisão do que está marcado. Nada é movido sem a confirmação de lá.</summary>
    [RelayCommand(CanExecute = nameof(CanReview))]
    private Task ReviewAsync()
    {
        NavigateTo(PageKey.Removal);
        return _removal.ReviewAsync();
    }

    [RelayCommand]
    private void NewAnalysis() => NavigateTo(PageKey.Analysis);

    [RelayCommand]
    private async Task RevealAsync(ResultItemViewModel item) =>
        Message = await _revealer.RevealAsync(item.Path) ? "" : "Não foi possível mostrar o item. Ele pode ter sido movido ou removido.";

    partial void OnSearchChanged(string value)
    {
        OnlyMarked = false; // buscar é voltar à lista completa
        Refresh();
    }

    partial void OnShowProtectedChanged(bool value) => Refresh();

    partial void OnShowSmallDuplicatesChanged(bool value) => Refresh();

    partial void OnOnlyGoneForGoodChanged(bool value)
    {
        if (value)
            OnlyMarked = false;
        Refresh();
    }

    partial void OnOnlyMarkedChanged(bool value) => Refresh();

    partial void OnSelectedChanged(ResultItemViewModel? value)
    {
        Message = "";
        if (!_refreshing)
            Question.Show(value);
        if (value is not null)
            Panel = ResultsPanel.None;
    }

    partial void OnPanelChanged(ResultsPanel value)
    {
        if (value != ResultsPanel.None)
            Selected = null;
        // O texto traz nomes de arquivos: só existe enquanto a prévia está aberta.
        if (value == ResultsPanel.CopyList)
            CopyList.Show(_all.Select(i => i.Item));
        else
            CopyList.Clear();
    }

    // Desmarcar não tira a linha da lista de marcados na hora: um clique errado pode ser desfeito ali mesmo.
    private void OnSelectionChanged()
    {
        if (!Selection.HasMarks)
            OnlyMarked = false;
        ReviewCommand.NotifyCanExecuteChanged();
        OnPropertyChanged(nameof(HiddenMarksText));
    }

    private void Load()
    {
        _all = _session.Items;
        _category = null;
        Panel = ResultsPanel.None;
        ShowSmallDuplicates = false;
        Categories =
        [
            new(null, "Tudo", ApplyCategory, isSelected: true),
            .. _session.Prepared.Categories.Select(c => new FilterOption<ItemCategory>(c, Formatting.Name(c), ApplyCategory)),
        ];
        Selected = null;
        Question.Clear();
        Refresh();
        OnPropertyChanged(nameof(HasReport));
        OnPropertyChanged(nameof(AlmostFree));
        OnPropertyChanged(nameof(AlmostFreeText));
        OnPropertyChanged(nameof(EmptyTitle));
        OnPropertyChanged(nameof(EmptyText));
        OnPropertyChanged(nameof(ProtectedText));
    }

    private bool Matches(ResultItemViewModel i) => OnlyMarked
        ? i.IsMarked
        : (ShowSmallDuplicates || IsSearching || !i.IsSmallDuplicate) && Passes(i);

    private bool Passes(ResultItemViewModel i) => (ShowProtected || !i.IsBlocked)
            && (!OnlyGoneForGood || i.Comeback == Comeback.No)
            && (_category is null || i.Item.Category == _category)
            && (_action is null || i.Action == _action)
            && i.Path.Contains(Search.Trim(), StringComparison.OrdinalIgnoreCase);

    /// <summary>Nenhum filtro e a ordem original: a lista já vem pronta da análise.</summary>
    private bool IsUnfiltered => !OnlyMarked && !OnlyGoneForGood && !ShowSmallDuplicates && !ShowProtected && _category is null && _action is null && Sort == ResultSort.Recommendation && Descending && !IsSearching;

    private void Refresh()
    {
        var filtered = _all.Where(Matches);
        // A origem já vem do maior para o menor, e OrderBy mantém essa ordem entre iguais.
        var ordered = (Sort, Descending) switch
        {
            (ResultSort.Recommendation, true) => filtered.OrderByDescending(i => i.Action),
            (ResultSort.Recommendation, false) => filtered.OrderBy(i => i.Action),
            (ResultSort.Name, false) => filtered.OrderBy(i => i.Name, StringComparer.CurrentCultureIgnoreCase),
            (ResultSort.Name, true) => filtered.OrderByDescending(i => i.Name, StringComparer.CurrentCultureIgnoreCase),
            (ResultSort.Confidence, true) => filtered.OrderByDescending(i => i.ConfidenceLevel),
            (ResultSort.Confidence, false) => filtered.OrderBy(i => i.ConfidenceLevel),
            (_, false) => filtered.Reverse(),
            _ => filtered,
        };
        var selected = Selected;
        _refreshing = true; // fechar e reabrir o mesmo item aqui não cancela a pergunta dele
        Items = IsUnfiltered ? _session.Prepared.Open : [.. ordered];
        // A lista visual limpa a seleção ao trocar de conteúdo; o item continua aberto se ainda aparece.
        Selected = selected is not null && Items.Contains(selected) ? selected : null;
        _refreshing = false;
        Question.Show(Selected);
        _small = OnlyMarked || IsSearching ? default
            : _all.Where(i => i.IsSmallDuplicate && Passes(i)).Aggregate(default((int Count, long Bytes)), (t, i) => (t.Count + 1, t.Bytes + i.Item.Facts.SizeBytes));
        OnPropertyChanged(nameof(CountText));
        OnPropertyChanged(nameof(TotalText));
        OnPropertyChanged(nameof(IsEmpty));
        OnPropertyChanged(nameof(HasSmallDuplicates));
        OnPropertyChanged(nameof(SmallDuplicatesText));
        OnPropertyChanged(nameof(HiddenMarksText));
    }
}
