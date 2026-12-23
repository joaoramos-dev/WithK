using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using WithK.Application.Abstractions;
using WithK.Application.Assistant;
using WithK.Infrastructure.Apps;
using WithK.Infrastructure.Cleanup;
using WithK.Infrastructure.FileSystem;
using WithK.Infrastructure.Fingerprinting;
using WithK.Infrastructure.Logging;
using WithK.Infrastructure.Persistence;
using WithK.Infrastructure.SystemContext;
using WithK.Infrastructure.Windows;

namespace WithK.Infrastructure;

public static class ServiceCollectionExtensions
{
    /// <summary>Registra as implementações Windows das portas da camada de aplicação.</summary>
    public static IServiceCollection AddWithKInfrastructure(this IServiceCollection services)
    {
        services.AddSingleton<IClock, SystemClock>();
        services.AddSingleton<IAppDataPaths, AppDataPaths>();
        services.AddSingleton<IFileSystemScanner, FileSystemScanner>();
        services.AddSingleton<IVolumeInfoProvider, VolumeInfoProvider>();
        services.AddSingleton<IFileIdentityReader, FileIdentityReader>();
        services.AddSingleton<IContentHasher, ContentHasher>();
        services.AddSingleton<ISystemContextProvider, SystemContextProvider>();
        services.AddSingleton<IAppRuleSource, JsonAppRuleSource>();
        services.AddSingleton<IFileUsageProbe, FileUsageProbe>();
        services.AddSingleton<IDriveSpaceProvider, DriveSpaceProvider>();
        services.AddSingleton<IFileRevealer, FileRevealer>();
        services.AddSingleton<ILastAnalysisStore, LastAnalysisStore>();
        services.AddSingleton<IAssistantSettingsStore, AssistantSettingsStore>();
        services.AddSingleton<IFileHolder, FileHolder>();
        services.AddSingleton<IQuarantineStore, QuarantineStore>();
        services.AddSingleton<IOperationJournal, OperationJournal>();
        services.AddLogging(b =>
        {
            b.SetMinimumLevel(LogLevel.Information);
            b.Services.AddSingleton<ILoggerProvider, FileLoggerProvider>(sp =>
                new FileLoggerProvider(sp.GetRequiredService<IAppDataPaths>(), sp.GetRequiredService<IClock>()));
        });
        return services;
    }
}
