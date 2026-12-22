using WithK.Domain.Classification;
using WithK.Domain.Risk;

namespace WithK.Domain.Recommendations;

public enum SafeGroupKind
{
    HighConfidence,

    /// <summary>Caches verificados de aplicações reconhecidas e fechadas no momento da análise.</summary>
    ClosedAppCaches,
}

public sealed record SafeGroup(SafeGroupKind Kind, IReadOnlyList<ClassifiedItem> Items)
{
    public long Bytes => Items.Sum(i => i.OwnBytes);
}

/// <summary>
/// Itens que podem ser marcados em conjunto. Só temporários e caches cobertos por uma regra do catálogo: órfãos,
/// duplicados, resíduos, dados pessoais e confiança baixa são sempre marcados um a um.
/// </summary>
public static class SafeGroups
{
    public static IReadOnlyList<SafeGroup> Of(IEnumerable<ClassifiedItem> items)
    {
        ArgumentNullException.ThrowIfNull(items);
        var candidates = items.Where(IsCandidate).OrderByDescending(i => i.OwnBytes).ToList();
        return
        [
            new(SafeGroupKind.HighConfidence, [.. candidates.Where(i => i.Confidence == Confidence.High)]),
            new(SafeGroupKind.ClosedAppCaches, [.. candidates.Where(IsClosedAppCache)]),
        ];
    }

    private static bool IsCandidate(ClassifiedItem i) =>
        i.Category is ItemCategory.Temporary or ItemCategory.Cache
        && i.Facts is { IsFromCatalog: true, IsOrphanCache: false, Verdict.IsUserData: false }
        && i.DuplicateGroup is null
        && i is { IsSelectable: true, RecoverableBytes: > 0 };

    private static bool IsClosedAppCache(ClassifiedItem i) =>
        i.Category == ItemCategory.Cache
        && i.Confidence == Confidence.Moderate
        && i.Facts is { OwnerProcessesKnown: true, OwnerRunning: false }
        && i.Risks.All(r => r.Code is RiskCodes.RecentActivity or RiskCodes.RecentAccess);
}
