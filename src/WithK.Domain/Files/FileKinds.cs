namespace WithK.Domain.Files;

/// <summary>Tipos de resíduo reconhecidos pela extensão. A extensão é só uma evidência; nunca decide sozinha.</summary>
public enum FileKind
{
    Other,
    Installer,
    Log,
    Dump,
    Partial,
}

public static class FileKinds
{
    private static readonly Dictionary<string, FileKind> ByExtension = new(StringComparer.OrdinalIgnoreCase)
    {
        [".msi"] = FileKind.Installer,
        [".msix"] = FileKind.Installer,
        [".iso"] = FileKind.Installer,
        [".log"] = FileKind.Log,
        [".etl"] = FileKind.Log,
        [".dmp"] = FileKind.Dump,
        [".mdmp"] = FileKind.Dump,
        [".tmp"] = FileKind.Partial,
        [".crdownload"] = FileKind.Partial,
        [".part"] = FileKind.Partial,
        [".partial"] = FileKind.Partial,
    };

    private static readonly Dictionary<string, FileKind>.AlternateLookup<ReadOnlySpan<char>> Lookup =
        ByExtension.GetAlternateLookup<ReadOnlySpan<char>>();

    /// <summary>Chamado uma vez por arquivo da varredura: não aloca.</summary>
    public static FileKind Of(ReadOnlySpan<char> fileName) =>
        Lookup.TryGetValue(Path.GetExtension(fileName), out var kind) ? kind : FileKind.Other;
}
