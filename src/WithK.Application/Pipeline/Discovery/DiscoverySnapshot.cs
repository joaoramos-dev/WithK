using WithK.Domain.Files;

namespace WithK.Application.Pipeline.Discovery;

public enum DiscoveryStatus
{
    Completed,
    Cancelled,
}

public sealed record DiscoveryOptions
{
    /// <summary>Quantos dos maiores arquivos guardar.</summary>
    public int LargestFilesCount { get; init; } = 100;

    /// <summary>Arquivos menores que isto não entram nos grupos de mesmo tamanho (pouco espaço a recuperar).</summary>
    public long MinDuplicateCandidateBytes { get; init; } = 64 * 1024;

    /// <summary>Limite de problemas guardados com detalhe; acima dele, só a contagem.</summary>
    public int MaxRecordedIssues { get; init; } = 10_000;

    public TimeSpan ProgressInterval { get; init; } = TimeSpan.FromMilliseconds(100);
}

/// <summary>Totais recursivos de uma pasta (inclui subpastas). Placeholders de nuvem não somam bytes.</summary>
public readonly record struct DirectoryTotal(long Bytes, long Files, long Directories);

/// <summary>Arquivos com exatamente o mesmo tamanho: candidatos a duplicata para a Fase 04.</summary>
public sealed record SizeGroup(long Length, IReadOnlyList<FileEntry> Files)
{
    public long PotentialBytes => Length * (Files.Count - 1);
}

/// <summary>Resultado compacto da etapa Discovery. A memória é proporcional a pastas e candidatos, não a todos os arquivos.</summary>
public sealed record DiscoverySnapshot(
    IReadOnlyList<string> Roots,
    DiscoveryStatus Status,
    DateTimeOffset StartedUtc,
    TimeSpan Elapsed,
    long FileCount,
    long DirectoryCount,
    long TotalBytes,
    long CloudPlaceholderCount,
    long CloudPlaceholderBytes,
    long ReparsePointFileCount,
    long LinksNotFollowed,
    IReadOnlyDictionary<string, DirectoryTotal> Directories,
    IReadOnlyList<FileEntry> LargestFiles,
    IReadOnlyList<SizeGroup> SizeGroups,
    IReadOnlyList<ScanIssue> Issues,
    long IssueCount)
{
    /// <summary>Pastas de sincronização em nuvem que foram listadas (sem ler conteúdo). Tudo dentro delas é protegido.</summary>
    public IReadOnlyList<string> CloudDirectories { get; init; } = [];
}
