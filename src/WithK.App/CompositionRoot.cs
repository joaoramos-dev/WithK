using Microsoft.Extensions.DependencyInjection;
using WithK.App.Services;
using WithK.App.Shell;
using WithK.App.ViewModels;
using WithK.Application.Abstractions;
using WithK.Application.Analysis;
using WithK.Application.Assistant;
using WithK.Application.Cleanup;
using WithK.Application.Pipeline.Classification;
using WithK.Application.Pipeline.Context;
using WithK.Application.Pipeline.Discovery;
using WithK.Application.Pipeline.Fingerprinting;
using WithK.Assistant;
using WithK.Infrastructure;

namespace WithK.App;

/// <summary>Único ponto onde a UI conhece a camada de infraestrutura.</summary>
public static class CompositionRoot
{
    /// <param name="customize">Troca serviços depois dos padrões. Só os testes usam, para não tocar nos dados reais do WithK.</param>
    public static ServiceProvider Build(Action<IServiceCollection>? customize = null)
    {
        var services = new ServiceCollection();
        services.AddWithKInfrastructure();
        services.AddWithKAssistant();
        services.AddTransient<DiscoveryStage>();
        services.AddTransient<FingerprintStage>();
        services.AddTransient<ContextStage>();
        services.AddTransient<CacheMeasureStage>();
        services.AddTransient<ClassificationStage>();

        services.AddSingleton<AnalysisRunner>();
        services.AddSingleton<RemovalPlanner>();
        services.AddSingleton<RemovalExecutor>();
        services.AddSingleton<OperationRecovery>();
        services.AddSingleton<QuarantineCatalog>();
        services.AddSingleton<QuarantinePurger>();

        services.AddSingleton<AnalysisSession>();
        services.AddSingleton<IFolderPicker, FolderPicker>();
        services.AddSingleton<IClipboardWriter, ClipboardWriter>();
        services.AddSingleton(new AnalysisDefaults(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile)));
        services.AddSingleton<SelectionViewModel>();
        services.AddSingleton<RemovalViewModel>();
        services.AddSingleton<PurgeViewModel>();
        services.AddSingleton<QuarantineViewModel>();
        services.AddSingleton<AssistantViewModel>();
        services.AddSingleton(PrivateNames.Current);
        services.AddSingleton<QuestionViewModel>();
        services.AddSingleton<CopyListViewModel>();
        services.AddSingleton<ResultsViewModel>();
        services.AddSingleton<DashboardViewModel>();
        services.AddSingleton<AnalysisViewModel>();
        services.AddSingleton<HistoryViewModel>();
        services.AddSingleton<ShellViewModel>();
        services.AddSingleton<ShellWindow>();

        customize?.Invoke(services);
        var provider = services.BuildServiceProvider(new ServiceProviderOptions { ValidateOnBuild = true, ValidateScopes = true });
        provider.GetRequiredService<IAppDataPaths>().EnsureCreated();
        return provider;
    }
}
