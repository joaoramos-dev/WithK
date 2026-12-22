namespace WithK.Domain.Files;

/// <summary>Tamanho e datas de um arquivo. Se algum difere do que a análise viu, o arquivo mudou.</summary>
public readonly record struct FileStamp(long Length, DateTimeOffset CreatedUtc, DateTimeOffset LastWriteUtc)
{
    public static FileStamp Of(FileEntry entry) => new(entry.Length, entry.CreatedUtc, entry.LastWriteUtc);
}
