using WithK.Application.Pipeline.Discovery;
using WithK.Domain.Classification;
using WithK.Domain.Risk;

namespace WithK.Application.Pipeline.Classification;

public sealed record ClassificationOptions
{
    public ClassificationThresholds Thresholds { get; init; } = ClassificationThresholds.Default;

    /// <summary>
    /// Tempo máximo consultando se arquivos estão em uso (cerca de 0,1 s cada). O que não couber fica como
    /// "não verificado" e não passa de confiança moderada.
    /// </summary>
    public TimeSpan UsageBudget { get; init; } = TimeSpan.FromSeconds(30);
}

/// <summary>Consultas de uso já feitas, de quantas estão previstas.</summary>
public readonly record struct UsageProgress(int Done, int Total);

public readonly record struct ItemTotal(long Items, long Bytes);

/// <summary>
/// Itens classificados, do maior espaço estimado para o menor. Cada arquivo conta uma única vez nos totais;
/// itens bloqueados aparecem na lista, com o motivo, e somam zero.
/// </summary>
public sealed record ClassificationResult(
    IReadOnlyList<ClassifiedItem> Items,
    IReadOnlyDictionary<ItemCategory, ItemTotal> ByCategory,
    IReadOnlyDictionary<Confidence, ItemTotal> ByConfidence,
    IReadOnlyList<CandidateCut> Cuts,
    int UsageChecked,
    int UsageSkipped,
    TimeSpan Elapsed);
