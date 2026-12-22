using System.ComponentModel;
using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Threading;
using WithK.App.ViewModels;

namespace WithK.App.Views;

public partial class RemovalPage : UserControl
{
    private RemovalViewModel? _viewModel;

    public RemovalPage()
    {
        InitializeComponent();
        Loaded += (_, _) => Attach(DataContext as RemovalViewModel);
        Unloaded += (_, _) => Attach(null);
    }

    private void Attach(RemovalViewModel? viewModel)
    {
        if (_viewModel is not null)
            _viewModel.PropertyChanged -= OnChanged;
        _viewModel = viewModel;
        if (_viewModel is null)
            return;
        _viewModel.PropertyChanged += OnChanged;
        FocusSafeButton();
    }

    private void OnChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(RemovalViewModel.Stage))
            FocusSafeButton();
    }

    /// <summary>O foco começa sempre no botão que não move nada: Enter por reflexo nunca confirma.</summary>
    private void FocusSafeButton() => Dispatcher.BeginInvoke(DispatcherPriority.Input, () =>
    {
        if (_viewModel is { } vm)
            (vm.IsRunning ? CancelButton : BackButton).Focus();
    });

    private void LowConfidenceText_Click(object sender, MouseButtonEventArgs e) => LowConfidence.IsChecked = LowConfidence.IsChecked != true;

    private void Announce(object? sender, DataTransferEventArgs e)
    {
        if (sender is TextBlock { Text.Length: > 0 } text)
            UIElementAutomationPeer.CreatePeerForElement(text)?.RaiseAutomationEvent(AutomationEvents.LiveRegionChanged);
    }
}
