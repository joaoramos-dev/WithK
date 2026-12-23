using WithK.Domain.Files;
using WithK.Infrastructure.Tests.Cleanup;

namespace WithK.Infrastructure.Tests.FileSystem;

/// <summary>Pastas vazias são percorridas e nunca viram recomendação: alguns programas esperam encontrá-las.</summary>
public sealed class EmptyDirectoryTests
{
    [Fact]
    public async Task Empty_folders_are_visited_never_suggested_and_stay_as_they_are()
    {
        using var rig = new RemovalRig();
        string[] empty = ["vazia", @"a\b\c\d", @"Local\Temp\vazia", @"Roaming\App\Cache\sub", @"projeto\node_modules"];
        foreach (var directory in empty)
            rig.Box.Dir(Path.Join("disco", directory));
        rig.File("velho.log", 60_000);

        var report = await rig.AnalyzeAsync();
        Assert.Equal("velho.log", Path.GetFileName(Assert.Single(report.Items).Path));
        Assert.Equal((1L, 0L), (report.Summary.FileCount, report.Gaps.Unread));
        await rig.RemoveAsync("velho.log");
        Assert.All(empty, d => Assert.True(Directory.Exists(rig.PathOf(d))));
    }

    [Fact]
    public async Task Only_empty_folders_is_a_report_without_items()
    {
        using var rig = new RemovalRig();
        for (var i = 0; i < 50; i++)
            rig.Box.Dir($@"disco\p{i}\q");
        Assert.Empty((await rig.AnalyzeAsync()).Items);
    }
}
