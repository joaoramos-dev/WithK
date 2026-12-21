using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Data;

namespace WithK.App.Views;

public partial class AnalysisPage : UserControl
{
    public AnalysisPage() => InitializeComponent();

    /// <summary>O WPF não avisa sozinho que uma região dinâmica mudou.</summary>
    private void Announce(object sender, DataTransferEventArgs e)
    {
        if (sender is TextBlock { Text.Length: > 0 } text)
            UIElementAutomationPeer.CreatePeerForElement(text)?.RaiseAutomationEvent(AutomationEvents.LiveRegionChanged);
    }
}
