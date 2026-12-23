using WithK.Domain.Protection;

namespace WithK.Domain.Apps;

/// <summary>
/// Recusa regras perigosas antes de qualquer uso. Uma regra recusada não libera nada.
/// </summary>
public static class AppRuleValidator
{
    public static (AppRule? Rule, IReadOnlyList<string> Errors) Validate(AppRuleDefinition definition)
    {
        ArgumentNullException.ThrowIfNull(definition);
        var errors = new List<string>();
        if (string.IsNullOrWhiteSpace(definition.Id))
            errors.Add("Regra sem id.");
        if (string.IsNullOrWhiteSpace(definition.Name))
            errors.Add("Regra sem nome.");
        if (definition.Version < 1)
            errors.Add("Versão deve ser 1 ou maior.");
        if (definition.Match is null || definition.Match.IsEmpty)
            errors.Add("Sem critério de reconhecimento (installed, process, package).");
        else if (definition.Match.Installed.Concat(definition.Match.Processes).Concat(definition.Match.Packages).Any(string.IsNullOrWhiteSpace))
            errors.Add("Critério de reconhecimento em branco (casaria com qualquer aplicação).");
        else if (definition.Match.Scripts.Count > 0 && (definition.Match.Processes.Count == 0 || definition.Match.Scripts.Any(string.IsNullOrWhiteSpace)))
            errors.Add("\"script\" exige \"process\" e não aceita nome em branco.");
        if (definition.Caches is null || definition.Caches.Count == 0)
            errors.Add("Sem padrões de cache.");

        var caches = ParseAll(definition.Caches ?? [], "caches", errors);
        var neverTouch = ParseAll(definition.NeverTouch ?? [], "neverTouch", errors);

        foreach (var c in caches)
        {
            if (c.Root != PatternRoot.Temp)
            {
                // Pelo menos dois segmentos, o primeiro literal: impede cobrir AppData inteiro ou a pasta inteira de um app.
                if (c.Segments.Count < 2 || c.Segments[0] == "*")
                    errors.Add($"Padrão amplo demais (cobriria AppData ou a pasta inteira de uma aplicação): {c}.");
                if (c.Segments.Count > 0 && c.Segments[^1] == "*")
                    errors.Add($"Padrão não pode terminar em \"*\": {c}.");
            }
            else if (definition.Match is { Os: false })
            {
                errors.Add($"Padrão em %TEMP% só é aceito em regra do sistema (os: true): {c}.");
            }

            foreach (var s in c.Segments.Where(s => SensitiveNames.PersistentNames.Contains(s)))
                errors.Add($"Padrão de cache contém nome de dado persistente \"{s}\": {c}.");
            foreach (var n in neverTouch.Where(c.Overlaps))
                errors.Add($"Padrão de cache se sobrepõe a neverTouch {n}: {c}.");
        }

        if (definition.Match is { Os: true } && caches.Any(c => c.Root != PatternRoot.Temp))
            errors.Add("Regra do sistema (os: true) só pode ter caches em %TEMP%.");

        if (errors.Count > 0)
            return (null, errors);
        return (new AppRule(definition.Id, definition.Name, definition.Version, definition.Match!, caches, neverTouch) { Diagnostics = definition.Diagnostics, ReviewFirst = definition.ReviewFirst }, errors);
    }

    private static List<PathPattern> ParseAll(IEnumerable<string?> texts, string field, List<string> errors)
    {
        var list = new List<PathPattern>();
        foreach (var t in texts)
        {
            try
            {
                list.Add(PathPattern.Parse(t ?? ""));
            }
            catch (FormatException ex)
            {
                errors.Add($"{field}: {ex.Message}");
            }
        }
        return list;
    }
}
