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
        var open = items.Where(i => i.Confidence is not null).ToList();
        long Bytes(IEnumerable<ClassifiedItem> source, Confidence c) => source.Where(i => i.Confidence == c).Sum(i => i.RecoverableBytes);
        return new AnalysisSummary(
            completedUtc, elapsed, discovery.Roots, discovery.FileCount, discovery.TotalBytes,
            Bytes(open, Confidence.High), Bytes(open, Confidence.Moderate), Bytes(open, Confidence.Low),
            items.Count - open.Count,
            [.. open.GroupBy(i => i.Category)
                .Select(g => new CategorySummary(g.Key, g.Count(), Bytes(g, Confidence.High) + Bytes(g, Confidence.Moderate), Bytes(g, Confidence.Low)))
                .OrderByDescending(c => c.RecoverableBytes).ThenByDescending(c => c.ReviewBytes).ThenBy(c => c.Category)]);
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
public sealed record AnalysisReport(AnalysisSummary Summary, IReadOnlyList<ClassifiedItem> Items, AnalysisGaps Gaps);
