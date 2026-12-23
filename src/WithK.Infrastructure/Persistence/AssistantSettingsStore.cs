using System.Text.Json;
using System.Text.Json.Serialization;
using WithK.Application.Abstractions;
using WithK.Application.Assistant;

namespace WithK.Infrastructure.Persistence;

/// <summary>Escolhas da IA opcional, sem a chave. Arquivo ausente ou inválido significa desligada.</summary>
public sealed class AssistantSettingsStore(IAppDataPaths paths) : IAssistantSettingsStore
{
    private const int Version = 1;

    private static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter(allowIntegerValues: false) },
        RespectRequiredConstructorParameters = true,
        RespectNullableAnnotations = true,
    };

    private string FilePath => Path.Combine(paths.Data, "assistant.json");

    public AssistantSettings Load()
    {
        try
        {
            using var stream = File.OpenRead(FilePath);
            return JsonSerializer.Deserialize<Document>(stream, Options) is { Version: Version } d
                ? new AssistantSettings(d.Enabled, d.Service, d.Model, d.Address)
                : AssistantSettings.Off;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or NotSupportedException)
        {
            return AssistantSettings.Off;
        }
    }

    public void Save(AssistantSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        Directory.CreateDirectory(paths.Data);
        var temporary = FilePath + ".tmp";
        File.WriteAllBytes(temporary, JsonSerializer.SerializeToUtf8Bytes(new Document(Version, settings.Enabled, settings.Service, settings.Model, settings.Address), Options));
        File.Move(temporary, FilePath, overwrite: true);
    }

    private sealed record Document(int Version, bool Enabled, AssistantService Service, string Model, string Address);
}
