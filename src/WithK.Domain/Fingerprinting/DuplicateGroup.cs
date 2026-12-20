using WithK.Domain.Files;

namespace WithK.Domain.Fingerprinting;

/// <summary>Uma cópia física: um conjunto de dados no disco, alcançável por um ou mais caminhos (hardlinks).</summary>
public sealed record PhysicalCopy(FileIdentity Identity, IReadOnlyList<FileEntry> Paths);

/// <summary>Arquivos com conteúdo idêntico, confirmado por SHA-256. O espaço recuperável conta cópias físicas, não caminhos.</summary>
public sealed record DuplicateGroup(long Length, ContentHash Hash, IReadOnlyList<PhysicalCopy> Copies)
{
    public long RecoverableBytes => Length * Math.Max(0, Copies.Count - 1);
}

/// <summary>Caminhos encontrados na varredura que apontam para os mesmos dados. Nunca somam espaço recuperável.</summary>
public sealed record HardlinkSet(FileIdentity Identity, IReadOnlyList<FileEntry> Paths);
