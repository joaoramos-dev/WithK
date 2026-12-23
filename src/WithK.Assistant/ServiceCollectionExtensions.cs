using Microsoft.Extensions.DependencyInjection;
using WithK.Application.Assistant;

namespace WithK.Assistant;

public static class ServiceCollectionExtensions
{
    public static IServiceCollection AddWithKAssistant(this IServiceCollection services)
    {
        services.AddSingleton<ISecretStore, CredentialStore>();
        services.AddSingleton<IExplanationProvider, ExplanationProvider>();
        return services;
    }
}
