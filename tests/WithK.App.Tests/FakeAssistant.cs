using WithK.Application.Assistant;

namespace WithK.App.Tests;

/// <summary>IA, cofre e configurações em memória. Guarda tudo o que seria enviado.</summary>
internal sealed class FakeAssistant : IExplanationProvider, ISecretStore, IAssistantSettingsStore
{
    public const string Good = """{"o_que_e":"Cache do editor, refeito quando ele abre.","programa":"Editor Antigo","conferir":["Feche o programa.","Veja se ele ainda está instalado."],"certeza":"media"}""";

    public AssistantSettings Settings { get; set; } = AssistantSettings.Off;

    public ModelLocation Location { get; set; } = ModelLocation.Cloud;

    public string Answer { get; set; } = Good;

    public AssistantFailure? Failure { get; set; }

    /// <summary>Segura a resposta até o teste liberar ou o usuário cancelar.</summary>
    public TaskCompletionSource? Hold { get; set; }

    public int Calls { get; private set; }

    public List<(AssistantSettings Settings, AssistantQuestion Question, ModelLocation Shown)> Asked { get; } = [];

    public Dictionary<string, string> Secrets { get; } = [];

    public IReadOnlyList<string> Models { get; set; } = ["llama3.2:3b", "qwen3:8b"];

    public Task<IReadOnlyList<string>> ModelsAsync(AssistantSettings settings, CancellationToken cancellationToken) => Reply(Models, cancellationToken);

    public Task<ModelLocation> LocateAsync(AssistantSettings settings, CancellationToken cancellationToken) => Reply(Location, cancellationToken);

    public async Task<string> AskAsync(AssistantSettings settings, AssistantQuestion question, ModelLocation shown, CancellationToken cancellationToken)
    {
        Asked.Add((settings, question, shown));
        if (Hold is { } hold)
            await hold.Task.WaitAsync(cancellationToken);
        return await Reply(Answer, cancellationToken);
    }

    public bool Has(string name) => Secrets.ContainsKey(name);

    public string? Read(string name) => Secrets.GetValueOrDefault(name);

    public void Save(string name, string secret) => Secrets[name] = secret.Length == 0 || secret.Contains(' ') ? throw new AssistantException(AssistantFailure.InvalidKey) : secret;

    public void Remove(string name) => Secrets.Remove(name);

    public AssistantSettings Load() => Settings;

    public void Save(AssistantSettings settings) => Settings = settings;

    private Task<T> Reply<T>(T value, CancellationToken cancellationToken)
    {
        Calls++;
        cancellationToken.ThrowIfCancellationRequested();
        return Failure is { } failure ? Task.FromException<T>(new AssistantException(failure)) : Task.FromResult(value);
    }
}
