namespace WithK.Application.Abstractions;

/// <summary>Comparação de caminhos do Windows (sem diferenciar maiúsculas), respeitando fronteiras de pasta.</summary>
public static class PathScope
{
    /// <summary>Verdadeiro se <paramref name="path"/> é <paramref name="parent"/> ou está dentro dele.</summary>
    public static bool IsSameOrUnder(string path, string parent)
    {
        ArgumentNullException.ThrowIfNull(path);
        ArgumentNullException.ThrowIfNull(parent);
        var p = Path.TrimEndingDirectorySeparator(path);
        var root = Path.TrimEndingDirectorySeparator(parent);
        if (!p.StartsWith(root, StringComparison.OrdinalIgnoreCase))
            return false;
        if (p.Length == root.Length)
            return true;
        // "C:\" já termina em separador; nos demais casos o próximo caractere precisa ser um.
        return root.EndsWith(Path.DirectorySeparatorChar) || p[root.Length] == Path.DirectorySeparatorChar;
    }
}
