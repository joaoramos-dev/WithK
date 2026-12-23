using WithK.Domain.Classification;
using WithK.Domain.Files;
using WithK.Domain.Protection;
using WithK.Domain.Risk;

namespace WithK.Domain.Tests.Classification;

public class ClassificationEngineTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 21, 0, 0, 0, TimeSpan.Zero);
    private static readonly ClassificationThresholds Limits = ClassificationThresholds.Default;
    private static readonly ProtectionVerdict Plain = ProtectionVerdict.Allow(ProtectionRules.Default, "Fora de áreas protegidas.");
    private static readonly ProtectionVerdict Personal = ProtectionVerdict.Allow(ProtectionRules.UserDocuments, "Dado pessoal.") with { IsUserData = true };
    private static readonly ProtectionVerdict Cache = ProtectionVerdict.Allow(ProtectionRules.VerifiedCache, "Cache.", "App") with { CatalogRuleId = "app" };
    private static readonly ProtectionVerdict Orphan = ProtectionVerdict.Allow(ProtectionRules.OrphanCache, "Cache.", "App") with { CatalogRuleId = "app" };
    private static readonly ProtectionVerdict Protected = ProtectionVerdict.Protect(ProtectionRules.InstalledApp, "Pasta de instalação de App.", "App");

    private static ItemFacts Facts(int ageDays, ProtectionVerdict? verdict = null, string path = @"D:\x\a.bin") => new()
    {
        Path = path,
        Kind = ItemKind.File,
        Verdict = verdict ?? Plain,
        SizeBytes = 1000,
        ActivityUtc = Now.AddDays(-ageDays),
        Usage = FileUsage.Free,
        FileKind = FileKinds.Of(Path.GetFileName(path)),
    };

    private static ClassifiedItem Classify(ItemFacts f) => ClassifiedItem.Create(f, Limits, Now);

    private static void AssertResult(ItemFacts facts, ItemCategory category, Confidence? confidence)
    {
        var item = Classify(facts);
        Assert.Equal((category, confidence), (item.Category, item.Confidence));
    }

    // Exemplos da especificação (§3.3).

    [Fact]
    public void Idle_temporary_file_without_process_is_high() =>
        AssertResult(Facts(10, Cache) with { IsTemporaryArea = true }, ItemCategory.Temporary, Confidence.High);

    [Theory]
    [InlineData(0, false, ItemCategory.Other, Confidence.Low)]
    [InlineData(1, false, ItemCategory.Temporary, Confidence.Moderate)]
    [InlineData(6, false, ItemCategory.Temporary, Confidence.Moderate)]
    [InlineData(1, true, ItemCategory.Temporary, Confidence.Low)]
    [InlineData(90, true, ItemCategory.Temporary, Confidence.Low)]
    public void Throwaway_profile_is_moderate_only_when_idle_and_unused(int age, bool inUse, ItemCategory category, Confidence confidence) =>
        AssertResult(Facts(age, Cache) with { IsTemporaryArea = true, IsThrowawayProfile = true, FolderInUse = inUse, OwnerRunning = inUse }, category, confidence);

    [Fact]
    public void Cache_of_a_new_rule_never_reaches_high()
    {
        var folder = Facts(90, Cache) with { Kind = ItemKind.CacheFolder };
        AssertResult(folder, ItemCategory.Cache, Confidence.High);
        AssertResult(folder with { IsReviewFirst = true }, ItemCategory.Cache, Confidence.Moderate);
    }

    [Fact]
    public void Other_temporary_folders_still_wait_a_week() =>
        AssertResult(Facts(6, Cache) with { IsTemporaryArea = true }, ItemCategory.Other, Confidence.Low);

    [Fact]
    public void Crash_reports_are_residue_and_never_presented_as_a_cache()
    {
        foreach (var verdict in new[] { Cache, Orphan })
        {
            var item = Classify(Facts(90, verdict) with { IsDiagnostics = true, FileKind = FileKind.Dump });
            Assert.Equal((ItemCategory.Residue, Confidence.Moderate), (item.Category, item.Confidence));
            Assert.DoesNotContain(item.Classification.Evidence, e => e.Text.Contains("recria", StringComparison.Ordinal));
        }
    }

    [Theory]
    [InlineData("puppeteer_dev_chrome_profile-0PicF7", true)]
    [InlineData("playwright_chromiumdev_profile-aB3dE9", true)]
    [InlineData("puppeteer_dev_chrome_profile-", false)]
    [InlineData("puppeteer_dev_chrome_profile-0PicF7-copia", false)]
    [InlineData("meu puppeteer_dev_chrome_profile-0PicF7", false)]
    [InlineData("chrome_profile-0PicF7", false)]
    public void Only_exact_tool_names_are_throwaway_profiles(string name, bool expected) =>
        Assert.Equal(expected, ThrowawayProfiles.IsMatch(name));

    [Fact]
    public void Old_installer_is_moderate()
    {
        AssertResult(Facts(400, path: @"D:\x\setup.msi"), ItemCategory.Residue, Confidence.Moderate);
        AssertResult(Facts(400, Personal, @"C:\Users\u\Downloads\setup.msi") with { InDownloads = true }, ItemCategory.Residue, Confidence.Moderate);
    }

    [Fact]
    public void Application_library_is_blocked()
    {
        var item = Classify(Facts(900, Protected, @"D:\App\a.dll"));
        Assert.Null(item.Confidence);
        Assert.Equal(RiskLevel.Blocked, item.Risk);
        Assert.False(item.IsSelectable);
        Assert.Contains(item.Risks, r => r.Text == Protected.Reason);
    }

    [Fact]
    public void Large_file_of_an_old_project_is_low() =>
        AssertResult(Facts(900) with { SizeBytes = 2_000_000_000, InProject = true }, ItemCategory.Large, Confidence.Low);

    [Fact]
    public void Cache_of_an_uninstalled_app_is_at_most_moderate() =>
        AssertResult(Facts(900, Orphan) with { Kind = ItemKind.CacheFolder }, ItemCategory.Orphan, Confidence.Moderate);

    // Um indicador só nunca classifica.

    [Theory]
    [InlineData(5000, 10, "a.bin")] // idade
    [InlineData(5, 5_000_000_000, "a.bin")] // tamanho
    [InlineData(5, 10, "a.log")] // extensão
    [InlineData(5, 10, "a (1).bin")] // nome
    public void A_single_indicator_is_always_other(int age, long size, string name) =>
        AssertResult(Facts(age, path: @"D:\x\" + name) with { SizeBytes = size }, ItemCategory.Other, Confidence.Low);

    [Fact]
    public void Old_needs_the_rest_of_the_folder_to_be_idle_too()
    {
        AssertResult(Facts(900) with { FolderActivityUtc = Now.AddDays(-800) }, ItemCategory.Old, Confidence.Low);
        AssertResult(Facts(900) with { FolderActivityUtc = Now.AddDays(-2) }, ItemCategory.Other, Confidence.Low);
    }

    [Fact]
    public void Cache_depends_on_the_app_and_on_recent_use()
    {
        var cache = Facts(100, Cache) with { Kind = ItemKind.CacheFolder, Usage = FileUsage.NotChecked };
        AssertResult(cache, ItemCategory.Cache, Confidence.High);
        AssertResult(cache with { ActivityUtc = Now }, ItemCategory.Cache, Confidence.Moderate);
        AssertResult(cache with { OwnerRunning = true }, ItemCategory.Cache, Confidence.Low);
        // Um projeto acima da pasta de cache não muda nada: o caminho da regra é exato.
        AssertResult(cache with { InProject = true }, ItemCategory.Cache, Confidence.High);
    }

    [Fact]
    public void Temporary_recent_or_unverified_is_never_high()
    {
        var temp = Facts(10, Cache) with { IsTemporaryArea = true };
        AssertResult(temp with { ActivityUtc = Now.AddDays(-6) }, ItemCategory.Other, Confidence.Low);
        AssertResult(temp with { Usage = FileUsage.NotChecked }, ItemCategory.Temporary, Confidence.Moderate);
        AssertResult(temp with { Usage = FileUsage.Unknown }, ItemCategory.Temporary, Confidence.Moderate);
        AssertResult(temp with { Usage = FileUsage.InUse }, ItemCategory.Temporary, null);
        AssertResult(temp with { Kind = ItemKind.TemporaryFolder, Usage = FileUsage.NotChecked }, ItemCategory.Temporary, Confidence.Moderate);
        AssertResult(temp with { LastAccessUtc = Now.AddDays(-1) }, ItemCategory.Temporary, Confidence.Moderate);
    }

    [Fact]
    public void Duplicate_is_moderate_only_with_a_copy_signal()
    {
        var plain = Facts(100) with { IsDuplicate = true };
        AssertResult(plain, ItemCategory.Duplicate, Confidence.Low);
        AssertResult(plain with { Path = @"D:\x\a - Cópia.bin" }, ItemCategory.Duplicate, Confidence.Moderate);
        AssertResult(plain with { Path = @"D:\x\a - Cópia.bin", IsReferenceCopy = true }, ItemCategory.Duplicate, Confidence.Low);
        AssertResult(plain with { Verdict = Personal, InDownloads = true }, ItemCategory.Duplicate, Confidence.Moderate);
        AssertResult(plain with { Path = @"C:\Users\u\Pictures\a (1).jpg", Verdict = Personal }, ItemCategory.Duplicate, Confidence.Low);
    }

    [Fact]
    public void Abandoned_folder_is_informative_even_when_huge()
    {
        var item = Classify(Facts(900) with { Kind = ItemKind.Folder, SizeBytes = 9_000_000_000 });
        Assert.Equal((ItemCategory.AbandonedFolder, Confidence.Low), (item.Category, item.Confidence));
        Assert.Contains(ItemCategory.Large, item.Classification.Secondary);
        Assert.False(item.IsSelectable);
    }

    [Fact]
    public void Future_or_invalid_dates_count_as_recent()
    {
        foreach (var date in new[] { Now.AddDays(30), DateTimeOffset.MaxValue })
            AssertResult(Facts(0, path: @"D:\x\a.log") with { ActivityUtc = date }, ItemCategory.Other, Confidence.Low);
    }

    [Theory]
    [InlineData("foto (1).jpg", true)]
    [InlineData("foto - Cópia.jpg", true)]
    [InlineData("foto - Copia (2).jpg", true)]
    [InlineData("foto - Copy.jpg", true)]
    [InlineData("Copy of foto.jpg", true)]
    [InlineData("Cópia de foto.jpg", true)]
    [InlineData("filme (1999).mkv", false)]
    [InlineData("foto(1).jpg", false)]
    [InlineData("copy.txt", false)]
    [InlineData("Copyright.txt", false)]
    public void Recognizes_copy_names(string name, bool expected) => Assert.Equal(expected, ClassificationEngine.HasCopyName(@"D:\" + name));

    /// <summary>Combina todos os sinais ao acaso e confere as regras que nunca podem falhar.</summary>
    [Fact]
    public void Invariants_hold_for_any_combination_of_signals()
    {
        var random = new Random(20261222);
        T Pick<T>(params T[] items) => items[random.Next(items.Length)];
        bool Coin() => random.Next(2) == 0;

        for (var i = 0; i < 20_000; i++)
        {
            var verdict = Pick(Plain, Personal, Cache, Orphan, Protected);
            var facts = Facts(Pick(-10, 0, 6, 8, 29, 31, 364, 366, 4000), verdict, @"D:\x\" + Pick("a.bin", "a (1).bin", "a.log", "a.msi", "a.dmp", "a.tmp")) with
            {
                Kind = Pick(Enum.GetValues<ItemKind>()),
                SizeBytes = Pick(0L, 1000, 600_000_000),
                IsTemporaryArea = verdict == Cache && Coin(),
                OwnerRunning = Coin(),
                InProject = Coin(),
                InDownloads = Coin(),
                IsDuplicate = Coin(),
                IsReferenceCopy = Coin(),
                Usage = Pick(Enum.GetValues<FileUsage>()),
                LastAccessUtc = Coin() ? null : Now.AddDays(-random.Next(500)),
                FolderActivityUtc = Coin() ? null : Now.AddDays(-random.Next(800)),
            };
            var item = Classify(facts);

            if (item.Category != ItemCategory.Other)
                Assert.True(item.Classification.Evidence.Select(e => e.Family).Distinct().Count() >= 2, facts.ToString());
            else
                Assert.True(item.Confidence is null or Confidence.Low, facts.ToString());
            if (verdict.IsProtected || facts.Usage == FileUsage.InUse)
                Assert.True(item.Confidence is null && !item.IsSelectable, facts.ToString());
            if (item.Confidence == Confidence.High)
                Assert.True(verdict == Cache && !facts.OwnerRunning && item.Risk == RiskLevel.Low, facts.ToString());
            Assert.True(item.Classification.Evidence.Count + item.Risks.Count > 0
                || item.Category == ItemCategory.Other, facts.ToString());
            Assert.All(item.Classification.Evidence, e => Assert.NotEmpty(e.Text));
            Assert.All(item.Risks, r => Assert.NotEmpty(r.Text));

            // Acrescentar um risco nunca aumenta a confiança.
            foreach (var worse in new[]
            {
                facts with { OwnerRunning = true }, facts with { InProject = true }, facts with { Usage = FileUsage.InUse },
                facts with { Verdict = verdict with { Level = ProtectionLevel.Protected } }, facts with { LastAccessUtc = Now },
            })
                Assert.True((int?)Classify(worse).Confidence is not { } c || c <= (int?)item.Confidence, $"{facts} -> {worse}");
        }
    }
}
