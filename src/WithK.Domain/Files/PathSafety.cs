namespace WithK.Domain.Files;

/// <summary>
/// Rejeita caminhos que o Windows poderia interpretar de outra forma: traversal, fluxos alternativos,
/// nomes de dispositivo, prefixos de namespace e nomes terminados em ponto ou espaço (que o Win32 remove).
/// Um caminho rejeitado nunca é avaliado como elegível.
/// </summary>
public static class PathSafety
{
    private static readonly HashSet<string> DeviceNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "CON", "PRN", "AUX", "NUL", "CONIN$", "CONOUT$",
        "COM0", "COM1", "COM2", "COM3", "COM4", "COM5", "COM6", "COM7", "COM8", "COM9", "COM¹", "COM²", "COM³",
        "LPT0", "LPT1", "LPT2", "LPT3", "LPT4", "LPT5", "LPT6", "LPT7", "LPT8", "LPT9", "LPT¹", "LPT²", "LPT³",
    };

    /// <summary>Null se o caminho é seguro; senão, o motivo da rejeição.</summary>
    public static string? Problem(string path)
    {
        if (string.IsNullOrWhiteSpace(path))
            return "Caminho vazio.";
        if (path.StartsWith(@"\\.\", StringComparison.Ordinal) || path.StartsWith(@"\\?\", StringComparison.Ordinal) || path.StartsWith(@"\??\", StringComparison.Ordinal))
            return "Prefixo de dispositivo ou namespace do Windows.";
        if (path.Contains('/', StringComparison.Ordinal))
            return "Separador fora do padrão do Windows.";
        if (!Path.IsPathFullyQualified(path))
            return "Caminho não absoluto.";
        if (path.IndexOf(':', 2) >= 0)
            return "Fluxo de dados alternativo (\":\") no caminho.";
        if (path.AsSpan().IndexOfAny(Path.GetInvalidPathChars()) >= 0 || path.Contains('*', StringComparison.Ordinal) || path.Contains('?', StringComparison.Ordinal))
            return "Caractere inválido no caminho.";

        var start = path.StartsWith(@"\\", StringComparison.Ordinal) ? 2 : 3; // UNC ou "C:\"
        foreach (var segment in path[start..].Split('\\'))
        {
            if (segment.Length == 0)
                continue;
            if (segment is "." or "..")
                return "Segmento \".\" ou \"..\" no caminho.";
            if (segment.EndsWith('.') || segment.EndsWith(' '))
                return "Nome terminado em ponto ou espaço.";
            var stem = segment.Split('.')[0].TrimEnd();
            if (DeviceNames.Contains(stem))
                return $"Nome de dispositivo do Windows: {segment}.";
        }
        return null;
    }
}
