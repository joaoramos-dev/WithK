using System.Text.Json;
using System.Text.Json.Serialization;
using WithK.Application.Abstractions;
using WithK.Application.Analysis;

namespace WithK.Infrastructure.Persistence;

/// <summary>Resumo da última análise em JSON. A troca do arquivo é atômica: uma queda no meio preserva o anterior.</summary>
public sealed class LastAnalysisStore(IAppDataPaths paths) : ILastAnalysisStore
{
    private const int Version = 1;

    private static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter(allowIntegerValues: false) },
        // Campo ausente é arquivo inválido, e não um zero mostrado como se fosse medido.
        RespectRequiredConstructorParameters = true,
        RespectNullableAnnotations = true,
    };

    private string FilePath => Path.Combine(paths.Data, "last-analysis.json");

    public AnalysisSummary? Load()
    {
        try
        {
            using var stream = File.OpenRead(FilePath);
            return JsonSerializer.Deserialize<Document>(stream, Options) is { Version: Version } document ? document.Summary : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or NotSupportedException)
        {
            return null;
        }
    }

    public void Save(AnalysisSummary summary)
    {
        ArgumentNullException.ThrowIfNull(summary);
        Directory.CreateDirectory(paths.Data);
        var temporary = FilePath + ".tmp";
        File.WriteAllBytes(temporary, JsonSerializer.SerializeToUtf8Bytes(new Document(Version, summary), Options));
        File.Move(temporary, FilePath, overwrite: true);
    }

    private sealed record Document(int Version, AnalysisSummary Summary);
}
