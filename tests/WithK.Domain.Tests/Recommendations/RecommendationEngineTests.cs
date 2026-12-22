using WithK.Domain.Classification;
using WithK.Domain.Files;
using WithK.Domain.Recommendations;
using WithK.Domain.Risk;

namespace WithK.Domain.Tests.Recommendations;

public class RecommendationEngineTests
{
    private static readonly bool[] Flags = [false, true];
    private static readonly long[] Sizes = [0, 1000];

    private static readonly RiskFactor[] AllRisks =
    [
        Items.Risk(RiskCodes.AppRunning, RiskLevel.High),
        Items.Risk(RiskCodes.InProject, RiskLevel.High),
        Items.Risk(RiskCodes.UserData, RiskLevel.High),
        Items.Risk(RiskCodes.UserData, RiskLevel.Medium),
        Items.Risk(RiskCodes.RecentActivity, RiskLevel.High),
        Items.Risk(RiskCodes.RecentActivity, RiskLevel.Medium),
        Items.Risk(RiskCodes.RecentAccess, RiskLevel.Medium),
        Items.Risk(RiskCodes.UsageUnverified, RiskLevel.Medium),
        Items.Risk(RiskCodes.InUse, RiskLevel.Blocked),
    ];

    private static IEnumerable<ClassifiedItem> EveryCombination() =>
        from category in Enum.GetValues<ItemCategory>()
        from maximum in Enum.GetValues<Confidence>()
        from kind in Enum.GetValues<ItemKind>()
        from fileKind in Enum.GetValues<FileKind>()
        from isProtected in Flags
        from bytes in Sizes
        from risk in AllRisks.Select(r => new[] { r }).Append([])
        select Items.Make(category, maximum, kind, bytes: bytes, isProtected: isProtected, fileKind: fileKind, risks: risk);

    [Fact]
    public void Every_recommendation_is_explained_and_never_stronger_than_the_confidence()
    {
        var count = 0;
        foreach (var item in EveryCombination())
        {
            count++;
            var r = RecommendationEngine.For(item);
            if (string.IsNullOrWhiteSpace(r.Why) || string.IsNullOrWhiteSpace(r.Effect) || string.IsNullOrWhiteSpace(r.Check))
                Assert.Fail($"Sem texto: {item}");
            var strongest = item.Confidence switch
            {
                null => RecommendedAction.DoNotTouch,
                Confidence.Low => RecommendedAction.Keep,
                Confidence.Moderate => RecommendedAction.Review,
                _ => RecommendedAction.CanGo,
            };
            Assert.True(r.Action <= strongest, $"{r.Action} com {item.Confidence}");
            Assert.Equal(item.Confidence is null, r.Action == RecommendedAction.DoNotTouch);
        }
        Assert.True(count > 5000);
    }

    [Fact]
    public void Adding_a_risk_never_improves_the_recommendation()
    {
        foreach (var maximum in Enum.GetValues<Confidence>())
            foreach (var first in AllRisks)
            {
                var one = RecommendationEngine.ActionFor(Items.Make(ItemCategory.Cache, maximum, risks: [first]));
                Assert.All(AllRisks, second =>
                    Assert.True(RecommendationEngine.ActionFor(Items.Make(ItemCategory.Cache, maximum, risks: [first, second])) <= one));
            }
    }

    [Fact]
    public void Item_that_frees_nothing_is_kept_and_says_why()
    {
        var item = Items.Make(ItemCategory.Residue, Confidence.Moderate);
        Assert.Equal(RecommendedAction.Review, RecommendationEngine.ActionFor(item));

        var linked = RecommendationEngine.For(item with { RecoverableBytes = 0, OwnBytes = 0 });
        Assert.Equal(RecommendedAction.Keep, linked.Action);
        Assert.Contains("outros caminhos", linked.Why, StringComparison.Ordinal);

        var reference = RecommendationEngine.For(item with { RecoverableBytes = 0, Facts = item.Facts with { IsReferenceCopy = true } });
        Assert.Contains("sugerida para ficar", reference.Why, StringComparison.Ordinal);
    }

    [Fact]
    public void Running_app_must_be_closed_first()
    {
        var r = RecommendationEngine.For(Items.Make(ItemCategory.Cache, catalog: true, risks: [Items.Risk(RiskCodes.AppRunning, RiskLevel.High)]));
        Assert.Equal(RecommendedAction.Keep, r.Action);
        Assert.StartsWith("Há um risco alto.", r.Why, StringComparison.Ordinal);
        Assert.Contains("Feche App", r.Check, StringComparison.Ordinal);
    }
}
