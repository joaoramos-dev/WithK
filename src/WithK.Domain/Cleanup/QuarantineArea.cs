namespace WithK.Domain.Cleanup;

/// <summary>
/// Reconhece a pasta de quarentena pelo caminho, em qualquer unidade. O que está lá já saiu: a análise não entra nela,
/// nada dela pode ser marcado e uma cópia de lá nunca conta como a que fica.
/// </summary>
public static class QuarantineArea
{
    public const string TopFolder = ".withk";
    public const string Folder = "quarantine";
    private const string Marker = $@"\{TopFolder}\{Folder}\";

    public static bool Contains(string path)
    {
        ArgumentNullException.ThrowIfNull(path);
        return (path + '\\').Contains(Marker, StringComparison.OrdinalIgnoreCase);
    }
}
