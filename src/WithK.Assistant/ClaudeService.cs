using System.Net.Http;
using System.Text.Json;
using Anthropic;
using Anthropic.Exceptions;
using Anthropic.Models.Messages;
using WithK.Application.Assistant;

namespace WithK.Assistant;

/// <summary>API da Anthropic, pelo pacote oficial.</summary>
internal static class ClaudeService
{
    /// <summary>Inclui o raciocínio do modelo, que conta no limite e não aparece na resposta.</summary>
    private const int MaxTokens = 8000;

    public static async Task<IReadOnlyList<string>> ModelsAsync(HttpClient http, Uri address, string key, CancellationToken cancellationToken)
    {
        using var client = Create(http, address, key);
        return await Translate(async () =>
        {
            var page = await client.Models.List(cancellationToken: cancellationToken).ConfigureAwait(false);
            return (IReadOnlyList<string>)[.. page.Items.Select(m => m.ID)];
        }).ConfigureAwait(false);
    }

    public static async Task<string> AskAsync(HttpClient http, Uri address, string key, string model, AssistantQuestion question, CancellationToken cancellationToken)
    {
        using var client = Create(http, address, key);
        return await Translate(async () =>
        {
            var response = await client.Messages.Create(new MessageCreateParams
            {
                Model = model,
                MaxTokens = MaxTokens,
                System = AssistantQuestion.Instructions,
                Messages = [new UserMessageParam { Content = question.Data }],
                OutputConfig = new OutputConfig
                {
                    Format = new JsonOutputFormat { Schema = JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(AssistantQuestion.Schema)! },
                },
            }, cancellationToken).ConfigureAwait(false);
            return response.StopReason?.Raw() switch
            {
                "end_turn" => string.Concat(response.Content.Select(b => b.Value).OfType<TextBlock>().TakeLast(1).Select(t => t.Text)),
                "refusal" => throw new AssistantException(AssistantFailure.Refused),
                "max_tokens" or "model_context_window_exceeded" => throw new AssistantException(AssistantFailure.CutOff),
                _ => throw new AssistantException(AssistantFailure.BadFormat),
            };
        }).ConfigureAwait(false);
    }

    /// <summary>
    /// Endereço, chave e telemetria sempre explícitos: o pacote os leria das variáveis de ambiente. Sem nova tentativa
    /// automática, para uma pergunta nunca ser cobrada duas vezes sem o usuário pedir.
    /// </summary>
    private static AnthropicClient Create(HttpClient http, Uri address, string key) => new()
    {
        HttpClient = http,
        BaseUrl = address.GetLeftPart(UriPartial.Path).TrimEnd('/'),
        ApiKey = key,
        AuthToken = null,
        MaxRetries = 0,
        OpenTelemetry = false,
        Timeout = http.Timeout,
    };

    private static async Task<T> Translate<T>(Func<Task<T>> call)
    {
        try
        {
            return await call().ConfigureAwait(false);
        }
        catch (AnthropicApiException ex)
        {
            throw new AssistantException(Transport.FailureOf(ex.StatusCode, ex.Message));
        }
        catch (AnthropicInvalidDataException)
        {
            throw new AssistantException(AssistantFailure.ServiceError);
        }
    }
}
