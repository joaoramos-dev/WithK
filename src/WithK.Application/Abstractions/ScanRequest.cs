using WithK.Domain.Cleanup;
using WithK.Domain.Files;

namespace WithK.Application.Abstractions;

/// <summary>Locais a varrer. Raízes contidas em outras raízes são descartadas para não contar arquivos duas vezes.</summary>
public sealed record ScanRequest
{
    public const int MaxParallelismLimit = 8;

    public ScanRequest(IReadOnlyList<string> roots, int? maxParallelism = null, IReadOnlyList<string>? exclusions = null)
    {
        ArgumentNullException.ThrowIfNull(roots);
        if (roots.Count == 0)
            throw new ArgumentException("Informe ao menos uma raiz.", nameof(roots));

        var normalized = roots.Select(Normalize).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        Roots = normalized
            .Where(r => !normalized.Any(other => !string.Equals(other, r, StringComparison.OrdinalIgnoreCase) && PathScope.IsSameOrUnder(r, other)))
            .ToArray();
        Exclusions = (exclusions ?? []).Select(Normalize).ToArray();
        MaxParallelism = maxParallelism is { } n ? Math.Clamp(n, 1, MaxParallelismLimit) : null;
    }

    public IReadOnlyList<string> Roots { get; }

    public IReadOnlyList<string> Exclusions { get; }

    /// <summary>Pastas lidas ao mesmo tempo. Null: o scanner escolhe conforme o tipo de disco.</summary>
    public int? MaxParallelism { get; }

    public bool IsExcluded(string directory) => QuarantineArea.Contains(directory) || Exclusions.Any(e => PathScope.IsSameOrUnder(directory, e));

    private static string Normalize(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        if (!Path.IsPathFullyQualified(path))
            throw new ArgumentException($"O caminho deve ser absoluto: {path}", nameof(path));
        return Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));
    }
}
