using System.Text.Json;
using System.Text.Json.Serialization;
using WithK.Application.Abstractions;
using WithK.Domain.Apps;

namespace WithK.Infrastructure.Apps;

/// <summary>
/// Lê o catálogo de <c>rules/apps/*.json</c>, que fica dentro do próprio programa. Campos desconhecidos são recusados,
/// para um erro de digitação (ex.: "neverTuch") não virar uma regra sem proteção.
/// </summary>
public sealed class JsonAppRuleSource : IAppRuleSource
{
    private static readonly JsonSerializerOptions Options = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        AllowDuplicateProperties = false,
    };

    private const string Prefix = "rules/apps/";

    /// <summary>Null para o catálogo embutido.</summary>
    private readonly string? _directory;

    public JsonAppRuleSource()
    {
    }

    /// <summary>Lê de uma pasta. Só os testes usam.</summary>
    internal JsonAppRuleSource(string directory)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(directory);
        _directory = directory;
    }

    public AppRuleCatalog Load()
    {
        var definitions = new List<AppRuleDefinition>();
        var unreadable = new List<RejectedAppRule>();
        List<(string Name, Func<Stream> Open)> files;
        try
        {
            files = _directory is null
                ? [.. typeof(JsonAppRuleSource).Assembly.GetManifestResourceNames().Where(n => n.StartsWith(Prefix, StringComparison.Ordinal))
                    .Select(n => (n[Prefix.Length..], (Func<Stream>)(() => typeof(JsonAppRuleSource).Assembly.GetManifestResourceStream(n)!)))]
                : [.. Directory.GetFiles(_directory, "*.json").Select(f => (Path.GetFileName(f), (Func<Stream>)(() => File.OpenRead(f))))];
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return new AppRuleCatalog([], [new RejectedAppRule("", _directory ?? "", [ex.Message])]);
        }

        foreach (var (name, open) in files.OrderBy(f => f.Name, StringComparer.OrdinalIgnoreCase))
        {
            try
            {
                using var stream = open();
                var dto = JsonSerializer.Deserialize<RuleDto>(stream, Options)
                    ?? throw new JsonException("Arquivo vazio.");
                definitions.Add(dto.ToDefinition(name));
            }
            catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
            {
                unreadable.Add(new RejectedAppRule(Path.GetFileNameWithoutExtension(name), name, [ex.Message]));
            }
        }

        var catalog = AppRuleCatalog.FromDefinitions(definitions);
        return catalog with { Rejected = [.. unreadable, .. catalog.Rejected] };
    }

    private sealed record RuleDto
    {
        public string? Id { get; init; }

        public string? Name { get; init; }

        public int Version { get; init; }

        public MatchDto? Match { get; init; }

        public string[]? Caches { get; init; }

        public bool Diagnostics { get; init; }

        public bool ReviewFirst { get; init; }

        [JsonRequired]
        public string[]? NeverTouch { get; init; }

        public AppRuleDefinition ToDefinition(string source) => new(
            Id ?? "", Name ?? "", Version,
            new AppMatch
            {
                Installed = Match?.Installed ?? [],
                Processes = Match?.Process ?? [],
                Scripts = Match?.Script ?? [],
                Packages = Match?.Package ?? [],
                Os = Match?.Os ?? false,
            },
            Caches ?? [], NeverTouch ?? [], source) { Diagnostics = Diagnostics, ReviewFirst = ReviewFirst };
    }

    private sealed record MatchDto
    {
        public string[]? Installed { get; init; }

        public string[]? Process { get; init; }

        public string[]? Script { get; init; }

        public string[]? Package { get; init; }

        public bool Os { get; init; }
    }
}
