using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text.Json;
using WithK.Application.Assistant;

namespace WithK.Assistant;

/// <summary>Todo acesso à rede do WithK passa por um cliente criado aqui.</summary>
internal static class Transport
{
    /// <summary>Uma resposta útil tem poucos KB; a lista de modelos de um serviço grande, algumas centenas.</summary>
    internal const int MaxResponseBytes = 2 * 1024 * 1024;

    /// <summary>
    /// Sem redirecionamento, que levaria a chave e os dados a outro endereço, e sem cookies. O serviço local não passa
    /// pelo proxy do sistema: o texto sairia da máquina.
    /// </summary>
    public static HttpClient Create(bool local) => new(new LimitHandler(new SocketsHttpHandler
    {
        AllowAutoRedirect = false,
        UseCookies = false,
        UseProxy = !local,
        ConnectTimeout = TimeSpan.FromSeconds(local ? 5 : 20),
    }))
    {
        // Um modelo local grande pode levar minutos. O usuário pode cancelar antes.
        Timeout = local ? TimeSpan.FromMinutes(5) : TimeSpan.FromMinutes(2),
    };

    /// <summary>Envia e devolve o JSON. Falha com um motivo já traduzido.</summary>
    public static async Task<JsonDocument> SendAsync(HttpClient client, HttpMethod method, Uri address, string? key, byte[]? body, CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(method, address);
        if (key is not null)
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", key);
        if (body is not null)
        {
            request.Content = new ByteArrayContent(body);
            request.Content.Headers.ContentType = new MediaTypeHeaderValue("application/json");
        }
        using var response = await client.SendAsync(request, cancellationToken).ConfigureAwait(false);
        var content = await response.Content.ReadAsByteArrayAsync(cancellationToken).ConfigureAwait(false);
        if (!response.IsSuccessStatusCode)
            throw new AssistantException(FailureOf(response.StatusCode, System.Text.Encoding.UTF8.GetString(content)));
        try
        {
            return JsonDocument.Parse(content);
        }
        catch (JsonException)
        {
            throw new AssistantException(AssistantFailure.ServiceError);
        }
    }

    /// <param name="error">Só procurado por duas marcas conhecidas de falta de crédito; nunca guardado nem mostrado.</param>
    public static AssistantFailure FailureOf(HttpStatusCode status, string error)
    {
        if (status == HttpStatusCode.PaymentRequired || error.Contains("insufficient_quota", StringComparison.Ordinal) || error.Contains("credit balance is too low", StringComparison.OrdinalIgnoreCase))
            return AssistantFailure.NoCredit;
        return status switch
        {
            HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden => AssistantFailure.InvalidKey,
            HttpStatusCode.NotFound => AssistantFailure.ModelNotFound,
            HttpStatusCode.TooManyRequests => AssistantFailure.RateLimited,
            HttpStatusCode.RequestTimeout or HttpStatusCode.GatewayTimeout => AssistantFailure.TimedOut,
            HttpStatusCode.RequestEntityTooLarge => AssistantFailure.TooLarge,
            >= HttpStatusCode.BadRequest and < HttpStatusCode.InternalServerError => AssistantFailure.Rejected,
            _ => AssistantFailure.ServiceError,
        };
    }

    /// <summary>Corta uma resposta sem fim antes que ela ocupe a memória. Vale também para o pacote da Anthropic.</summary>
    private sealed class LimitHandler(HttpMessageHandler inner) : DelegatingHandler(inner)
    {
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var response = await base.SendAsync(request, cancellationToken).ConfigureAwait(false);
            var original = response.Content;
            using var kept = new MemoryStream();
            var stream = await original.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
            await using (stream.ConfigureAwait(false))
            {
                var buffer = new byte[16 * 1024];
                int read;
                while ((read = await stream.ReadAsync(buffer, cancellationToken).ConfigureAwait(false)) > 0)
                {
                    if (kept.Length + read > MaxResponseBytes)
                    {
                        response.Dispose();
                        throw new AssistantException(AssistantFailure.TooLarge);
                    }
                    kept.Write(buffer, 0, read);
                }
            }
            var content = new ByteArrayContent(kept.ToArray());
            foreach (var header in original.Headers.Where(h => !h.Key.Equals("Content-Length", StringComparison.OrdinalIgnoreCase)))
                content.Headers.TryAddWithoutValidation(header.Key, header.Value);
            response.Content = content;
            original.Dispose();
            return response;
        }
    }
}
