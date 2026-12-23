namespace WithK.Application.Assistant;

/// <summary>Onde o modelo escolhido roda, até onde o WithK consegue conferir.</summary>
public enum ModelLocation
{
    /// <summary>Confirmado: os arquivos do modelo estão nesta máquina.</summary>
    ThisMachine,

    /// <summary>O serviço local não prova onde o modelo roda. Tratado como nuvem.</summary>
    Unconfirmed,

    Cloud,
}

/// <summary>
/// Porta da IA opcional: recebe um texto pronto e devolve texto. Não conhece itens, seleção, quarentena nem remoção, e
/// nada no WithK decide a partir da resposta (docs/fase-13-plano.md).
/// </summary>
public interface IExplanationProvider
{
    Task<IReadOnlyList<string>> ModelsAsync(AssistantSettings settings, CancellationToken cancellationToken);

    Task<ModelLocation> LocateAsync(AssistantSettings settings, CancellationToken cancellationToken);

    /// <param name="shown">
    /// O que o usuário viu antes de autorizar. Se o texto só podia ficar nesta máquina e isso deixou de ser verdade,
    /// nada é enviado (<see cref="AssistantFailure.NoLongerLocal"/>).
    /// </param>
    Task<string> AskAsync(AssistantSettings settings, AssistantQuestion question, ModelLocation shown, CancellationToken cancellationToken);
}

/// <summary>Chaves de API, fora dos arquivos do WithK.</summary>
public interface ISecretStore
{
    bool Has(string name);

    string? Read(string name);

    void Save(string name, string secret);

    void Remove(string name);
}

public interface IAssistantSettingsStore
{
    /// <summary>Desligada quando não há nada gravado ou o arquivo não é válido.</summary>
    AssistantSettings Load();

    void Save(AssistantSettings settings);
}

public enum AssistantFailure
{
    Unexpected,
    BadAddress,
    MissingKey,
    InvalidKey,
    NoCredit,
    RateLimited,
    ServiceOff,
    Offline,
    ServiceError,
    Rejected,
    ModelNotFound,
    Refused,
    CutOff,
    BadFormat,
    TimedOut,
    TooLarge,
    NoLongerLocal,
}

/// <summary>Falha já traduzida. A mensagem original não é guardada: ela pode repetir a chave ou o que foi enviado.</summary>
public sealed class AssistantException(AssistantFailure failure) : Exception("IA: " + failure)
{
    public AssistantFailure Failure { get; } = failure;
}
