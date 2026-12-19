using WithK.Infrastructure;
using WithK.TestKit;

namespace WithK.Infrastructure.Tests;

public class AppDataPathsTests
{
    [Fact]
    public void Default_root_is_under_local_app_data()
    {
        var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        var paths = new AppDataPaths();
        Assert.Equal(Path.Combine(local, "WithK"), paths.Root, ignoreCase: true);
        Assert.StartsWith(paths.Root, paths.Logs, StringComparison.OrdinalIgnoreCase);
        Assert.StartsWith(paths.Root, paths.Data, StringComparison.OrdinalIgnoreCase);
    }

    [Theory]
    [InlineData("relativo\\pasta")]
    [InlineData("")]
    [InlineData("   ")]
    public void Rejects_non_absolute_roots(string root)
    {
        Assert.ThrowsAny<ArgumentException>(() => new AppDataPaths(root));
    }

    [Fact]
    public void EnsureCreated_creates_logs_and_data()
    {
        using var s = new SandboxBuilder();
        var paths = new AppDataPaths(s.PathOf("app"));
        paths.EnsureCreated();
        Assert.True(Directory.Exists(paths.Logs));
        Assert.True(Directory.Exists(paths.Data));
    }
}
