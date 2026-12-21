using Microsoft.Extensions.DependencyInjection;
using WithK.App.Shell;
using WithK.App.ViewModels;
using WithK.Application.Abstractions;
using WithK.Application.Pipeline.Classification;
using WithK.Application.Pipeline.Context;
using WithK.Application.Pipeline.Discovery;
using WithK.Application.Pipeline.Fingerprinting;
using WithK.Infrastructure;

namespace WithK.App;

/// <summary>Único ponto onde a UI conhece a camada de infraestrutura.</summary>
public static class CompositionRoot
{
    public static ServiceProvider Build()
    {
        var services = new ServiceCollection();
        services.AddWithKInfrastructure();
        services.AddTransient<DiscoveryStage>();
        services.AddTransient<FingerprintStage>();
        services.AddTransient<ContextStage>();
        services.AddTransient<CacheMeasureStage>();
        services.AddTransient<ClassificationStage>();

        services.AddSingleton<ShellViewModel>();
        services.AddSingleton<ShellWindow>();

        var provider = services.BuildServiceProvider(new ServiceProviderOptions { ValidateOnBuild = true, ValidateScopes = true });
        provider.GetRequiredService<IAppDataPaths>().EnsureCreated();
        return provider;
    }
}
