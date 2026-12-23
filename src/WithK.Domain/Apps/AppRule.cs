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

    /// <summary>
    /// Scripts que identificam a aplicação quando o processo é um interpretador comum (ex.: <c>npm-cli.js</c> em node).
    /// Vazio: basta o nome do processo. Usado só para saber se ela está em execução, e não para reconhecê-la.
    /// </summary>
    public IReadOnlyList<string> Scripts { get; init; } = [];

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
    string Source)
{
    /// <summary>As pastas guardam despejos de falhas, e não conteúdo que a aplicação recria.</summary>
    public bool Diagnostics { get; init; }

    /// <summary>Regra ainda pouco usada: os caches dela nunca passam de confiança moderada.</summary>
    public bool ReviewFirst { get; init; }
}

/// <summary>Regra validada. Só libera caches se a aplicação for reconhecida no sistema.</summary>
public sealed record AppRule(
    string Id,
    string Name,
    int Version,
    AppMatch Match,
    IReadOnlyList<PathPattern> Caches,
    IReadOnlyList<PathPattern> NeverTouch)
{
    /// <summary>As pastas guardam despejos de falhas, e não conteúdo que a aplicação recria.</summary>
    public bool Diagnostics { get; init; }

    /// <summary>Regra ainda pouco usada: os caches dela nunca passam de confiança moderada.</summary>
    public bool ReviewFirst { get; init; }

    /// <summary>
    /// Algum processo da aplicação está em execução. Os nomes dos processos são sempre legíveis; se a regra depende
    /// dos argumentos e eles não puderam ser lidos, o processo conta como sendo da aplicação.
    /// </summary>
    public bool IsRunning(SystemSnapshot system)
    {
        ArgumentNullException.ThrowIfNull(system);
        return system.Processes.Any(p => Match.Processes.Any(n => string.Equals(p.Name, n, StringComparison.OrdinalIgnoreCase))
            && (Match.Scripts.Count == 0 || !p.ArgumentsRead || p.Scripts.Any(s => Match.Scripts.Contains(s, StringComparer.OrdinalIgnoreCase))));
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
