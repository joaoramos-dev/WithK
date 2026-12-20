using WithK.Application.Abstractions;
using WithK.Application.Pipeline.Discovery;
using WithK.Domain.Files;
using WithK.TestKit;
using static WithK.TestKit.FakeFileSystemScanner;

namespace WithK.Application.Tests.Discovery;

public class DiscoveryStageTests
{
    private const string Root = @"C:\r";
    private static readonly ScanRequest Request = new([Root]);

    private static Task<DiscoverySnapshot> Run(IEnumerable<ScanEvent> events, DiscoveryOptions? options = null,
        IProgress<ScanProgress>? progress = null, Action<int>? before = null, CancellationToken ct = default) =>
        new DiscoveryStage(new FakeFileSystemScanner(events) { BeforeEvent = before }, new FakeClock())
            .RunAsync(Request, progress, options, ct);

    private static IEnumerable<ScanEvent> Tree() =>
    [
        new DirectoryEntered(Root),
        File(Root, "raiz.bin", 100),
        new DirectoryEntered(@"C:\r\a"),
        File(@"C:\r\a", "1.bin", 200_000),
        File(@"C:\r\a", "2.bin", 200_000),
        new DirectoryEntered(@"C:\r\a\b"),
        File(@"C:\r\a\b", "3.bin", 200_000),
        File(@"C:\r\a\b", "nuvem.docx", 5_000_000, FileAttributes.Archive | CloudPlaceholderPolicy.RecallOnDataAccess),
        File(@"C:\r\a\b", "link.txt", 0, FileAttributes.ReparsePoint),
        new DirectoryEntered(@"C:\r\vazia"),
        new IssueFound(new ScanIssue(@"C:\r\j", ScanIssueKind.LinkNotFollowed, "junction")),
        new IssueFound(new ScanIssue(@"C:\r\x", ScanIssueKind.AccessDenied, "negado")),
    ];

    [Fact]
    public async Task Totals_exclude_cloud_placeholder_bytes()
    {
        var s = await Run(Tree());
        Assert.Equal(DiscoveryStatus.Completed, s.Status);
        Assert.Equal(6, s.FileCount);
        Assert.Equal(4, s.DirectoryCount);
        Assert.Equal(600_100, s.TotalBytes);
        Assert.Equal(1, s.CloudPlaceholderCount);
        Assert.Equal(5_000_000, s.CloudPlaceholderBytes);
        Assert.Equal(1, s.ReparsePointFileCount);
        Assert.Equal(1, s.LinksNotFollowed);
        Assert.Equal(2, s.IssueCount);
        Assert.Equal(FakeClock.DefaultStart, s.StartedUtc);
    }

    [Fact]
    public async Task Directory_totals_roll_up_to_the_root()
    {
        var s = await Run(Tree());
        Assert.Equal(new DirectoryTotal(600_100, 5, 3), s.Directories[Root]);
        Assert.Equal(new DirectoryTotal(600_000, 4, 1), s.Directories[@"C:\r\a"]);
        Assert.Equal(new DirectoryTotal(200_000, 2, 0), s.Directories[@"C:\r\a\b"]);
        Assert.Equal(new DirectoryTotal(0, 0, 0), s.Directories[@"C:\r\vazia"]);
    }

    [Fact]
    public async Task Size_groups_keep_only_real_candidates()
    {
        var s = await Run(Tree());
        var g = Assert.Single(s.SizeGroups);
        Assert.Equal(200_000, g.Length);
        Assert.Equal(3, g.Files.Count);
        Assert.Equal(400_000, g.PotentialBytes);
        Assert.DoesNotContain(s.SizeGroups.SelectMany(x => x.Files), f => f.IsCloudPlaceholder || f.IsReparsePoint);
    }

    [Fact]
    public async Task Files_below_threshold_are_not_candidates()
    {
        var s = await Run([new DirectoryEntered(Root), File(Root, "a", 10), File(Root, "b", 10)]);
        Assert.Empty(s.SizeGroups);
    }

    [Fact]
    public async Task Largest_files_are_sorted_and_capped()
    {
        var events = new List<ScanEvent> { new DirectoryEntered(Root) };
        events.AddRange(Enumerable.Range(1, 50).Select(i => (ScanEvent)File(Root, $"f{i}", i * 1000L)));
        var s = await Run(events, new DiscoveryOptions { LargestFilesCount = 5 });
        Assert.Equal([50_000L, 49_000, 48_000, 47_000, 46_000], s.LargestFiles.Select(f => f.Length));
    }

    [Fact]
    public async Task Recorded_issues_are_capped_but_counted()
    {
        var events = Enumerable.Range(0, 30).Select(i => (ScanEvent)new IssueFound(new ScanIssue($@"C:\r\{i}", ScanIssueKind.AccessDenied, "x")));
        var s = await Run(events, new DiscoveryOptions { MaxRecordedIssues = 10 });
        Assert.Equal(10, s.Issues.Count);
        Assert.Equal(30, s.IssueCount);
    }

    [Fact]
    public async Task Cancellation_returns_partial_result()
    {
        using var cts = new CancellationTokenSource();
        var s = await Run(Tree(), ct: cts.Token, before: i => { if (i == 4) cts.Cancel(); });
        Assert.Equal(DiscoveryStatus.Cancelled, s.Status);
        Assert.Equal(2, s.FileCount);
    }

    [Fact]
    public async Task Final_progress_matches_totals()
    {
        var reports = new List<ScanProgress>();
        var s = await Run(Tree(), progress: new SyncProgress(reports.Add));
        var last = reports[^1];
        Assert.Equal(s.FileCount, last.Files);
        Assert.Equal(s.TotalBytes, last.Bytes);
        Assert.Equal(s.DirectoryCount, last.Directories);
        Assert.Null(last.CurrentDirectory);
    }

    /// <summary>IProgress síncrono: Progress&lt;T&gt; publicaria no pool e o teste correria antes.</summary>
    private sealed class SyncProgress(Action<ScanProgress> report) : IProgress<ScanProgress>
    {
        public void Report(ScanProgress value) => report(value);
    }
}
