using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using WithK.App.ViewModels;

namespace WithK.App.Views;

public partial class ResultsPage : UserControl
{
    // Abaixo destas larguras da lista, a coluna some; o conteúdo dela continua nos detalhes.
    private const double RoomForReason = 720, RoomForCategory = 500, WidePage = 1000;

    public static readonly DependencyProperty ReasonWidthProperty = DependencyProperty.Register(
        nameof(ReasonWidth), typeof(GridLength), typeof(ResultsPage), new PropertyMetadata(new GridLength(2, GridUnitType.Star)));

    public static readonly DependencyProperty CategoryWidthProperty = DependencyProperty.Register(
        nameof(CategoryWidth), typeof(GridLength), typeof(ResultsPage), new PropertyMetadata(new GridLength(118)));

    public static readonly DependencyProperty DetailsWidthProperty = DependencyProperty.Register(
        nameof(DetailsWidth), typeof(double), typeof(ResultsPage), new PropertyMetadata(360d));

    private ResultsViewModel? _viewModel;

    public ResultsPage()
    {
        InitializeComponent();
        Loaded += (_, _) => Attach(DataContext as ResultsViewModel);
        Unloaded += (_, _) => Attach(null);
        SizeChanged += (_, e) => DetailsWidth = e.NewSize.Width < WidePage ? 300 : 360;
    }

    public GridLength ReasonWidth { get => (GridLength)GetValue(ReasonWidthProperty); set => SetValue(ReasonWidthProperty, value); }

    public GridLength CategoryWidth { get => (GridLength)GetValue(CategoryWidthProperty); set => SetValue(CategoryWidthProperty, value); }

    public double DetailsWidth { get => (double)GetValue(DetailsWidthProperty); set => SetValue(DetailsWidthProperty, value); }

    private void ListArea_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        ReasonWidth = e.NewSize.Width >= RoomForReason ? new GridLength(2, GridUnitType.Star) : new GridLength(0);
        CategoryWidth = e.NewSize.Width >= RoomForCategory ? new GridLength(118) : new GridLength(0);
    }

    private void Attach(ResultsViewModel? viewModel)
    {
        if (_viewModel is not null)
            _viewModel.SearchFocusRequested -= OnSearchFocusRequested;
        _viewModel = viewModel;
        if (_viewModel is null)
            return;
        _viewModel.SearchFocusRequested += OnSearchFocusRequested;
        OnSearchFocusRequested(this, EventArgs.Empty);
        if (_viewModel.Selected is { } selected)
            List.ScrollIntoView(selected);
    }

    private void OnSearchFocusRequested(object? sender, EventArgs e)
    {
        if (_viewModel is not { WantsSearchFocus: true })
            return;
        _viewModel.WantsSearchFocus = false;
        // Espera a página terminar de aparecer: antes disso o campo não aceita foco.
        Dispatcher.BeginInvoke(DispatcherPriority.Input, () =>
        {
            SearchBox.Focus();
            SearchBox.SelectAll();
        });
    }
}
