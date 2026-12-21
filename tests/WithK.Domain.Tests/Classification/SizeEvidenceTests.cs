using WithK.Domain.Classification;
using WithK.Domain.Protection;

namespace WithK.Domain.Tests.Classification;

public class SizeEvidenceTests
{
    [Theory]
    [InlineData(610L << 20, "Ocupa 610 MB.")]
    [InlineData(9L << 30, "Ocupa 9 GB.")]
    [InlineData(1300L << 20, "Ocupa 1,3 GB.")]
    public void Large_size_is_shown_in_a_readable_unit(long bytes, string expected)
    {
        var now = new DateTimeOffset(2026, 6, 1, 12, 0, 0, TimeSpan.Zero);
        var item = ClassifiedItem.Create(
            new ItemFacts
            {
                Path = @"C:\a.mp4",
                Kind = ItemKind.File,
                Verdict = ProtectionVerdict.Allow(ProtectionRules.Default, ""),
                SizeBytes = bytes,
                ActivityUtc = now,
            },
            ClassificationThresholds.Default,
            now);
        Assert.Equal(expected, Assert.Single(item.Classification.Evidence, e => e.Code == EvidenceCodes.Large).Text);
    }
}
