using WithK.Core;

namespace WithK.Core.Tests;

public class RemovalTests
{
    private static Finding FindingFor(string path, Confidence c = Confidence.High)
    {
        var fi = new FileInfo(path);
        return new Finding
        {
            Entry = new FileEntry(path, false, fi.Length, fi.CreationTimeUtc, fi.LastWriteTimeUtc, null, fi.Attributes),
            Category = Category.Temporary,
            Confidence = c,
        };
    }

    private static (RemovalService svc, List<string> recycled) Service(Sandbox s, SystemContext? ctx = null)
    {
        var recycled = new List<string>();
        var svc = new RemovalService(new ProtectionService(ctx ?? s.Context()), Path.Combine(s.Root, "log.jsonl"),
            p => { recycled.Add(p); return (true, 0, false); });
        return (svc, recycled);
    }

    [Fact]
    public void Valid_item_goes_to_recycle_bin_and_is_logged()
    {
        using var s = new Sandbox();
        var f = s.File(@"Temp\a.tmp", ageDays: 30);
        var (svc, recycled) = Service(s);
        var outcome = svc.RecycleOne(FindingFor(f));
        if (!RemovalService.IsFixedLocalDrive(f))
        {
            Assert.Equal(RemovalStatus.SkippedUnsupportedDrive, outcome.Status);
            return;
        }
        Assert.Equal(RemovalStatus.Recycled, outcome.Status);
        Assert.Single(recycled);
    }

    [Fact]
    public void Protected_item_is_never_recycled()
    {
        using var s = new Sandbox();
        var f = s.File(@"FakeWindows\x.tmp");
        var (svc, recycled) = Service(s);
        Assert.Equal(RemovalStatus.SkippedProtected, svc.RecycleOne(FindingFor(f)).Status);
        Assert.Empty(recycled);
    }

    [Fact]
    public void Item_that_became_protected_after_scan_is_skipped()
    {
        using var s = new Sandbox();
        var f = s.File(@"Data\App\x.tmp");
        var finding = FindingFor(f);
        var ctx = new SystemContext { ProtectedRoots = new[] { s.Protected }, RunningProcessDirs = new[] { Path.Combine(s.Data, "App") } };
        var (svc, recycled) = Service(s, ctx);
        Assert.Equal(RemovalStatus.SkippedProtected, svc.RecycleOne(finding).Status);
        Assert.Empty(recycled);
    }

    [Fact]
    public void Modified_item_is_skipped()
    {
        using var s = new Sandbox();
        var f = s.File(@"Temp\a.tmp", ageDays: 30);
        var finding = FindingFor(f);
        File.AppendAllText(f, "changed");
        var (svc, recycled) = Service(s);
        Assert.Equal(RemovalStatus.SkippedChanged, svc.RecycleOne(finding).Status);
        Assert.Empty(recycled);
    }

    [Fact]
    public void Locked_item_is_skipped()
    {
        using var s = new Sandbox();
        var f = s.File(@"Temp\a.tmp", ageDays: 30);
        var finding = FindingFor(f);
        using var hold = new FileStream(f, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
        var (svc, recycled) = Service(s);
        Assert.Equal(RemovalStatus.SkippedLocked, svc.RecycleOne(finding).Status);
        Assert.Empty(recycled);
    }

    [Fact]
    public void Protected_confidence_is_never_recycled()
    {
        using var s = new Sandbox();
        var f = s.File(@"Temp\a.tmp", ageDays: 30);
        var (svc, recycled) = Service(s);
        Assert.Equal(RemovalStatus.SkippedProtected, svc.RecycleOne(FindingFor(f, Confidence.Protected)).Status);
        Assert.Empty(recycled);
    }
}
