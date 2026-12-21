using System.Text.Json;
using System.Text.Json.Serialization;
using WithK.Application.Abstractions;
using WithK.Domain.Apps;

namespace WithK.Infrastructure.Apps;

/// <summary>
/// Lê o catálogo de <c>rules/apps/*.json</c>, distribuído junto com o app. Campos desconhecidos são recusados,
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

    private readonly string _directory;

    public JsonAppRuleSource()
        : this(Path.Join(AppContext.BaseDirectory, "rules", "apps"))
    {
    }

    public JsonAppRuleSource(string directory)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(directory);
        _directory = directory;
    }

    public AppRuleCatalog Load()
    {
        var definitions = new List<AppRuleDefinition>();
        var unreadable = new List<RejectedAppRule>();
        string[] files;
        try
        {
            files = Directory.GetFiles(_directory, "*.json");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return new AppRuleCatalog([], [new RejectedAppRule("", _directory, [ex.Message])]);
        }

        foreach (var file in files.Order(StringComparer.OrdinalIgnoreCase))
        {
            var name = Path.GetFileName(file);
            try
            {
                var dto = JsonSerializer.Deserialize<RuleDto>(File.ReadAllText(file), Options)
                    ?? throw new JsonException("Arquivo vazio.");
                definitions.Add(dto.ToDefinition(name));
            }
            catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
            {
                unreadable.Add(new RejectedAppRule(Path.GetFileNameWithoutExtension(file), name, [ex.Message]));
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

        [JsonRequired]
        public string[]? NeverTouch { get; init; }

        public AppRuleDefinition ToDefinition(string source) => new(
            Id ?? "", Name ?? "", Version,
            new AppMatch
            {
                Installed = Match?.Installed ?? [],
                Processes = Match?.Process ?? [],
                Packages = Match?.Package ?? [],
                Os = Match?.Os ?? false,
            },
            Caches ?? [], NeverTouch ?? [], source);
    }

    private sealed record MatchDto
    {
        public string[]? Installed { get; init; }

        public string[]? Process { get; init; }

        public string[]? Package { get; init; }

        public bool Os { get; init; }
    }
}
