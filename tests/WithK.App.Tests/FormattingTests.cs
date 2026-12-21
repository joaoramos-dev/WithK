using WithK.App.Design;

namespace WithK.App.Tests;

public class FormattingTests
{
    private static readonly int[] Seconds = [8, 65, 7_400];
    private static readonly double[] MinutesAgo = [0.5, 1.5, 200, 3000];

    [Theory]
    [InlineData(-5, "0 B")]
    [InlineData(0, "0 B")]
    [InlineData(999, "999 B")]
    [InlineData(1000, "1 KB")]
    [InlineData(1536, "1,5 KB")]
    [InlineData(1024L * 1024 * 1024, "1 GB")]
    [InlineData(1023L * 1024 * 1024, "1 GB")]
    [InlineData(1234L * 1024 * 1024 * 1024, "1,2 TB")]
    public void Sizes_use_the_brazilian_format(long bytes, string expected) => Assert.Equal(expected, Formatting.Size(bytes).Replace('\u00A0', ' '));

    [Fact]
    public void Counts_and_times_agree_in_number()
    {
        Assert.Equal("1 arquivo", Formatting.Count(1, "arquivo", "arquivos"));
        Assert.Equal("1.234.567 arquivos", Formatting.Count(1_234_567, "arquivo", "arquivos"));
        Assert.Equal(["8 s", "1 min 05 s", "2 h 03 min"], Seconds.Select(s => Formatting.Elapsed(TimeSpan.FromSeconds(s))));
        var now = new DateTimeOffset(2026, 6, 1, 12, 0, 0, TimeSpan.Zero);
        Assert.Equal(["agora há pouco", "há 1 minuto", "há 3 horas", "há 2 dias"],
            MinutesAgo.Select(m => Formatting.Ago(now.AddMinutes(-m), now)));
        Assert.StartsWith("em ", Formatting.Ago(now.AddDays(-60), now), StringComparison.Ordinal);
        Assert.Equal("agora há pouco", Formatting.Ago(now.AddHours(1), now));
    }
}
