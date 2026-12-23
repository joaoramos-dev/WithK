using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using WithK.App.ViewModels;

namespace WithK.App.Views;

public partial class AssistantPage : UserControl
{
    public AssistantPage() => InitializeComponent();

    /// <summary>A chave vai direto do campo para o Windows. O campo é limpo de qualquer forma.</summary>
    private void SaveKey_Click(object sender, RoutedEventArgs e)
    {
        if (DataContext is AssistantViewModel vm)
            vm.SaveKey(Key.Password);
        Key.Clear();
    }

    private void EnabledText_Click(object sender, MouseButtonEventArgs e) => Enabled.IsChecked = Enabled.IsChecked != true;

    private void Announce(object? sender, DataTransferEventArgs e)
    {
        if (sender is TextBlock { Text.Length: > 0 } text)
            UIElementAutomationPeer.CreatePeerForElement(text)?.RaiseAutomationEvent(AutomationEvents.LiveRegionChanged);
    }
}
