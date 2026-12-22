using WithK.Domain.Classification;
using WithK.Domain.Recommendations;
using WithK.Domain.Risk;

namespace WithK.Domain.Tests.Recommendations;

public class SafeGroupsTests
{
    private static readonly RiskFactor Recent = Items.Risk(RiskCodes.RecentActivity, RiskLevel.Medium);

    private static ClassifiedItem Cache(params RiskFactor[] risks) => Items.Make(ItemCategory.Cache, kind: ItemKind.CacheFolder, catalog: true, risks: risks);

    private static IReadOnlyList<ClassifiedItem> Group(SafeGroupKind kind, params ClassifiedItem[] items) =>
        SafeGroups.Of(items).Single(g => g.Kind == kind).Items;

    [Fact]
    public void Recent_cache_of_a_closed_app_is_in_its_own_group()
    {
        var recent = Cache(Recent);
        var idle = Cache();
        Assert.Equal([recent], Group(SafeGroupKind.ClosedAppCaches, recent, idle));
        Assert.Equal([idle], Group(SafeGroupKind.HighConfidence, recent, idle));
        Assert.Equal(1000, SafeGroups.Of([recent])[1].Bytes);
    }

    [Fact]
    public void Any_other_doubt_keeps_a_cache_out()
    {
        Assert.Empty(Group(SafeGroupKind.ClosedAppCaches,
            Cache(Recent, Items.Risk(RiskCodes.AppRunning, RiskLevel.High)),
            Cache(Recent, Items.Risk(RiskCodes.UsageUnverified, RiskLevel.Medium)),
            Items.Make(ItemCategory.Cache, kind: ItemKind.CacheFolder, catalog: true, processesKnown: false, risks: [Recent]),
            Items.Make(ItemCategory.Cache, kind: ItemKind.CacheFolder, risks: [Recent])));
    }

    [Fact]
    public void Other_categories_low_confidence_and_blocked_items_are_never_grouped()
    {
        var others = Enum.GetValues<ItemCategory>()
            .Where(c => c is not (ItemCategory.Temporary or ItemCategory.Cache))
            .SelectMany(c => new[] { Items.Make(c, catalog: true), Items.Make(c, catalog: true, risks: [Recent]) });
        ClassifiedItem[] refused =
        [
            .. others,
            Items.Make(ItemCategory.Temporary, Confidence.Low, catalog: true),
            Items.Make(ItemCategory.Temporary, catalog: true, isProtected: true),
            Items.Make(ItemCategory.Temporary, catalog: true, bytes: 0),
            Items.Make(ItemCategory.Temporary, catalog: true, group: "g"),
        ];
        Assert.All(SafeGroups.Of(refused), g => Assert.Empty(g.Items));
    }
}
