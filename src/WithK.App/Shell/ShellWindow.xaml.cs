using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Data;
using System.Windows.Interop;
using System.Windows.Media.Animation;
using WithK.App.ViewModels;

namespace WithK.App.Shell;

public partial class ShellWindow : Window
{
    private readonly ShellViewModel _viewModel;

    public ShellWindow(ShellViewModel viewModel)
    {
        _viewModel = viewModel;
        DataContext = viewModel;
        InitializeComponent();
        if (!SystemParameters.HighContrast)
            SourceInitialized += (_, _) => UseDarkTitleBar();
    }

    /// <summary>O usuário tentou abrir o programa de novo.</summary>
    public void BringToFront()
    {
        if (WindowState == WindowState.Minimized)
            SystemCommands.RestoreWindow(this);
        Activate();
    }

    /// <summary>Fechar no meio de uma análise, remoção, devolução ou exclusão a cancela e espera o arquivo atual terminar.</summary>
    protected override async void OnClosing(CancelEventArgs e)
    {
        ArgumentNullException.ThrowIfNull(e);
        base.OnClosing(e);
        if (e.Cancel || (!_viewModel.Analysis.IsRunning && !_viewModel.Removal.IsRunning && !_viewModel.Purge.IsRunning && !_viewModel.Quarantine.IsRestoring))
            return;
        e.Cancel = true;
        await Task.WhenAll(_viewModel.Analysis.StopAsync(), _viewModel.Removal.StopAsync(), _viewModel.Purge.StopAsync(), _viewModel.Quarantine.StopAsync());
        // Fora do evento atual: o WPF não aceita Close() enquanto ainda processa este fechamento.
        await Dispatcher.InvokeAsync(Close);
    }

    private void Page_TargetUpdated(object? sender, DataTransferEventArgs e)
    {
        // Duração zero quando as animações do Windows estão desligadas (Design/Theme.cs).
        if (FindResource("Motion.Normal") is Duration { HasTimeSpan: true, TimeSpan.Ticks: > 0 } duration)
            Page.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, duration));
    }

    private void UseDarkTitleBar()
    {
        const int DWMWA_USE_IMMERSIVE_DARK_MODE = 20;
        var hwnd = new WindowInteropHelper(this).Handle;
        int enabled = 1;
        // Falha silenciosa em versões sem suporte: só afeta a cor da barra de título.
        _ = NativeMethods.DwmSetWindowAttribute(hwnd, DWMWA_USE_IMMERSIVE_DARK_MODE, ref enabled, sizeof(int));
    }

    private static partial class NativeMethods
    {
        [LibraryImport("dwmapi.dll")]
        internal static partial int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);
    }
}
