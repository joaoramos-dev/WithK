using System.Windows;
using System.Windows.Threading;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using WithK.App.Design;
using WithK.App.Services;
using WithK.App.Shell;
using WithK.App.ViewModels;
using WithK.Application.Abstractions;

namespace WithK.App;

[System.Diagnostics.CodeAnalysis.SuppressMessage("Design", "CA1001", Justification = "O WPF não descarta a aplicação; OnExit libera os campos.")]
public partial class App : System.Windows.Application
{
    private ServiceProvider? _services;
    private ILogger<App>? _logger;
    private SingleInstance? _instance;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        _instance = new SingleInstance();
        if (_instance.Result != InstanceResult.First)
        {
            if (_instance.Result == InstanceResult.OpenAsAdministrator)
                MessageBox.Show("O WithK já está aberto como administrador. Use aquela janela, ou feche-a antes de abrir outra.", "WithK", MessageBoxButton.OK, MessageBoxImage.Information);
            Shutdown();
            return;
        }

        _services = CompositionRoot.Build();
        _logger = _services.GetRequiredService<ILogger<App>>();
        RegisterGlobalExceptionHandlers();

        var version = typeof(App).Assembly.GetName().Version?.ToString() ?? "?";
        AppLog.Started(_logger, version, Environment.ProcessId, Environment.IsPrivilegedProcess);

        Theme.Apply(Resources, SystemParameters.HighContrast, SystemParameters.ClientAreaAnimation);
        if (_services.GetRequiredService<ILastAnalysisStore>().Load() is { } summary)
            _services.GetRequiredService<AnalysisSession>().Restore(summary);

        var window = _services.GetRequiredService<ShellWindow>();
        MainWindow = window;
        window.Show();
        _instance.Listen(() => Dispatcher.BeginInvoke(window.BringToFront));
        _ = _services.GetRequiredService<RemovalViewModel>().RecoverAsync();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        if (_logger != null)
            AppLog.Stopped(_logger, e.ApplicationExitCode);
        _services?.Dispose();
        _instance?.Dispose();
        base.OnExit(e);
    }

    private void RegisterGlobalExceptionHandlers()
    {
        DispatcherUnhandledException += OnDispatcherUnhandledException;
        AppDomain.CurrentDomain.UnhandledException += (_, args) =>
        {
            if (_logger != null)
                AppLog.Unhandled(_logger, args.ExceptionObject as Exception, args.IsTerminating);
        };
        TaskScheduler.UnobservedTaskException += (_, args) =>
        {
            if (_logger != null)
                AppLog.UnobservedTask(_logger, args.Exception);
            args.SetObserved();
        };
    }

    private void OnDispatcherUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        if (_logger != null)
            AppLog.UiException(_logger, e.Exception);
        MessageBox.Show(
            "Ocorreu um erro inesperado. Os detalhes estão no registro de diagnóstico, em %LOCALAPPDATA%\\WithK\\logs.\n\nArquivos só saem do lugar ou são excluídos depois da sua confirmação, e cada operação fica registrada em Histórico.",
            "WithK", MessageBoxButton.OK, MessageBoxImage.Error);
        e.Handled = true;
    }
}
