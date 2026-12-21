using WithK.Domain.Protection;

namespace WithK.Domain.Apps;

/// <summary>
/// Como reconhecer a aplicação no sistema. <see cref="Os"/> vale só para regras do próprio Windows (ex.: %TEMP%).
/// Nomes instalados casam pelo início do DisplayName; processos e pacotes, pelo nome exato.
/// </summary>
public sealed record AppMatch
{
    public IReadOnlyList<string> Installed { get; init; } = [];

    public IReadOnlyList<string> Processes { get; init; } = [];

    public IReadOnlyList<string> Packages { get; init; } = [];

    public bool Os { get; init; }

    public bool IsEmpty => !Os && Installed.Count == 0 && Processes.Count == 0 && Packages.Count == 0;
}

/// <summary>Regra como veio do arquivo JSON, antes da validação.</summary>
public sealed record AppRuleDefinition(
    string Id,
    string Name,
    int Version,
    AppMatch Match,
    IReadOnlyList<string> Caches,
    IReadOnlyList<string> NeverTouch,
    string Source);

/// <summary>Regra validada. Só libera caches se a aplicação for reconhecida no sistema.</summary>
public sealed record AppRule(
    string Id,
    string Name,
    int Version,
    AppMatch Match,
    IReadOnlyList<PathPattern> Caches,
    IReadOnlyList<PathPattern> NeverTouch)
{
    /// <summary>Algum processo da aplicação está em execução. Os nomes dos processos são sempre legíveis.</summary>
    public bool IsRunning(SystemSnapshot system)
    {
        ArgumentNullException.ThrowIfNull(system);
        return system.Processes.Any(p => Match.Processes.Any(n => string.Equals(p.Name, n, StringComparison.OrdinalIgnoreCase)));
    }

    public bool IsRecognized(SystemSnapshot system)
    {
        ArgumentNullException.ThrowIfNull(system);
        if (Match.Os)
            return true;
        return system.InstalledApps.Any(a => Match.Installed.Any(n => a.DisplayName.StartsWith(n, StringComparison.OrdinalIgnoreCase)))
            || system.Processes.Any(p => Match.Processes.Any(n => string.Equals(p.Name, n, StringComparison.OrdinalIgnoreCase)))
            || system.Packages.Any(p => Match.Packages.Any(n => string.Equals(p.FamilyName, n, StringComparison.OrdinalIgnoreCase)));
    }
}

public sealed record RejectedAppRule(string Id, string Source, IReadOnlyList<string> Errors);

/// <summary>Regras válidas e as recusadas (com os motivos). Regras recusadas ficam inertes: não liberam nada.</summary>
public sealed record AppRuleCatalog(IReadOnlyList<AppRule> Rules, IReadOnlyList<RejectedAppRule> Rejected)
{
    public static AppRuleCatalog Empty { get; } = new([], []);

    public static AppRuleCatalog FromDefinitions(IEnumerable<AppRuleDefinition> definitions)
    {
        ArgumentNullException.ThrowIfNull(definitions);
        var rules = new List<AppRule>();
        var rejected = new List<RejectedAppRule>();
        var ids = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var d in definitions)
        {
            var (rule, errors) = AppRuleValidator.Validate(d);
            if (rule is not null && !ids.Add(rule.Id))
            {
                rule = null;
                errors = [.. errors, $"Id repetido: {d.Id}."];
            }
            if (rule is null)
                rejected.Add(new RejectedAppRule(d.Id, d.Source, errors));
            else
                rules.Add(rule);
        }
        return new AppRuleCatalog(rules, rejected);
    }
}
