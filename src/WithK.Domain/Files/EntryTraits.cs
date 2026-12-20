namespace WithK.Domain.Files;

/// <summary>Características de um item derivadas dos atributos do sistema de arquivos.</summary>
[Flags]
public enum EntryTraits
{
    None = 0,
    ReadOnly = 1 << 0,
    Hidden = 1 << 1,
    System = 1 << 2,
    Temporary = 1 << 3,
    Sparse = 1 << 4,
    Compressed = 1 << 5,
    Encrypted = 1 << 6,
    ReparsePoint = 1 << 7,
    CloudPlaceholder = 1 << 8,
}

public static class EntryTraitsMapper
{
    public static EntryTraits FromAttributes(FileAttributes attributes)
    {
        var traits = EntryTraits.None;
        if ((attributes & FileAttributes.ReadOnly) != 0) traits |= EntryTraits.ReadOnly;
        if ((attributes & FileAttributes.Hidden) != 0) traits |= EntryTraits.Hidden;
        if ((attributes & FileAttributes.System) != 0) traits |= EntryTraits.System;
        if ((attributes & FileAttributes.Temporary) != 0) traits |= EntryTraits.Temporary;
        if ((attributes & FileAttributes.SparseFile) != 0) traits |= EntryTraits.Sparse;
        if ((attributes & FileAttributes.Compressed) != 0) traits |= EntryTraits.Compressed;
        if ((attributes & FileAttributes.Encrypted) != 0) traits |= EntryTraits.Encrypted;
        if ((attributes & FileAttributes.ReparsePoint) != 0) traits |= EntryTraits.ReparsePoint;
        if (CloudPlaceholderPolicy.IsPlaceholder(attributes)) traits |= EntryTraits.CloudPlaceholder;
        return traits;
    }
}
