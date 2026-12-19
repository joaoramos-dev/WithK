using WithK.TestKit;

namespace WithK.Infrastructure.Tests;

public class SandboxBuilderTests
{
    [Fact]
    public void Creates_files_with_requested_size_and_age()
    {
        using var s = new SandboxBuilder();
        var f = s.File(@"a\b\c.bin", sizeBytes: 1234, ageDays: 10);
        var info = new FileInfo(f);
        Assert.Equal(1234, info.Length);
        Assert.Equal(s.Now.UtcDateTime.AddDays(-10), info.LastWriteTimeUtc);
        Assert.StartsWith(s.Root, f, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Dispose_removes_junction_without_deleting_its_target()
    {
        var outside = new SandboxBuilder();
        try
        {
            var kept = outside.File("alvo.txt");
            using (var s = new SandboxBuilder())
            {
                var link = s.Junction("link", outside.Root);
                Assert.True((new DirectoryInfo(link).Attributes & FileAttributes.ReparsePoint) != 0);
            }
            Assert.True(File.Exists(kept));
        }
        finally
        {
            outside.Dispose();
        }
    }
}
