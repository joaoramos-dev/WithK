using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace WithK.App.ViewModels;

public sealed partial class ShellViewModel : ObservableObject
{
    private readonly ResultsViewModel _results;

    [ObservableProperty]
    private PageViewModel _current;

    public ShellViewModel(DashboardViewModel dashboard, AnalysisViewModel analysis, ResultsViewModel results, HistoryViewModel history)
    {
        ArgumentNullException.ThrowIfNull(dashboard);
        Analysis = analysis;
        _results = results;
        Pages = [dashboard, analysis, results, history];
        foreach (var page in Pages)
        {
            page.NavigationRequested += (_, key) => Navigate(Pages.First(p => p.Key == key));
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

    public IReadOnlyList<PageViewModel> Pages { get; }

    public AnalysisViewModel Analysis { get; }

    public string Version { get; } = "v" + (typeof(ShellViewModel).Assembly.GetName().Version?.ToString(3) ?? "0.0.0");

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
