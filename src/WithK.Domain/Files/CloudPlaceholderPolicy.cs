namespace WithK.Domain.Files;

/// <summary>
/// Identifica arquivos de sincronização em nuvem (OneDrive e similares) cujo conteúdo pode não estar no disco.
/// Ler ou abrir um placeholder dispara o download, então eles nunca são lidos nem hasheados.
/// </summary>
public static class CloudPlaceholderPolicy
{
    /// <summary>FILE_ATTRIBUTE_RECALL_ON_OPEN: abrir o item busca o conteúdo remoto.</summary>
    public const FileAttributes RecallOnOpen = (FileAttributes)0x0004_0000;

    /// <summary>FILE_ATTRIBUTE_RECALL_ON_DATA_ACCESS: ler o conteúdo busca os dados remotos.</summary>
    public const FileAttributes RecallOnDataAccess = (FileAttributes)0x0040_0000;

    /// <summary>FILE_ATTRIBUTE_PINNED: o usuário pediu para manter sempre no dispositivo.</summary>
    public const FileAttributes Pinned = (FileAttributes)0x0008_0000;

    /// <summary>FILE_ATTRIBUTE_UNPINNED: o usuário pediu para liberar espaço.</summary>
    public const FileAttributes Unpinned = (FileAttributes)0x0010_0000;

    private const FileAttributes Markers = RecallOnOpen | RecallOnDataAccess | FileAttributes.Offline;

    public static bool IsPlaceholder(FileAttributes attributes) => (attributes & Markers) != 0;
}
