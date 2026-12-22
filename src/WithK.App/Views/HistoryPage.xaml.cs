using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using WithK.App.ViewModels;

namespace WithK.App.Views;

public partial class HistoryPage : UserControl
{
    public HistoryPage() => InitializeComponent();

    /// <summary>Espaço marca o item em foco, como na lista de resultados.</summary>
    private void List_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Space || (e.OriginalSource as ListBoxItem)?.DataContext is not QuarantineItemViewModel item)
            return;
        item.IsMarked = !item.IsMarked;
        e.Handled = true;
    }

    private void Announce(object? sender, DataTransferEventArgs e)
    {
        if (sender is TextBlock { Text.Length: > 0 } text)
            UIElementAutomationPeer.CreatePeerForElement(text)?.RaiseAutomationEvent(AutomationEvents.LiveRegionChanged);
    }
}
