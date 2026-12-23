using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace WithK.App.ViewModels;

public sealed partial class ShellViewModel : ObservableObject
{
    private readonly ResultsViewModel _results;
    private readonly IReadOnlyList<PageViewModel> _all;

    [ObservableProperty]
    private PageViewModel _current;

    public ShellViewModel(DashboardViewModel dashboard, AnalysisViewModel analysis, ResultsViewModel results, HistoryViewModel history, RemovalViewModel removal, PurgeViewModel purge, AssistantViewModel assistant)
    {
        ArgumentNullException.ThrowIfNull(dashboard);
        Analysis = analysis;
        _results = results;
        Removal = removal;
        Purge = purge;
        ArgumentNullException.ThrowIfNull(history);
        Quarantine = history.Quarantine;
        Pages = [dashboard, analysis, results, history, assistant];
        _all = [.. Pages, removal, purge];
        foreach (var page in _all)
        {
            page.NavigationRequested += (_, key) => Navigate(PageOf(key));
            // O item do menu só muda IsCurrent. Um comando não serve: leitores de tela mudam o estado sem clicar.
            page.PropertyChanged += (_, e) =>
            {
                if (e.PropertyName == nameof(PageViewModel.IsCurrent) && page.IsCurrent && page != Current)
                    Navigate(page);
            };
        }
        _current = dashboard;
        dashboard.IsCurrent = true;
        dashboard.OnActivated();
    }

    /// <summary>Páginas do menu.</summary>
    public IReadOnlyList<PageViewModel> Pages { get; }

    public RemovalViewModel Removal { get; }

    public PurgeViewModel Purge { get; }

    public QuarantineViewModel Quarantine { get; }

    public AnalysisViewModel Analysis { get; }

    public string Version { get; } = "v" + (typeof(ShellViewModel).Assembly.GetName().Version?.ToString(3) ?? "0.0.0");

    /// <summary>Aberto como administrador, um engano alcança mais arquivos. O WithK nunca pede isso.</summary>
    public bool IsElevated { get; init; } = Environment.IsPrivilegedProcess;

    public PageViewModel PageOf(PageKey key) => _all.First(p => p.Key == key);

    [RelayCommand]
    private void Navigate(PageViewModel? page)
    {
        if (page is null)
            return;
        Current.IsCurrent = false;
        Current = page;
        page.IsCurrent = true;
        page.OnActivated();
    }

    [RelayCommand]
    private void OpenAnalysis() => Navigate(Analysis);

    [RelayCommand]
    private void Search()
    {
        Navigate(_results);
        _results.RequestSearchFocus();
    }
}
