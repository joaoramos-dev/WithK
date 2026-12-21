using WithK.Domain.Files;
using WithK.Domain.Protection;

namespace WithK.Domain.Apps;

/// <summary>Pasta-base de um padrão do catálogo. Só AppData e TEMP do usuário são aceitos.</summary>
public enum PatternRoot
{
    LocalAppData,
    RoamingAppData,
    LocalLow,
    Temp,
}

/// <summary>
/// Padrão de pasta do catálogo, como <c>%LOCALAPPDATA%\Google\Chrome\User Data\*\Cache</c>.
/// <c>*</c> vale exatamente um segmento; não há <c>**</c>. Um caminho casa só se estiver <b>dentro</b> da pasta
/// (nunca a própria pasta), e a comparação é feita sobre o caminho real enumerado, sem resolver links.
/// </summary>
public sealed record PathPattern
{
    private static readonly Dictionary<string, PatternRoot> Tokens = new(StringComparer.OrdinalIgnoreCase)
    {
        ["%LOCALAPPDATA%"] = PatternRoot.LocalAppData,
        ["%APPDATA%"] = PatternRoot.RoamingAppData,
        ["%LOCALLOW%"] = PatternRoot.LocalLow,
        ["%TEMP%"] = PatternRoot.Temp,
    };

    private PathPattern(string text, PatternRoot root, IReadOnlyList<string> segments)
    {
        Text = text;
        Root = root;
        Segments = segments;
    }

    public string Text { get; }

    public PatternRoot Root { get; }

    /// <summary>Segmentos depois da pasta-base; <c>*</c> casa qualquer nome de um segmento.</summary>
    public IReadOnlyList<string> Segments { get; }

    public static PathPattern Parse(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        var parts = text.Split('\\', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length == 0 || !Tokens.TryGetValue(parts[0], out var root))
            throw new FormatException($"O padrão deve começar com {string.Join(", ", Tokens.Keys)}: \"{text}\".");
        var segments = parts[1..];
        foreach (var s in segments)
        {
            if (s == "**" || (s.Contains('*', StringComparison.Ordinal) && s != "*"))
                throw new FormatException($"Só \"*\" como segmento inteiro é aceito: \"{text}\".");
            if (s is "." or ".." || s.Contains('%', StringComparison.Ordinal) || (s != "*" && PathSafety.Problem(@"C:\" + s) is not null))
                throw new FormatException($"Segmento inválido \"{s}\" em \"{text}\".");
        }
        return new PathPattern(text, root, segments);
    }

    public string? BaseFolder(KnownFolders folders)
    {
        ArgumentNullException.ThrowIfNull(folders);
        return Root switch
        {
            PatternRoot.LocalAppData => folders.LocalAppData,
            PatternRoot.RoamingAppData => folders.RoamingAppData,
            PatternRoot.LocalLow => folders.LocalLow,
            PatternRoot.Temp => folders.Temp,
            _ => null,
        };
    }

    /// <summary>Verdadeiro se <paramref name="path"/> está dentro (estritamente) de uma pasta que casa com o padrão.</summary>
    public bool Contains(string path, KnownFolders folders) => Relative(path, folders) is { } rel && rel.Length > Segments.Count && Prefix(rel);

    /// <summary>Verdadeiro se <paramref name="directory"/> é exatamente uma pasta que casa com o padrão.</summary>
    public bool IsMatchingDirectory(string directory, KnownFolders folders) => Relative(directory, folders) is { } rel && rel.Length == Segments.Count && Prefix(rel);

    /// <summary>Verdadeiro se existe algum caminho casado pelos dois padrões (um dentro do outro).</summary>
    public bool Overlaps(PathPattern other)
    {
        ArgumentNullException.ThrowIfNull(other);
        if (Root != other.Root)
            return false;
        var n = Math.Min(Segments.Count, other.Segments.Count);
        for (var i = 0; i < n; i++)
        {
            if (Segments[i] != "*" && other.Segments[i] != "*" && !string.Equals(Segments[i], other.Segments[i], StringComparison.OrdinalIgnoreCase))
                return false;
        }
        return true;
    }

    public override string ToString() => Text;

    private string[]? Relative(string path, KnownFolders folders)
    {
        ArgumentNullException.ThrowIfNull(path);
        var root = BaseFolder(folders);
        if (root is null || !PathScope.IsSameOrUnder(path, root))
            return null;
        return path[Path.TrimEndingDirectorySeparator(root).Length..].Split('\\', StringSplitOptions.RemoveEmptyEntries);
    }

    private bool Prefix(string[] rel)
    {
        for (var i = 0; i < Segments.Count; i++)
        {
            if (Segments[i] != "*" && !string.Equals(Segments[i], rel[i], StringComparison.OrdinalIgnoreCase))
                return false;
        }
        return true;
    }
}
