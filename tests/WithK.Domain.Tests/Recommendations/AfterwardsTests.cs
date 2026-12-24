using WithK.Domain.Classification;
using WithK.Domain.Protection;
using WithK.Domain.Recommendations;
using WithK.Domain.Risk;

namespace WithK.Domain.Tests.Recommendations;

/// <summary>O que se diz além da recomendação: se o espaço volta, o que está quase liberado e o ritmo dos perfis.</summary>
public class AfterwardsTests
{
    private static readonly DateTimeOffset Now = Items.Now;

    private static ItemFacts CacheFacts(string app = "App") => new()
    {
        Path = @"C:\u\" + app,
        Kind = ItemKind.CacheFolder,
        Verdict = ProtectionVerdict.Allow(ProtectionRules.VerifiedCache, "", app) with { CatalogRuleId = app },
        SizeBytes = 1000,
        ActivityUtc = Now.AddDays(-2),
        OwnerProcessesKnown = true,
    };

    private static ItemFacts ProfileFacts(double idleDays) => CacheFacts("Temporários") with
    {
        Kind = ItemKind.TemporaryFolder,
        IsTemporaryArea = true,
        IsThrowawayProfile = true,
        ActivityUtc = Now.AddDays(-idleDays),
        CreatedUtc = Now.AddDays(-idleDays),
    };

    private static ClassifiedItem Item(ItemFacts facts, long bytes = 1000) =>
        ClassifiedItem.Create(facts, ClassificationThresholds.Default, Now) with { OwnBytes = bytes, RecoverableBytes = bytes };

    [Fact]
    public void Open_apps_are_summed_by_app()
    {
        var open = CacheFacts("Jogo") with { OwnerRunning = true };
        var groups = AlmostFree.Of([Item(open, 300), Item(open with { Path = @"C:\u\b", FolderInUse = true }, 500), Item(CacheFacts("Outro") with { OwnerRunning = true }, 100), Item(CacheFacts())], Now);
        Assert.Equal([(HeldBy.OpenApp, "Jogo", 800L, 2), (HeldBy.OpenApp, "Outro", 100L, 1)], groups.Select(g => (g.Reason, g.App!, g.Bytes, g.Items.Count)));
    }

    [Fact]
    public void Recent_profiles_and_temporaries_are_separate()
    {
        var temporary = ProfileFacts(3) with { IsThrowawayProfile = false };
        Assert.Equal(Confidence.Low, Item(ProfileFacts(0.5)).Confidence);
        Assert.Equal(Confidence.Low, Item(temporary).Confidence);
        Assert.Equal([HeldBy.RecentTemporary, HeldBy.RecentProfile], AlmostFree.Of([Item(ProfileFacts(0.5)), Item(temporary, 2000)], Now).Select(g => g.Reason));
        Assert.Empty(AlmostFree.Of([Item(ProfileFacts(2))], Now)); // já é recomendado
    }

    [Fact]
    public void Another_obstacle_keeps_an_item_out()
    {
        var open = CacheFacts() with { OwnerRunning = true };
        var recent = ProfileFacts(0.5);
        ItemFacts[] refused =
        [
            open with { Verdict = ProtectionVerdict.Protect(ProtectionRules.SystemArea, "Área do Windows.") },
            open with { Verdict = open.Verdict with { IsUserData = true } },
            open with { Verdict = open.Verdict with { CatalogRuleId = null } },
            open with { Verdict = open.Verdict with { OwnerApp = null } },
            open with { Usage = FileUsage.InUse },
            recent with { OwnerRunning = true, FolderInUse = true },
            recent with { ActivityUtc = DateTimeOffset.MaxValue.AddDays(-10) }, // conteúdo que não pôde ser lido
            recent with { Verdict = recent.Verdict with { IsUserData = true } },
        ];
        Assert.All(refused, f => Assert.Empty(AlmostFree.Of([Item(f)], Now)));
        Assert.Empty(AlmostFree.Of([Item(open, 0), Item(open) with { DuplicateGroup = "g" }], Now));
    }

    [Fact]
    public void Says_if_the_space_comes_back()
    {
        Assert.Equal(Comeback.WithUse, Comebacks.Of(Items.Make(ItemCategory.Cache)));
        Assert.Equal(Comeback.WhileToolIsUsed, Comebacks.Of(Items.Make(ItemCategory.Orphan)));
        Assert.Equal(Comeback.WhileToolIsUsed, Comebacks.Of(Item(ProfileFacts(2))));
        Assert.All(new[] { ItemCategory.Temporary, ItemCategory.Residue, ItemCategory.Large }, c => Assert.Equal(Comeback.No, Comebacks.Of(Items.Make(c))));
        Assert.Equal(Comeback.No, Comebacks.Of(Items.Make(ItemCategory.Duplicate, group: "g")));
        Assert.Null(Comebacks.Of(Items.Make(ItemCategory.Cache, Confidence.Low)));
        Assert.Null(Comebacks.Of(Items.Make(ItemCategory.Cache, isProtected: true)));
        Assert.Null(Comebacks.Of(Items.Make(ItemCategory.Cache, bytes: 0)));
    }

    [Fact]
    public void Growth_counts_by_creation_and_lists_only_confirmed_openers()
    {
        var used = ProfileFacts(0.1) with { FolderInUse = true, OwnerRunning = true };
        var growth = ProfileGrowth.Of(
        [
            Item(used with { OpenedBy = "ferramenta" }), Item(used with { OpenedBy = "ferramenta" }), Item(used with { OpenedBy = "outra" }), Item(used),
            Item(ProfileFacts(3)), Item(ProfileFacts(30)), Item(ProfileFacts(0.1) with { CreatedUtc = null }), Item(CacheFacts()),
        ], Now);
        Assert.Equal((7, 7000L, 4, 5, 4, 1, 1000L), (growth.Total, growth.Bytes, growth.LastDay, growth.LastWeek, growth.Open, growth.Unidentified, growth.AverageBytes));
        Assert.Equal(["ferramenta", "outra"], growth.Openers);
        Assert.Equal(0, ProfileGrowth.Of([], Now).AverageBytes);
    }

    [Fact]
    public void Origin_and_creation_never_change_the_decision()
    {
        foreach (var facts in new[] { ProfileFacts(0.5), ProfileFacts(2), CacheFacts(), CacheFacts() with { OwnerRunning = true } })
        {
            var plain = Item(facts with { CreatedUtc = null, OpenedBy = null });
            var informed = Item(facts with { CreatedUtc = Now, OpenedBy = "ferramenta" });
            Assert.Equal((plain.Category, plain.Confidence), (informed.Category, informed.Confidence));
            Assert.Equal(plain.Risks, informed.Risks);
            Assert.Equal(RecommendationEngine.For(plain), RecommendationEngine.For(informed));
        }
    }

    [Theory]
    [InlineData("npm", "npx")]
    [InlineData("nuget", "internet")]
    [InlineData("app", "mais lentos")]
    public void Effect_of_a_cache_says_what_changes(string rule, string expected)
    {
        var facts = CacheFacts() with { Verdict = CacheFacts().Verdict with { CatalogRuleId = rule } };
        Assert.Contains(expected, RecommendationEngine.For(Item(facts)).Effect, StringComparison.Ordinal);
    }
}
