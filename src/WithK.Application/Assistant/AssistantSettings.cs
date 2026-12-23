namespace WithK.Application.Assistant;

public enum AssistantService
{
    Ollama,
    LmStudio,

    /// <summary>API da Anthropic, com a chave do usuário.</summary>
    Claude,

    /// <summary>Outro serviço que aceita o formato da OpenAI, no endereço informado pelo usuário.</summary>
    Compatible,
}

/// <summary>Escolhas do usuário. A chave nunca faz parte delas: fica só em <see cref="ISecretStore"/>.</summary>
/// <param name="Address">Endereço do serviço. Ignorado no Claude, que tem um só.</param>
public sealed record AssistantSettings(bool Enabled, AssistantService Service, string Model, string Address)
{
    public const string OllamaAddress = "http://127.0.0.1:11434";
    public const string LmStudioAddress = "http://127.0.0.1:1234";
    public const string ClaudeAddress = "https://api.anthropic.com";

    public static AssistantSettings Off { get; } = new(false, AssistantService.Ollama, "", OllamaAddress);

    public static string DefaultAddress(AssistantService service) => service switch
    {
        AssistantService.Ollama => OllamaAddress,
        AssistantService.LmStudio => LmStudioAddress,
        AssistantService.Claude => ClaudeAddress,
        _ => "",
    };

    /// <summary>O serviço roda nesta máquina. O modelo dele ainda pode rodar na nuvem: ver <see cref="ModelLocation"/>.</summary>
    public bool IsLocalService => Service is AssistantService.Ollama or AssistantService.LmStudio;

    public bool NeedsKey => !IsLocalService;

    /// <summary>
    /// Endereço conferido, ou null. Serviço local só no próprio computador, por número, para não depender de nome
    /// resolvido na rede. Os outros só com https, sem usuário e senha no endereço.
    /// </summary>
    public Uri? Endpoint
    {
        get
        {
            var text = Service == AssistantService.Claude ? ClaudeAddress : Address?.Trim() ?? "";
            if (!Uri.TryCreate(text, UriKind.Absolute, out var uri) || uri.UserInfo.Length > 0 || uri.Query.Length > 0 || uri.Fragment.Length > 0)
                return null;
            if (!IsLocalService)
                return uri.Scheme == Uri.UriSchemeHttps ? uri : null;
            if (uri.Scheme != Uri.UriSchemeHttp)
                return null;
            return uri.Host switch
            {
                "127.0.0.1" or "[::1]" => uri,
                "localhost" => new UriBuilder(uri) { Host = "127.0.0.1" }.Uri,
                _ => null,
            };
        }
    }

    /// <summary>
    /// Nome da chave guardada. Leva o endereço: trocar o endereço de um serviço nunca envia a chave dele a outro.
    /// </summary>
    public string? SecretName => !NeedsKey || Endpoint is not { } uri ? null : $"WithK/{Service}/{uri.GetLeftPart(UriPartial.Path).TrimEnd('/')}";
}
