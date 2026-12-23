using WithK.Application.Pipeline.Classification;
using WithK.Application.Pipeline.Discovery;
using WithK.Domain.Classification;
using WithK.Domain.Files;
using WithK.Domain.Risk;

namespace WithK.Application.Analysis;

/// <summary>
/// Espaço de uma categoria. <see cref="RecoverableBytes"/> soma só confiança Alta e Moderada;
/// <see cref="ReviewBytes"/> é o de confiança Baixa, que nunca entra no total recuperável.
/// </summary>
public sealed record CategorySummary(ItemCategory Category, int Items, long RecoverableBytes, long ReviewBytes);

/// <summary>Números de uma análise concluída. É só isto que fica gravado: nenhum caminho de arquivo encontrado.</summary>
public sealed record AnalysisSummary(
    DateTimeOffset CompletedUtc,
    TimeSpan Elapsed,
    IReadOnlyList<string> Roots,
    long FileCount,
    long TotalBytes,
    long HighBytes,
    long ModerateBytes,
    long LowBytes,
    int ProtectedItems,
    IReadOnlyList<CategorySummary> Categories)
{
    /// <summary>Alta e Moderada. O espaço em Baixa exige revisão e é mostrado à parte.</summary>
    public long RecoverableBytes => HighBytes + ModerateBytes;

    public static AnalysisSummary Create(DiscoverySnapshot discovery, IReadOnlyList<ClassifiedItem> items, DateTimeOffset completedUtc, TimeSpan elapsed)
    {
        ArgumentNullException.ThrowIfNull(discovery);
        ArgumentNullException.ThrowIfNull(items);
        return new AnalysisSummary(completedUtc, elapsed, discovery.Roots, discovery.FileCount, discovery.TotalBytes, 0, 0, 0, 0, []).For(items);
    }

    /// <summary>Mesma análise, com os totais refeitos para estes itens.</summary>
    public AnalysisSummary For(IReadOnlyList<ClassifiedItem> items)
    {
        ArgumentNullException.ThrowIfNull(items);
        var open = items.Where(i => i.Confidence is not null).ToList();
        long Bytes(IEnumerable<ClassifiedItem> source, Confidence c) => source.Where(i => i.Confidence == c).Sum(i => i.RecoverableBytes);
        return this with
        {
            HighBytes = Bytes(open, Confidence.High),
            ModerateBytes = Bytes(open, Confidence.Moderate),
            LowBytes = Bytes(open, Confidence.Low),
            ProtectedItems = items.Count - open.Count,
            Categories = [.. open.GroupBy(i => i.Category)
                .Select(g => new CategorySummary(g.Key, g.Count(), Bytes(g, Confidence.High) + Bytes(g, Confidence.Moderate), Bytes(g, Confidence.Low)))
                .OrderByDescending(c => c.RecoverableBytes).ThenByDescending(c => c.ReviewBytes).ThenBy(c => c.Category)],
        };
    }
}

/// <summary>O que a análise não conseguiu, ou preferiu não, examinar. Sempre mostrado ao usuário.</summary>
/// <param name="Unread">Pastas ou arquivos sem permissão, ou com erro de leitura.</param>
/// <param name="LinksNotFollowed">Junctions, links e pastas de nuvem não abertas.</param>
/// <param name="CloudFiles">Arquivos que só existem na nuvem.</param>
/// <param name="UnverifiedGroups">Grupos de mesmo tamanho em rede ou unidade removível, sem comparação de conteúdo.</param>
/// <param name="UnreadableFiles">Arquivos que não puderam ser comparados (em uso, alterados ou sem permissão).</param>
/// <param name="UsageUnverified">Arquivos cujo uso não foi consultado por falta de tempo.</param>
/// <param name="Samples">Alguns dos locais não lidos.</param>
public sealed record AnalysisGaps(
    long Unread,
    long LinksNotFollowed,
    long CloudFiles,
    int UnverifiedGroups,
    int UnreadableFiles,
    int UsageUnverified,
    IReadOnlyList<CandidateCut> Cuts,
    IReadOnlyList<ScanIssue> Samples);

/// <summary>Resultado completo, mantido só em memória. Os itens vão do maior espaço estimado para o menor.</summary>
public sealed record AnalysisReport(AnalysisSummary Summary, IReadOnlyList<ClassifiedItem> Items, AnalysisGaps Gaps)
{
    public AnalysisScope Scope { get; init; } = AnalysisScope.None;

    /// <summary>Os maiores locais protegidos, do maior para o menor. Só informativo.</summary>
    public IReadOnlyList<HeldSpace> Held { get; init; } = [];

    /// <summary>
    /// Relatório sem os itens que saíram, inteiros ou em parte: os números deles já não valem. Um duplicado que ficou
    /// sem par também sai, porque deixou de ser duplicado.
    /// </summary>
    public AnalysisReport Without(IReadOnlySet<string> paths)
    {
        ArgumentNullException.ThrowIfNull(paths);
        var left = Items.Where(i => !paths.Contains(i.Path)).ToList();
        var alone = left.Where(i => i.DuplicateGroup is not null).GroupBy(i => i.DuplicateGroup!).Where(g => g.Count() == 1).Select(g => g.Key).ToHashSet();
        left.RemoveAll(i => i.DuplicateGroup is { } group && alone.Contains(group));
        // Se a cópia sugerida para ficar foi uma das que saíram, outra passa a ser: o total nunca conta todas.
        foreach (var group in left.Where(i => i.DuplicateGroup is not null).GroupBy(i => i.DuplicateGroup!).Where(g => !g.Any(i => i.Facts.IsReferenceCopy)).ToList())
        {
            var oldest = group.MinBy(i => i.Facts.ActivityUtc)!;
            left[left.IndexOf(oldest)] = oldest with { Facts = oldest.Facts with { IsReferenceCopy = true }, RecoverableBytes = 0 };
        }
        return this with { Items = left, Summary = Summary.For(left) };
    }
}
