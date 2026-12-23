using WithK.Application.Pipeline.Discovery;
using WithK.Domain.Files;
using WithK.Domain.Fingerprinting;

namespace WithK.Application.Pipeline.Fingerprinting;

public enum FingerprintStatus
{
    Completed,
    Cancelled,
}

public sealed record FingerprintOptions
{
    public const int MaxConcurrencyLimit = 8;

    /// <summary>Leituras simultâneas de conteúdo. Pouco paralelismo evita disputa de disco e de antivírus.</summary>
    public int MaxConcurrency { get; init; } = 2;

    /// <summary>
    /// Grupos comparados ao mesmo tempo se todas as raízes estão em SSD. Em outros discos é um por vez, porque leituras
    /// simultâneas disputariam a cabeça de leitura.
    /// </summary>
    public int SolidStateGroups { get; init; } = 4;

    /// <summary>
    /// Arquivos que podem sumir a qualquer momento, como os de cache. A identidade é lida, para reconhecer hardlinks, mas
    /// uma cópia com um caminho assim não garante o conteúdo das outras e não é comparada.
    /// </summary>
    public Func<FileEntry, bool>? IsDisposable { get; init; }

    /// <summary>Se falso (padrão), grupos em unidades de rede ou removíveis ficam como "não verificados".</summary>
    public bool HashRemovableAndNetwork { get; init; }

    public TimeSpan ProgressInterval { get; init; } = TimeSpan.FromMilliseconds(100);
}

/// <summary>
/// Progresso real. <see cref="CandidateBytes"/> é o máximo que poderia ser lido (todos os candidatos por inteiro);
/// o hash parcial costuma eliminar a maior parte.
/// </summary>
public readonly record struct FingerprintProgress(
    int GroupsDone,
    int GroupsTotal,
    long FilesRead,
    long BytesRead,
    long CandidateBytes,
    string Step,
    TimeSpan Elapsed);

public sealed record FingerprintResult(
    FingerprintStatus Status,
    TimeSpan Elapsed,
    IReadOnlyList<DuplicateGroup> Duplicates,
    IReadOnlyList<HardlinkSet> Hardlinks,
    IReadOnlyList<SizeGroup> Unverified,
    IReadOnlyList<FingerprintSkip> Skips,
    long BytesRead,
    long PartialHashes,
    long FullHashes,
    long LastAccessNotPreserved)
{
    public long RecoverableBytes => Duplicates.Sum(d => d.RecoverableBytes);
}
