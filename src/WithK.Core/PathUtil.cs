namespace WithK.Core;

public static class PathUtil
{
    /// <summary>Normalização textual: caminho completo, sem prefixo \\?\, sem barra final.</summary>
    public static string Normalize(string path)
    {
        var p = Native.StripDevicePrefix(path.Trim().Trim('"'));
        p = p.Replace('/', '\\');
        try { p = Path.GetFullPath(p); } catch { /* mantém o texto original */ }
        if (p.Length > 3)
            p = p.TrimEnd('\\');
        return p;
    }

    /// <summary>
    /// Canonicaliza um caminho real: resolve symlinks, junctions, nomes 8.3 e SUBST
    /// via GetFinalPathNameByHandle. Se o item não existir, resolve o ancestral existente
    /// mais próximo e reanexa o restante. Spec §4.1: não confiar só em comparação textual.
    /// </summary>
    public static string Canonicalize(string path)
    {
        var normalized = Normalize(path);
        var current = normalized;
        var tail = new Stack<string>();
        while (!string.IsNullOrEmpty(current))
        {
            var final = Native.GetFinalPath(current);
            if (final != null)
            {
                var result = Normalize(final);
                while (tail.Count > 0)
                    result = Path.Combine(result, tail.Pop());
                return result;
            }
            var name = Path.GetFileName(current);
            var parent = Path.GetDirectoryName(current);
            if (parent is null || string.IsNullOrEmpty(name))
                break;
            tail.Push(name);
            current = parent;
        }
        return normalized;
    }

    /// <summary>True se <paramref name="path"/> é igual a <paramref name="root"/> ou está dentro dele (limite de diretório).</summary>
    public static bool IsUnder(string path, string root)
    {
        if (path.Length < root.Length)
            return false;
        if (!path.StartsWith(root, StringComparison.OrdinalIgnoreCase))
            return false;
        if (path.Length == root.Length)
            return true;
        return root.EndsWith('\\') || path[root.Length] == '\\';
    }

    /// <summary>Segmentos do caminho (sem a raiz da unidade).</summary>
    public static string[] Segments(string path)
    {
        var root = Path.GetPathRoot(path) ?? string.Empty;
        return path[root.Length..].Split('\\', StringSplitOptions.RemoveEmptyEntries);
    }

    public static string FormatSize(long bytes)
    {
        string[] units = { "B", "KB", "MB", "GB", "TB" };
        double v = bytes;
        int u = 0;
        while (v >= 1024 && u < units.Length - 1)
        {
            v /= 1024;
            u++;
        }
        return u == 0 ? $"{bytes} B" : $"{v:0.##} {units[u]}";
    }
}
