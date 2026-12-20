namespace WithK.Domain.Files;

/// <summary>
/// Arquivo encontrado na varredura, com os metadados lidos da listagem do diretório (o arquivo em si não é aberto).
/// <see cref="Directory"/> é compartilhado entre os arquivos da mesma pasta para economizar memória.
/// </summary>
public readonly record struct FileEntry(
    string Directory,
    string Name,
    long Length,
    DateTimeOffset CreatedUtc,
    DateTimeOffset LastWriteUtc,
    DateTimeOffset LastAccessUtc,
    FileAttributes Attributes)
{
    public string FullPath => Path.Join(Directory, Name);

    public EntryTraits Traits => EntryTraitsMapper.FromAttributes(Attributes);

    public bool IsCloudPlaceholder => CloudPlaceholderPolicy.IsPlaceholder(Attributes);

    public bool IsReparsePoint => (Attributes & FileAttributes.ReparsePoint) != 0;
}
