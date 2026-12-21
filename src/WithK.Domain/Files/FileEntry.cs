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

    /// <summary>
    /// Atividade mais recente entre criação e modificação: um arquivo copiado ou extraído hoje mantém a data de
    /// modificação antiga. Data inválida vira <see cref="DateTimeOffset.MaxValue"/>, tratada como recente.
    /// O último acesso não entra porque o Windows pode não atualizá-lo.
    /// </summary>
    public DateTimeOffset ActivityUtc
    {
        get
        {
            var newest = CreatedUtc > LastWriteUtc ? CreatedUtc : LastWriteUtc;
            return newest.Year < 1980 ? DateTimeOffset.MaxValue : newest;
        }
    }

    public EntryTraits Traits => EntryTraitsMapper.FromAttributes(Attributes);

    public bool IsCloudPlaceholder => CloudPlaceholderPolicy.IsPlaceholder(Attributes);

    public bool IsReparsePoint => (Attributes & FileAttributes.ReparsePoint) != 0;
}
