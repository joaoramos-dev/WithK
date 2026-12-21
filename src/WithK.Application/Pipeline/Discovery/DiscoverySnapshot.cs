using WithK.Domain.Classification;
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

    /// <summary>Quantos dos maiores arquivos guardar de cada tipo de candidato (instalador, log, despejo, parcial, antigo).</summary>
    public int CandidatesPerKind { get; init; } = 1000;

    /// <summary>
    /// Descarta candidatos por tipo antes de ocuparem o limite. Sem isto, os muitos arquivos protegidos de AppData
    /// expulsariam os elegíveis. É consultado só para arquivos grandes o bastante para entrar, e não substitui a
    /// avaliação feita depois pela etapa de contexto. Use <c>PreparedContext.IsCandidate</c>.
    /// </summary>
    public Func<FileEntry, bool>? CandidateFilter { get; init; }

    /// <summary>Sem atividade há mais que isto, o arquivo entra nos candidatos antigos.</summary>
    public TimeSpan OldAfter { get; init; } = ClassificationThresholds.Default.Old;
}

/// <summary>Totais recursivos de uma pasta (inclui subpastas). Placeholders de nuvem não somam bytes.</summary>
public readonly record struct DirectoryTotal(long Bytes, long Files, long Directories)
{
    /// <summary>
    /// Atividade mais recente entre os arquivos da pasta e das subpastas. Null se não há arquivos;
    /// <see cref="DateTimeOffset.MaxValue"/> se alguma parte não pôde ser lida (nunca é tratada como parada).
    /// </summary>
    public DateTimeOffset? NewestActivityUtc { get; init; }
}

public enum CandidateKind
{
    Installer,
    Log,
    Dump,
    Partial,
    Old,
}

/// <summary>Limite atingido na coleta: só os <see cref="Kept"/> maiores foram guardados, de até <see cref="Found"/> encontrados.</summary>
public sealed record CandidateCut(CandidateKind Kind, int Kept, long Found);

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

    /// <summary>Pastas que o usuário excluiu da análise. Nenhuma etapa posterior pode lê-las.</summary>
    public IReadOnlyList<string> Exclusions { get; init; } = [];

    /// <summary>Candidatos por tipo e por idade, sem repetição, para a classificação.</summary>
    public IReadOnlyList<FileEntry> Notable { get; init; } = [];

    /// <summary>Tipos em que havia mais candidatos do que o limite guardado.</summary>
    public IReadOnlyList<CandidateCut> Cuts { get; init; } = [];

    /// <summary>Pastas com marcador de projeto (.git, package.json, *.sln…), fora de node_modules.</summary>
    public IReadOnlyList<string> ProjectDirectories { get; init; } = [];
}
