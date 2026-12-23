using System.IO;
using System.Net.Http;
using WithK.Application.Assistant;

namespace WithK.Assistant;

/// <summary>Escolhe o serviço, confere endereço, chave e destino, e traduz as falhas. Uma chamada por vez.</summary>
public sealed class ExplanationProvider(ISecretStore secrets) : IExplanationProvider, IDisposable
{
    private readonly SemaphoreSlim _one = new(1);

    /// <summary>Só os testes trocam, para levar um endereço https a um servidor falso nesta máquina.</summary>
    internal Func<Uri, Uri> Route { get; init; } = address => address;

    /// <summary>Só os testes trocam, para não esperar minutos.</summary>
    internal TimeSpan? MaxWait { get; init; }

    public Task<IReadOnlyList<string>> ModelsAsync(AssistantSettings settings, CancellationToken cancellationToken) =>
        RunAsync(settings, needsModel: false, (http, address, key) => settings.Service == AssistantService.Claude
            ? ClaudeService.ModelsAsync(http, address, key!, cancellationToken)
            : ChatService.ModelsAsync(http, settings, address, key, cancellationToken), cancellationToken);

    public Task<ModelLocation> LocateAsync(AssistantSettings settings, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(settings);
        return !settings.IsLocalService
            ? Task.FromResult(ModelLocation.Cloud)
            : RunAsync(settings, needsModel: true, (http, address, _) => ChatService.LocateAsync(http, settings, address, cancellationToken), cancellationToken);
    }

    public Task<string> AskAsync(AssistantSettings settings, AssistantQuestion question, ModelLocation shown, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(question);
        return RunAsync(settings, needsModel: true, async (http, address, key) =>
        {
            // O modelo pode ter sido trocado depois que a tela disse "fica nesta máquina".
            if (shown == ModelLocation.ThisMachine
                && (!settings.IsLocalService || await ChatService.LocateAsync(http, settings, address, cancellationToken).ConfigureAwait(false) != ModelLocation.ThisMachine))
                throw new AssistantException(AssistantFailure.NoLongerLocal);
            return settings.Service == AssistantService.Claude
                ? await ClaudeService.AskAsync(http, address, key!, settings.Model, question, cancellationToken).ConfigureAwait(false)
                : await ChatService.AskAsync(http, settings, address, key, question, cancellationToken).ConfigureAwait(false);
        }, cancellationToken);
    }

    public void Dispose() => _one.Dispose();

    private async Task<T> RunAsync<T>(AssistantSettings settings, bool needsModel, Func<HttpClient, Uri, string?, Task<T>> call, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(settings);
        if (!settings.Enabled)
            throw new InvalidOperationException("A IA está desligada.");
        if (settings.Endpoint is not { } address)
            throw new AssistantException(AssistantFailure.BadAddress);
        if (needsModel && string.IsNullOrWhiteSpace(settings.Model))
            throw new AssistantException(AssistantFailure.ModelNotFound);

        await _one.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var key = settings.SecretName is { } name ? secrets.Read(name) ?? throw new AssistantException(AssistantFailure.MissingKey) : null;
            using var http = Transport.Create(settings.IsLocalService);
            http.Timeout = MaxWait ?? http.Timeout;
            return await call(http, Route(address), key).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            throw new AssistantException(AssistantFailure.TimedOut);
        }
        catch (Exception ex) when (ex is not (AssistantException or OperationCanceledException))
        {
            // Sem a exceção original: a mensagem dela pode repetir o endereço, a chave ou o que foi enviado.
            throw new AssistantException(FailureOf(ex, settings.IsLocalService));
        }
        finally
        {
            _one.Release();
        }
    }

    private static AssistantFailure FailureOf(Exception? ex, bool local)
    {
        for (; ex is not null; ex = ex.InnerException)
        {
            if (ex is AssistantException known)
                return known.Failure;
            if (ex is TimeoutException)
                return AssistantFailure.TimedOut;
            if (ex is HttpRequestException or IOException)
                return local ? AssistantFailure.ServiceOff : AssistantFailure.Offline;
        }
        return AssistantFailure.Unexpected;
    }
}
