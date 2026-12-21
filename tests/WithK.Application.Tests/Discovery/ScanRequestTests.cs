using WithK.Application.Abstractions;
using WithK.Domain.Files;

namespace WithK.Application.Tests.Discovery;

public class ScanRequestTests
{
    [Fact]
    public void Nested_and_duplicate_roots_are_collapsed()
    {
        var r = new ScanRequest([@"C:\Dados\", @"c:\dados", @"C:\Dados\Sub", @"C:\Outro"]);
        Assert.Equal([@"C:\Dados", @"C:\Outro"], r.Roots);
    }

    [Fact]
    public void Sibling_with_common_prefix_is_not_nested()
    {
        var r = new ScanRequest([@"C:\Dados", @"C:\Dados2"]);
        Assert.Equal(2, r.Roots.Count);
    }

    [Theory]
    [InlineData(@"relativo")]
    [InlineData(@"")]
    public void Rejects_invalid_roots(string root)
    {
        Assert.ThrowsAny<ArgumentException>(() => new ScanRequest([root]));
    }

    [Fact]
    public void Rejects_empty_root_list() => Assert.Throws<ArgumentException>(() => new ScanRequest([]));

    [Theory]
    [InlineData(0, 1)]
    [InlineData(4, 4)]
    [InlineData(99, ScanRequest.MaxParallelismLimit)]
    public void Parallelism_is_clamped(int requested, int expected)
    {
        Assert.Equal(expected, new ScanRequest([@"C:\x"], requested).MaxParallelism);
    }

    [Fact]
    public void Exclusions_respect_folder_boundaries()
    {
        var r = new ScanRequest([@"C:\x"], exclusions: [@"C:\x\cache"]);
        Assert.True(r.IsExcluded(@"C:\x\cache"));
        Assert.True(r.IsExcluded(@"C:\X\CACHE\sub"));
        Assert.False(r.IsExcluded(@"C:\x\cache2"));
    }

    [Theory]
    [InlineData(@"C:\a\b", @"C:\a", true)]
    [InlineData(@"C:\a", @"C:\a\", true)]
    [InlineData(@"C:\ab", @"C:\a", false)]
    [InlineData(@"C:\a", @"C:\", true)]
    [InlineData(@"D:\a", @"C:\", false)]
    public void PathScope_matches_whole_segments(string path, string parent, bool expected)
    {
        Assert.Equal(expected, PathScope.IsSameOrUnder(path, parent));
    }
}
