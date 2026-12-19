using WithK.Core;

namespace WithK.Core.Tests;

public class AnalyzerTests
{
    private static async Task<ScanResult> Scan(Sandbox s, SystemContext? ctx = null, params string[] roots)
    {
        var analyzer = new StorageAnalyzer(new ProtectionService(ctx ?? s.Context()));
        var opts = new ScanOptions
        {
            Roots = roots.Length > 0 ? roots : new[] { s.Root },
            NowUtc = Sandbox.Now,
            DuplicateMinSize = 1024,
        };
        return await analyzer.AnalyzeAsync(opts, null, CancellationToken.None);
    }

    private static Finding? Find(ScanResult r, string path) =>
        r.Findings.FirstOrDefault(f => f.FullPath.Equals(path, StringComparison.OrdinalIgnoreCase));

    [Fact]
    public async Task Old_file_in_user_temp_is_high_confidence_temporary()
    {
        using var s = new Sandbox();
        var f = s.File(@"Temp\old.tmp", ageDays: 30);
        var r = await Scan(s);
        var finding = Find(r, f);
        Assert.NotNull(finding);
        Assert.Equal(Category.Temporary, finding!.Category);
        Assert.Equal(Confidence.High, finding.Confidence);
    }

    [Fact]
    public async Task Recent_file_in_temp_is_capped_to_low()
    {
        using var s = new Sandbox();
        var f = s.File(@"Temp\new.tmp", ageDays: 1);
        var r = await Scan(s);
        Assert.Equal(Confidence.Low, Find(r, f)!.Confidence);
    }

    [Fact]
    public async Task Age_alone_never_produces_more_than_low()
    {
        using var s = new Sandbox();
        var f = s.File(@"Data\report.pdf", sizeBytes: 11 * 1024 * 1024, ageDays: 2000);
        var r = await Scan(s);
        var finding = Find(r, f);
        Assert.NotNull(finding);
        Assert.Equal(Category.Old, finding!.Category);
        Assert.Equal(Confidence.Low, finding.Confidence);
    }

    [Fact]
    public async Task Dll_outside_temp_is_never_recommended()
    {
        using var s = new Sandbox();
        var dll = s.File(@"Data\SomeApp\lib.dll", sizeBytes: 600 * 1024 * 1024 / 1000, ageDays: 3000);
        var r = await Scan(s);
        Assert.Null(Find(r, dll));
    }

    [Fact]
    public async Task Protected_area_is_not_scanned()
    {
        using var s = new Sandbox();
        var f = s.File(@"FakeWindows\Temp\junk.tmp", ageDays: 100);
        var r = await Scan(s);
        Assert.DoesNotContain(r.Findings, x => x.FullPath.StartsWith(s.Protected, StringComparison.OrdinalIgnoreCase));
        Assert.True(r.ProtectedItemsSkipped > 0);
    }

    [Fact]
    public async Task Junctions_are_not_followed()
    {
        using var s = new Sandbox();
        var outside = Path.Combine(Path.GetDirectoryName(s.Root)!, "outside-" + Guid.NewGuid().ToString("N")[..6]);
        Directory.CreateDirectory(outside);
        try
        {
            File.WriteAllText(Path.Combine(outside, "x.tmp"), "x");
            s.Junction(@"Data\link", outside);
            var r = await Scan(s);
            Assert.DoesNotContain(r.Findings, x => x.FullPath.Contains(@"\link\", StringComparison.OrdinalIgnoreCase));
        }
        finally
        {
            Directory.Delete(outside, true);
        }
    }

    [Fact]
    public async Task Duplicates_keep_oldest_copy_and_are_at_most_moderate()
    {
        using var s = new Sandbox();
        var original = s.File(@"Data\a\photo.jpg", sizeBytes: 200_000, ageDays: 500, fill: 7);
        var copy = s.File(@"Data\b\photo (1).jpg", sizeBytes: 200_000, ageDays: 100, fill: 7);
        var different = s.File(@"Data\c\other.jpg", sizeBytes: 200_000, ageDays: 100, fill: 8);
        var r = await Scan(s);

        Assert.Null(Find(r, original)?.DuplicateGroup);
        var dup = Find(r, copy);
        Assert.NotNull(dup);
        Assert.Equal(Category.Duplicate, dup!.Category);
        Assert.Equal(original, dup.DuplicateOf, ignoreCase: true);
        Assert.True(dup.Confidence <= Confidence.Moderate);
        Assert.Null(Find(r, different)?.DuplicateGroup);
    }

    [Fact]
    public async Task Build_artifacts_of_stale_project_are_reported_as_folder()
    {
        using var s = new Sandbox();
        s.File(@"Data\proj\package.json", ageDays: 400);
        s.File(@"Data\proj\node_modules\lib\index.js", sizeBytes: 5000, ageDays: 400);
        var r = await Scan(s);
        var f = Find(r, Path.Combine(s.Data, "proj", "node_modules"));
        Assert.NotNull(f);
        Assert.True(f!.Entry.IsDirectory);
        Assert.Equal(Category.Cache, f.Category);
        Assert.Equal(Confidence.Moderate, f.Confidence);
        // Arquivos dentro do grupo não aparecem individualmente.
        Assert.DoesNotContain(r.Findings, x => x.FullPath.EndsWith("index.js"));
    }

    [Fact]
    public async Task Scan_root_itself_is_never_a_finding()
    {
        using var s = new Sandbox();
        s.File(@"Data\old\a.bin", sizeBytes: 60 * 1024 * 1024 / 100, ageDays: 3000);
        var r = await Scan(s, null, s.Data);
        Assert.DoesNotContain(r.Findings, x => x.FullPath.Equals(s.Data, StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task Cancellation_returns_partial_result()
    {
        using var s = new Sandbox();
        for (int i = 0; i < 50; i++) s.File($@"Data\f{i}.txt");
        var analyzer = new StorageAnalyzer(new ProtectionService(s.Context()));
        using var cts = new CancellationTokenSource();
        cts.Cancel();
        var r = await analyzer.AnalyzeAsync(new ScanOptions { Roots = new[] { s.Root }, NowUtc = Sandbox.Now }, null, cts.Token)
            .ContinueWith(t => t.IsCanceled ? null : t.Result);
        Assert.True(r is null || r.Cancelled);
    }
}
