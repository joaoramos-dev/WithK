using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Threading;
using WithK.App.ViewModels;

namespace WithK.App.Views;

public partial class ResultsPage : UserControl
{
    // Abaixo destas larguras da lista, a coluna some; o conteúdo dela continua nos detalhes.
    private const double RoomForReason = 860, RoomForCategory = 700, RoomForAction = 520, WidePage = 1000;

    public static readonly DependencyProperty ReasonWidthProperty = DependencyProperty.Register(
        nameof(ReasonWidth), typeof(GridLength), typeof(ResultsPage), new PropertyMetadata(new GridLength(2, GridUnitType.Star)));

    public static readonly DependencyProperty CategoryWidthProperty = DependencyProperty.Register(
        nameof(CategoryWidth), typeof(GridLength), typeof(ResultsPage), new PropertyMetadata(new GridLength(104)));

    public static readonly DependencyProperty ActionWidthProperty = DependencyProperty.Register(
        nameof(ActionWidth), typeof(GridLength), typeof(ResultsPage), new PropertyMetadata(new GridLength(112)));

    public static readonly DependencyProperty ConfidenceWidthProperty = DependencyProperty.Register(
        nameof(ConfidenceWidth), typeof(GridLength), typeof(ResultsPage), new PropertyMetadata(new GridLength(96)));

    public static readonly DependencyProperty DetailsWidthProperty = DependencyProperty.Register(
        nameof(DetailsWidth), typeof(double), typeof(ResultsPage), new PropertyMetadata(360d));

    public static readonly DependencyProperty IsNarrowProperty = DependencyProperty.Register(
        nameof(IsNarrow), typeof(bool), typeof(ResultsPage), new PropertyMetadata(false));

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

    public GridLength ActionWidth { get => (GridLength)GetValue(ActionWidthProperty); set => SetValue(ActionWidthProperty, value); }

    public GridLength ConfidenceWidth { get => (GridLength)GetValue(ConfidenceWidthProperty); set => SetValue(ConfidenceWidthProperty, value); }

    /// <summary>A área da lista só comporta o essencial.</summary>
    public bool IsNarrow { get => (bool)GetValue(IsNarrowProperty); set => SetValue(IsNarrowProperty, value); }

    public double DetailsWidth { get => (double)GetValue(DetailsWidthProperty); set => SetValue(DetailsWidthProperty, value); }

    private void ListArea_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        ReasonWidth = e.NewSize.Width >= RoomForReason ? new GridLength(2, GridUnitType.Star) : new GridLength(0);
        CategoryWidth = e.NewSize.Width >= RoomForCategory ? new GridLength(104) : new GridLength(0);
        var room = e.NewSize.Width >= RoomForAction;
        IsNarrow = !room;
        ActionWidth = room ? new GridLength(112) : new GridLength(0);
        // Só cabe o símbolo: o nome da confiança continua nos detalhes.
        ConfidenceWidth = new GridLength(room ? 96 : 20);
        ConfidenceHeader.Visibility = ActionHeader.Visibility = room ? Visibility.Visible : Visibility.Hidden;
    }

    /// <summary>Espaço marca a linha com foco. Clicar ou navegar só abre os detalhes.</summary>
    private void List_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Space || e.OriginalSource is not ListBoxItem { DataContext: ResultItemViewModel item })
            return;
        _viewModel?.Selection.ToggleCommand.Execute(item);
        e.Handled = true;
    }

    private void Announce(object? sender, DataTransferEventArgs e)
    {
        if (sender is TextBlock { Text.Length: > 0 } text)
            UIElementAutomationPeer.CreatePeerForElement(text)?.RaiseAutomationEvent(AutomationEvents.LiveRegionChanged);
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
