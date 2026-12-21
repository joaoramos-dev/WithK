using WithK.Application.Abstractions;
using WithK.Application.Pipeline.Context;
using WithK.Application.Pipeline.Discovery;
using WithK.Application.Pipeline.Fingerprinting;
using WithK.Domain.Apps;
using WithK.Domain.Files;
using WithK.Domain.Fingerprinting;
using WithK.Domain.Protection;
using WithK.TestKit;

namespace WithK.Application.Tests.Context;

public class ContextStageTests
{
    private const string Cache = SyntheticSystem.Roaming + @"\App\Cache";

    private sealed class FakeContext(SystemSnapshot system) : ISystemContextProvider, IAppRuleSource
    {
        public SystemSnapshot Capture(CancellationToken cancellationToken = default) => system;

        public AppRuleCatalog Load() => AppRuleCatalog.FromDefinitions(
            [new AppRuleDefinition("app", "App", 1, new AppMatch { Installed = ["App"] }, [@"%APPDATA%\App\Cache"], [], "app.json")]);
    }

    private static FileEntry Entry(string path) =>
        new(Path.GetDirectoryName(path)!, Path.GetFileName(path), 100, FakeClock.DefaultStart, FakeClock.DefaultStart, FakeClock.DefaultStart, FileAttributes.Normal);

    private static DiscoverySnapshot Discovery(FileEntry[] largest, params string[] directories) =>
        new([@"C:\"], DiscoveryStatus.Completed, FakeClock.DefaultStart, TimeSpan.Zero, largest.Length, directories.Length, 0, 0, 0, 0, 0,
            directories.ToDictionary(d => d, _ => new DirectoryTotal(1000, 5, 0)), largest, [], [], 0);

    private static Task<ContextResult> Run(DiscoverySnapshot discovery, FingerprintResult? fingerprint = null, bool installed = true, CancellationToken ct = default)
    {
        var fake = new FakeContext(SyntheticSystem.Create() with { InstalledApps = installed ? [new InstalledApp("App", null, null)] : [] });
        return new ContextStage(fake, fake).RunAsync(discovery, fingerprint, cancellationToken: ct);
    }

    [Fact]
    public async Task Every_candidate_is_annotated_once()
    {
        FileEntry a = Entry(@"C:\Windows\a.txt"), b = Entry(@"D:\b.txt"), c = Entry(@"D:\c.txt"), d = Entry(@"D:\d.txt"), e = Entry(@"D:\e.txt");
        var id = new FileIdentity(1, 1, 1, 100, FakeClock.DefaultStart);
        var fingerprint = new FingerprintResult(FingerprintStatus.Completed, TimeSpan.Zero,
            [new DuplicateGroup(100, new ContentHash(new string('a', 64)), [new PhysicalCopy(id, [b]), new PhysicalCopy(id with { FileId = 2 }, [c])])],
            [new HardlinkSet(id, [b, d])], [new SizeGroup(100, [e])], [], 0, 0, 0, 0);

        var r = await Run(Discovery([a, b]), fingerprint);

        Assert.Equal(5, r.Files.Count);
        Assert.True(r.Files[a.FullPath].Verdict.IsProtected);
        Assert.Equal((1, 4), (r.ProtectedCount, r.EligibleCount));
    }

    [Fact]
    public async Task Cache_areas_come_only_from_recognized_apps()
    {
        var discovery = Discovery([], Cache, Cache + @"\sub", SyntheticSystem.Roaming + @"\App", @"D:\App\Cache");
        var area = Assert.Single((await Run(discovery)).CacheAreas);
        Assert.Equal((Cache, "App", 1000L), (area.Directory, area.AppName, area.Total.Bytes));
        Assert.Empty((await Run(discovery, installed: false)).CacheAreas);
    }

    [Fact]
    public async Task Cloud_directories_seen_by_the_scan_are_protected()
    {
        var file = Entry(@"D:\Nuvem\foto.jpg");
        Assert.False((await Run(Discovery([file]))).Files[file.FullPath].Verdict.IsProtected);
        var r = await Run(Discovery([file]) with { CloudDirectories = [@"D:\Nuvem"] });
        Assert.Equal(ProtectionRules.SyncFolder, r.Files[file.FullPath].Verdict.RuleId);
    }

    [Fact]
    public async Task Cancellation_is_honored() =>
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Run(Discovery([]), ct: new CancellationToken(true)));
}
