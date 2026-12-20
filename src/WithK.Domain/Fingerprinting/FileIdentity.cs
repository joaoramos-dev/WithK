namespace WithK.Domain.Fingerprinting;

/// <summary>
/// Identidade física de um arquivo, lida pelo handle. Dois caminhos com o mesmo <see cref="PhysicalKey"/>
/// são hardlinks: apontam para os mesmos dados e excluir um deles não libera espaço.
/// </summary>
public readonly record struct FileIdentity(
    ulong VolumeSerial,
    UInt128 FileId,
    uint LinkCount,
    long Length,
    DateTimeOffset LastWriteUtc)
{
    public (ulong Volume, UInt128 FileId) PhysicalKey => (VolumeSerial, FileId);

    /// <summary>Verdadeiro se tamanho e data de escrita continuam iguais (o conteúdo não mudou de forma detectável).</summary>
    public bool SameContentStamp(FileIdentity other) =>
        PhysicalKey == other.PhysicalKey && Length == other.Length && LastWriteUtc == other.LastWriteUtc;
}
