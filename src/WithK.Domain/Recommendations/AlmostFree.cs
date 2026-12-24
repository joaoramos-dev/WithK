using WithK.Domain.Classification;
using WithK.Domain.Risk;

namespace WithK.Domain.Recommendations;

public enum HeldBy
{
    /// <summary>A aplicação dona está aberta.</summary>
    OpenApp,

    /// <summary>Perfil descartável parado há menos de <see cref="ClassificationThresholds.RecentThrowaway"/>.</summary>
    RecentProfile,

    /// <summary>Outro temporário parado há menos de <see cref="ClassificationThresholds.RecentTemporary"/>.</summary>
    RecentTemporary,
}

/// <param name="App">Aplicação a fechar. Null nos outros motivos.</param>
public sealed record AlmostFreeGroup(HeldBy Reason, string? App, IReadOnlyList<ClassifiedItem> Items)
{
    public long Bytes => Items.Sum(i => i.RecoverableBytes);
}

/// <summary>
/// O que seria recomendado se um único impedimento passageiro acabasse. A resposta vem da própria classificação,
/// refeita sem ele: qualquer outro impedimento continua valendo. Só informa: os itens seguem com a recomendação que têm.
/// </summary>
public static class AlmostFree
{
    public static IReadOnlyList<AlmostFreeGroup> Of(IEnumerable<ClassifiedItem> items, DateTimeOffset now, ClassificationThresholds? thresholds = null)
    {
        ArgumentNullException.ThrowIfNull(items);
        var limits = thresholds ?? ClassificationThresholds.Default;
        return
        [
            .. items
                .Where(i => i is { Confidence: Confidence.Low, IsSelectable: true, RecoverableBytes: > 0, DuplicateGroup: null } && i.Facts.IsFromCatalog)
                .Select(i => (Item: i, Held: Reason(i.Facts, limits, now)))
                .Where(x => x.Held is not null)
                .GroupBy(x => x.Held!.Value, x => x.Item)
                .Select(g => new AlmostFreeGroup(g.Key.Reason, g.Key.App, [.. g.OrderByDescending(i => i.RecoverableBytes)]))
                .OrderByDescending(g => g.Bytes),
        ];
    }

    private static (HeldBy Reason, string? App)? Reason(ItemFacts facts, ClassificationThresholds limits, DateTimeOffset now)
    {
        if (facts.IsTemporaryArea)
        {
            // Aberto agora: não é a espera que o libera.
            if (facts.OwnerRunning)
                return null;
            var (reason, wait) = facts.IsThrowawayProfile
                ? (HeldBy.RecentProfile, limits.RecentThrowaway)
                : (HeldBy.RecentTemporary, limits.RecentTemporary);
            return IsRecommended(facts, now + wait) ? (reason, null) : null;
        }
        return facts is { OwnerRunning: true, Verdict.OwnerApp: { Length: > 0 } app }
            && IsRecommended(facts with { OwnerRunning = false, FolderInUse = false }, now) ? (HeldBy.OpenApp, app) : null;

        bool IsRecommended(ItemFacts without, DateTimeOffset when) =>
            ClassifiedItem.Create(without, limits, when).Confidence is Confidence.Moderate or Confidence.High;
    }
}
