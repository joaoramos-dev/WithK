using System.ComponentModel;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Threading;
using WithK.App.ViewModels;

namespace WithK.App.Views;

public partial class QuestionView : UserControl
{
    private QuestionViewModel? _viewModel;

    public QuestionView()
    {
        InitializeComponent();
        Loaded += (_, _) => Attach(DataContext as QuestionViewModel);
        Unloaded += (_, _) => Attach(null);
    }

    private void Attach(QuestionViewModel? viewModel)
    {
        if (_viewModel is not null)
            _viewModel.PropertyChanged -= OnChanged;
        _viewModel = viewModel;
        if (_viewModel is not null)
            _viewModel.PropertyChanged += OnChanged;
    }

    /// <summary>
    /// O botão com foco some a cada etapa. Quem estava neste bloco segue nele, e na prévia o foco vai para o botão que
    /// não envia: Enter por reflexo nunca autoriza.
    /// </summary>
    private void OnChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(QuestionViewModel.Stage) || !IsKeyboardFocusWithin)
            return;
        Dispatcher.BeginInvoke(DispatcherPriority.Input, () =>
        {
            Button? next = _viewModel?.Stage switch
            {
                QuestionStage.Ready => AskButton,
                QuestionStage.Checking or QuestionStage.Waiting => StopButton,
                QuestionStage.Preview => BackButton,
                QuestionStage.Answered => AgainButton,
                QuestionStage.Failed => RetryButton,
                _ => null,
            };
            next?.Focus();
        });
    }

    private void Announce(object? sender, DataTransferEventArgs e)
    {
        if (sender is TextBlock { Text.Length: > 0, IsVisible: true } text)
            UIElementAutomationPeer.CreatePeerForElement(text)?.RaiseAutomationEvent(AutomationEvents.LiveRegionChanged);
    }
}
