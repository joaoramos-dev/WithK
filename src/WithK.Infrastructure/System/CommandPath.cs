using WithK.Domain.Files;

namespace WithK.Infrastructure.SystemContext;

/// <summary>
/// Extrai o caminho do arquivo de valores do registro (UninstallString, DisplayIcon, ImagePath), que misturam aspas,
/// argumentos, índice de ícone, variáveis e prefixos do kernel. Devolve null para o que não for um caminho absoluto válido.
/// </summary>
internal static class CommandPath
{
    private static readonly string[] Extensions = [".exe", ".sys", ".dll", ".ico", ".com"];

    internal static string? File(string? raw, string? windowsDirectory)
    {
        if (string.IsNullOrWhiteSpace(raw))
            return null;
        var text = Environment.ExpandEnvironmentVariables(raw.Trim());
        if (text.StartsWith('"'))
        {
            var end = text.IndexOf('"', 1);
            text = end > 0 ? text[1..end] : text[1..];
        }
        else
        {
            text = CutAfterExtension(text);
        }

        if (text.StartsWith(@"\??\", StringComparison.Ordinal))
            text = text[4..];
        if (windowsDirectory is not null)
        {
            if (text.StartsWith(@"\SystemRoot\", StringComparison.OrdinalIgnoreCase))
                text = Path.Join(windowsDirectory, text[12..]);
            else if (text.StartsWith(@"system32\", StringComparison.OrdinalIgnoreCase))
                text = Path.Join(windowsDirectory, text);
        }
        return Normalize(text);
    }

    /// <summary>Pasta declarada no registro (InstallLocation), normalizada, ou null se não for utilizável.</summary>
    internal static string? Directory(string? raw) =>
        string.IsNullOrWhiteSpace(raw) ? null : Normalize(Environment.ExpandEnvironmentVariables(raw).Trim().Trim('"'));

    private static string? Normalize(string text)
    {
        text = text.Trim().Replace('/', '\\');
        if (text.Length == 0 || text.Contains('%', StringComparison.Ordinal) || PathSafety.Problem(text) is not null)
            return null;
        return Path.TrimEndingDirectorySeparator(Path.GetFullPath(text));
    }

    /// <summary>Sem aspas, o caminho pode conter espaços: corta logo após a primeira extensão seguida de fim, espaço ou vírgula.</summary>
    private static string CutAfterExtension(string text)
    {
        var best = -1;
        foreach (var ext in Extensions)
        {
            var from = 0;
            int i;
            while ((i = text.IndexOf(ext, from, StringComparison.OrdinalIgnoreCase)) >= 0)
            {
                var end = i + ext.Length;
                if (end == text.Length || text[end] is ' ' or ',' or '"')
                {
                    best = best < 0 ? end : Math.Min(best, end);
                    break;
                }
                from = end;
            }
        }
        return best < 0 ? text : text[..best];
    }
}
