using System.Net.Http;
using System.Text.Json;
using WithK.Application.Assistant;

namespace WithK.Assistant;

/// <summary>Ollama, LM Studio e outros serviços que aceitam o formato de conversa da OpenAI.</summary>
internal static class ChatService
{
    private const int MaxTokens = 4096;

    /// <summary>O manifesto de um modelo da nuvem tem menos de 1 KB. Um modelo que roda aqui tem os pesos em disco.</summary>
    private const long SmallestLocalModel = 10 * 1024 * 1024;

    public static async Task<IReadOnlyList<string>> ModelsAsync(HttpClient client, AssistantSettings settings, Uri root, string? key, CancellationToken cancellationToken)
    {
        using var json = await Transport.SendAsync(client, HttpMethod.Get, Api(settings, root, "models"), key, null, cancellationToken).ConfigureAwait(false);
        return [.. Read(() => json.RootElement.GetProperty("data").EnumerateArray().Select(m => m.GetProperty("id").GetString() ?? "").Where(m => m.Length > 0).Order(StringComparer.OrdinalIgnoreCase).ToList())];
    }

    /// <summary>
    /// O Ollama também oferece modelos que rodam na nuvem, no mesmo endereço local. Só é confirmado como local o que
    /// está na lista dele, sem servidor remoto e com os pesos em disco. O LM Studio não informa isso.
    /// </summary>
    public static async Task<ModelLocation> LocateAsync(HttpClient client, AssistantSettings settings, Uri root, CancellationToken cancellationToken)
    {
        if (settings.Service != AssistantService.Ollama)
            return ModelLocation.Unconfirmed;
        using var json = await Transport.SendAsync(client, HttpMethod.Get, new Uri(root, "/api/tags"), null, null, cancellationToken).ConfigureAwait(false);
        return Read(() =>
        {
            foreach (var model in json.RootElement.GetProperty("models").EnumerateArray())
            {
                var name = Text(model, "name");
                if (!name.Equals(settings.Model, StringComparison.OrdinalIgnoreCase) && !name.Equals(settings.Model + ":latest", StringComparison.OrdinalIgnoreCase))
                    continue;
                if (Text(model, "remote_host").Length > 0 || Text(model, "remote_model").Length > 0 || name.EndsWith("cloud", StringComparison.OrdinalIgnoreCase))
                    return ModelLocation.Cloud;
                return model.TryGetProperty("size", out var size) && size.TryGetInt64(out var bytes) && bytes >= SmallestLocalModel ? ModelLocation.ThisMachine : ModelLocation.Unconfirmed;
            }
            return settings.Model.EndsWith("cloud", StringComparison.OrdinalIgnoreCase) ? ModelLocation.Cloud : throw new AssistantException(AssistantFailure.ModelNotFound);
        });
    }

    public static async Task<string> AskAsync(HttpClient client, AssistantSettings settings, Uri root, string? key, AssistantQuestion question, CancellationToken cancellationToken)
    {
        var address = Api(settings, root, "chat/completions");
        JsonDocument json;
        try
        {
            json = await Transport.SendAsync(client, HttpMethod.Post, address, key, Body(settings, question, withSchema: true), cancellationToken).ConfigureAwait(false);
        }
        catch (AssistantException ex) when (ex.Failure == AssistantFailure.Rejected && settings.Service == AssistantService.Compatible)
        {
            // Nem todo serviço aceita impor o formato. O mesmo texto vai ao mesmo endereço, e a resposta é conferida igual.
            json = await Transport.SendAsync(client, HttpMethod.Post, address, key, Body(settings, question, withSchema: false), cancellationToken).ConfigureAwait(false);
        }
        using (json)
        {
            return Read(() =>
            {
                var choice = json.RootElement.GetProperty("choices")[0];
                var message = choice.GetProperty("message");
                var finish = Text(choice, "finish_reason");
                if (finish == "content_filter" || Text(message, "refusal").Length > 0)
                    throw new AssistantException(AssistantFailure.Refused);
                if (finish == "length")
                    throw new AssistantException(AssistantFailure.CutOff);
                return Text(message, "content");
            });
        }
    }

    private static byte[] Body(AssistantSettings settings, AssistantQuestion question, bool withSchema)
    {
        using var stream = new MemoryStream();
        using (var json = new Utf8JsonWriter(stream))
        {
            json.WriteStartObject();
            json.WriteString("model", settings.Model);
            json.WriteStartArray("messages");
            Message("system", AssistantQuestion.Instructions);
            Message("user", question.Data);
            json.WriteEndArray();
            json.WriteBoolean("stream", false);
            // A OpenAI trocou o nome do limite, e os modelos novos dela recusam o antigo.
            json.WriteNumber(settings.IsLocalService ? "max_tokens" : "max_completion_tokens", MaxTokens);
            if (withSchema)
            {
                json.WriteStartObject("response_format");
                json.WriteString("type", "json_schema");
                json.WriteStartObject("json_schema");
                json.WriteString("name", "opiniao");
                json.WriteBoolean("strict", true);
                json.WritePropertyName("schema");
                json.WriteRawValue(AssistantQuestion.Schema);
                json.WriteEndObject();
                json.WriteEndObject();
            }
            json.WriteEndObject();

            void Message(string role, string content)
            {
                json.WriteStartObject();
                json.WriteString("role", role);
                json.WriteString("content", content);
                json.WriteEndObject();
            }
        }
        return stream.ToArray();
    }

    /// <summary>Nos serviços locais a versão é fixa. Nos outros, ela faz parte do endereço informado.</summary>
    private static Uri Api(AssistantSettings settings, Uri root, string path) =>
        settings.IsLocalService ? new Uri(root, "/v1/" + path) : new Uri(root.GetLeftPart(UriPartial.Path).TrimEnd('/') + "/" + path);

    private static string Text(JsonElement element, string name) =>
        element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() ?? "" : "";

    /// <summary>Resposta válida como JSON, mas de outro formato: não é o serviço esperado.</summary>
    private static T Read<T>(Func<T> read)
    {
        try
        {
            return read();
        }
        catch (Exception ex) when (ex is KeyNotFoundException or InvalidOperationException or IndexOutOfRangeException)
        {
            throw new AssistantException(AssistantFailure.ServiceError);
        }
    }
}
