using System.Diagnostics;
using WithK.Application.Abstractions;
using WithK.Application.Pipeline.Discovery;
using WithK.Domain.Files;
using WithK.Infrastructure.FileSystem;
using WithK.TestKit;
using Xunit.Abstractions;

namespace WithK.Infrastructure.Tests.FileSystem;

public class FileSystemScannerTests(ITestOutputHelper output)
{
    private static async Task<List<ScanEvent>> ScanAll(ScanRequest request, IFileSystemScanner? scanner = null)
    {
        var events = new List<ScanEvent>();
        await foreach (var ev in (scanner ?? new FileSystemScanner()).ScanAsync(request))
            events.Add(ev);
        return events;
    }

    private static List<FileEntry> Files(IEnumerable<ScanEvent> events) => events.OfType<FileFound>().Select(f => f.Entry).ToList();

    private static List<ScanIssue> Issues(IEnumerable<ScanEvent> events) => events.OfType<IssueFound>().Select(i => i.Issue).ToList();

    [Fact]
    public async Task Lists_files_and_folders_with_metadata_from_the_listing()
    {
        using var s = new SandboxBuilder();
        s.File(@"a\um.bin", sizeBytes: 1234, ageDays: 10);
        s.File(@"a\b\dois.txt", sizeBytes: 5, ageDays: 3);
        s.Dir("vazia");
        Directory.SetCreationTimeUtc(s.PathOf("vazia"), s.Now.AddDays(-4).UtcDateTime);

        var events = await ScanAll(new ScanRequest([s.Root]));

        // A raiz não aparece em nenhuma listagem; as outras trazem a data da própria pasta.
        Assert.Null(events.OfType<DirectoryEntered>().Single(d => d.Path == s.Root).CreatedUtc);
        Assert.Equal(s.Now.AddDays(-4), events.OfType<DirectoryEntered>().Single(d => d.Path == s.PathOf("vazia")).CreatedUtc);
        var files = Files(events).ToDictionary(f => f.Name);
        Assert.Equal(2, files.Count);
        Assert.Equal(1234, files["um.bin"].Length);
        Assert.Equal(s.PathOf("a"), files["um.bin"].Directory);
        Assert.Equal(s.Now.AddDays(-10), files["um.bin"].LastWriteUtc);
        Assert.Equal(s.Now.AddDays(-3), files["dois.txt"].CreatedUtc);
        Assert.Equal(
            [s.Root, s.PathOf("a"), s.PathOf(@"a\b"), s.PathOf("vazia")],
            events.OfType<DirectoryEntered>().Select(d => d.Path).Order(StringComparer.OrdinalIgnoreCase));
        Assert.Empty(Issues(events));
    }

    [Fact]
    public async Task Junction_to_outside_is_recorded_and_not_followed()
    {
        using var outside = new SandboxBuilder();
        outside.File("segredo.txt");
        using var s = new SandboxBuilder();
        s.File("normal.txt");
        var link = s.Junction("atalho", outside.Root);

        var events = await ScanAll(new ScanRequest([s.Root]));

        Assert.Equal(["normal.txt"], Files(events).Select(f => f.Name));
        var issue = Assert.Single(Issues(events));
        Assert.Equal(ScanIssueKind.LinkNotFollowed, issue.Kind);
        Assert.Equal(link, issue.Path);
        Assert.DoesNotContain(events.OfType<DirectoryEntered>(), d => d.Path.StartsWith(link, StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task Junction_cycle_terminates()
    {
        using var s = new SandboxBuilder();
        s.File(@"a\b\x.txt");
        s.Junction(@"a\b\volta", s.Root);

        var events = await ScanAll(new ScanRequest([s.Root]));

        Assert.Single(Files(events));
        Assert.Equal(ScanIssueKind.LinkNotFollowed, Assert.Single(Issues(events)).Kind);
    }

    [SymlinkFact]
    public async Task Directory_symlink_is_not_followed()
    {
        using var outside = new SandboxBuilder();
        outside.File("segredo.txt");
        using var s = new SandboxBuilder();
        Assert.NotNull(s.TrySymlinkDirectory("sym", outside.Root));

        var events = await ScanAll(new ScanRequest([s.Root]));

        Assert.Empty(Files(events));
        Assert.Equal(ScanIssueKind.LinkNotFollowed, Assert.Single(Issues(events)).Kind);
    }

    [SymlinkFact]
    public async Task File_symlink_is_listed_as_a_link_and_never_a_candidate()
    {
        using var outside = new SandboxBuilder();
        var target = outside.File("segredo.log", 60_000);
        using var s = new SandboxBuilder();
        s.File("normal.log", 60_000);
        var link = File.CreateSymbolicLink(s.PathOf("sym.log"), target).FullName;

        var snapshot = await new DiscoveryStage(new FileSystemScanner(), new FakeClock()).RunAsync(new ScanRequest([s.Root]));

        // O link é contado, com o tamanho dele e não o do destino, mas nenhuma lista de candidatos o recebe.
        Assert.Equal(2, snapshot.FileCount);
        Assert.Equal(1, snapshot.ReparsePointFileCount);
        Assert.Equal(60_000, snapshot.TotalBytes);
        Assert.Equal(["normal.log"], snapshot.LargestFiles.Select(f => f.Name));
        Assert.DoesNotContain(snapshot.Notable, f => f.FullPath == link);
        Assert.DoesNotContain(snapshot.SizeGroups.SelectMany(g => g.Files), f => f.FullPath == link);
    }

    [SymlinkTheory]
    [InlineData(HoldMode.Move)]
    [InlineData(HoldMode.Keep)]
    public void File_symlink_is_never_held_for_removal(HoldMode mode)
    {
        using var outside = new SandboxBuilder();
        var target = outside.File("segredo.txt", 60_000);
        using var s = new SandboxBuilder();
        var link = File.CreateSymbolicLink(s.PathOf("sym.txt"), target).FullName;

        // Mesmo que um arquivo vire link depois da análise, a remoção não o prende nem alcança o destino.
        var held = new Infrastructure.Cleanup.FileHolder().Hold(link, mode);

        Assert.Null(held.File);
        Assert.Equal(WithK.Domain.Cleanup.RemovalRefusal.Link, held.Refusal);
        Assert.Equal(target, new FileInfo(link).LinkTarget);
        Assert.Equal(60_000, new FileInfo(target).Length);
    }

    [Fact]
    public async Task Root_that_is_a_junction_is_not_entered()
    {
        using var outside = new SandboxBuilder();
        outside.File("segredo.txt");
        using var s = new SandboxBuilder();
        var link = s.Junction("j", outside.Root);

        var events = await ScanAll(new ScanRequest([link]));

        Assert.Empty(Files(events));
        Assert.Equal(ScanIssueKind.LinkNotFollowed, Assert.Single(Issues(events)).Kind);
    }

    [Fact]
    public async Task Scanning_writes_nothing()
    {
        using var outside = new SandboxBuilder();
        using var s = new SandboxBuilder();
        s.File(@"a\um.bin", 100, ageDays: 30);
        s.File(@"a\b\dois.bin", 0, ageDays: 900);
        s.File(@"oculto.sys", 10);
        File.SetAttributes(s.PathOf("oculto.sys"), FileAttributes.Hidden | FileAttributes.System);
        s.Junction(@"a\link", outside.Root);
        s.Bulk("massa", 300, perDirectory: 50);
        var before = await s.StableSnapshotAsync();

        await new DiscoveryStage(new FileSystemScanner(), new FakeClock()).RunAsync(new ScanRequest([s.Root], maxParallelism: 4));

        var after = s.Snapshot();
        var changed = before.Except(after).Concat(after.Except(before)).Select(l => l.Replace(s.Root, "<raiz>", StringComparison.OrdinalIgnoreCase));
        Assert.True(before.SequenceEqual(after), "Diferenças:\n" + string.Join('\n', changed));
    }

    [Fact]
    public async Task Denied_folder_is_reported_and_scan_continues()
    {
        using var s = new SandboxBuilder();
        s.File(@"proibida\x.txt");
        s.File(@"livre\y.txt");
        var denied = s.DenyListing("proibida");

        var events = await ScanAll(new ScanRequest([s.Root]));

        Assert.Equal(["y.txt"], Files(events).Select(f => f.Name));
        var issue = Assert.Single(Issues(events));
        Assert.Equal(ScanIssueKind.AccessDenied, issue.Kind);
        Assert.Equal(denied, issue.Path);
    }

    [Fact]
    public async Task Paths_longer_than_260_characters_are_scanned()
    {
        using var s = new SandboxBuilder();
        var deep = string.Join('\\', Enumerable.Repeat(new string('p', 40), 8));
        var file = s.File(Path.Combine(deep, "fundo.txt"), 7);
        Assert.True(file.Length > 260);

        var events = await ScanAll(new ScanRequest([s.Root]));

        var entry = Assert.Single(Files(events));
        Assert.Equal(file, entry.FullPath);
        Assert.Equal(7, entry.Length);
    }

    [Fact]
    public async Task Offline_file_is_flagged_as_cloud_placeholder()
    {
        using var s = new SandboxBuilder();
        var path = s.File("nuvem.docx", 50);
        File.SetAttributes(path, FileAttributes.Archive | FileAttributes.Offline);

        var entry = Assert.Single(Files(await ScanAll(new ScanRequest([s.Root]))));

        Assert.True(entry.IsCloudPlaceholder);
        Assert.True(entry.Traits.HasFlag(EntryTraits.CloudPlaceholder));
    }

    [Fact]
    public async Task Excluded_folders_are_skipped()
    {
        using var s = new SandboxBuilder();
        s.File(@"cache\lixo.tmp");
        s.File(@"docs\a.txt");

        var events = await ScanAll(new ScanRequest([s.Root], exclusions: [s.PathOf("cache")]));

        Assert.Equal(["a.txt"], Files(events).Select(f => f.Name));
    }

    [Fact]
    public async Task Missing_root_and_file_root_become_issues()
    {
        using var s = new SandboxBuilder();
        var file = s.File("arquivo.txt");
        var missing = s.PathOf("nao-existe");

        var issues = Issues(await ScanAll(new ScanRequest([missing, file])));

        Assert.Contains(issues, i => i.Path == missing && i.Kind == ScanIssueKind.NotFound);
        Assert.Contains(issues, i => i.Path == file && i.Kind == ScanIssueKind.IoError);
    }

    [Fact]
    public async Task Tiny_channel_with_many_workers_loses_nothing()
    {
        using var s = new SandboxBuilder();
        s.Bulk("m", 3000, perDirectory: 100);

        var events = await ScanAll(new ScanRequest([s.Root], maxParallelism: 8), new FileSystemScanner(channelCapacity: 1));

        var names = Files(events).Select(f => f.Name).ToList();
        Assert.Equal(3000, names.Count);
        Assert.Equal(3000, names.Distinct().Count());
    }

    [Fact]
    public async Task Cancellation_stops_quickly_and_releases_every_handle()
    {
        var s = new SandboxBuilder();
        try
        {
            s.Bulk("m", 20_000, perDirectory: 500);
            using var cts = new CancellationTokenSource();
            var stopwatch = new Stopwatch();
            var seen = 0;

            await Assert.ThrowsAnyAsync<OperationCanceledException>(async () =>
            {
                await foreach (var _ in new FileSystemScanner().ScanAsync(new ScanRequest([s.Root], maxParallelism: 4), cts.Token))
                {
                    if (++seen == 500)
                    {
                        stopwatch.Start();
                        await cts.CancelAsync();
                    }
                }
            });
            stopwatch.Stop();

            Assert.True(stopwatch.Elapsed < TimeSpan.FromSeconds(1), $"Cancelamento levou {stopwatch.Elapsed}.");
            Assert.True(seen < 20_000);
        }
        finally
        {
            s.Dispose();
        }

        // Se algum handle de pasta ficasse aberto, a exclusão falharia e a pasta continuaria lá.
        Assert.False(Directory.Exists(s.Root));
    }

    [Fact]
    public async Task Breaking_out_early_releases_every_handle()
    {
        var s = new SandboxBuilder();
        s.Bulk("m", 5000, perDirectory: 250);
        await foreach (var ev in new FileSystemScanner().ScanAsync(new ScanRequest([s.Root], maxParallelism: 4)))
        {
            if (ev is FileFound)
                break;
        }

        s.Dispose();
        Assert.False(Directory.Exists(s.Root));
    }

    [Fact]
    public async Task Fifty_thousand_items_end_to_end()
    {
        using var s = new SandboxBuilder();
        var watch = Stopwatch.StartNew();
        s.Bulk("m", 50_000, perDirectory: 1000);
        var created = watch.Elapsed;

        watch.Restart();
        var snapshot = await new DiscoveryStage(new FileSystemScanner(), new FakeClock()).RunAsync(new ScanRequest([s.Root], maxParallelism: 4));
        output.WriteLine($"50 mil itens: criação {created}, varredura {watch.Elapsed}.");

        Assert.Equal(DiscoveryStatus.Completed, snapshot.Status);
        Assert.Equal(50_000, snapshot.FileCount);
        Assert.Equal(52, snapshot.DirectoryCount); // raiz + "m" + 50 subpastas
        Assert.Equal(new DirectoryTotal(0, 50_000, 51), snapshot.Directories[s.Root] with { NewestActivityUtc = null });
        Assert.Equal(0, snapshot.IssueCount);
    }

    [PerfFact]
    public async Task One_million_items_with_bounded_memory()
    {
        using var s = new SandboxBuilder();
        var watch = Stopwatch.StartNew();
        s.Bulk("m", 1_000_000, perDirectory: 1000);
        var created = watch.Elapsed;

        GC.Collect();
        var baseline = GC.GetTotalMemory(forceFullCollection: true);
        long peak = 0;
        var progress = new SyncProgress(_ => peak = Math.Max(peak, GC.GetTotalMemory(false)));

        watch.Restart();
        var snapshot = await new DiscoveryStage(new FileSystemScanner(), new FakeClock())
            .RunAsync(new ScanRequest([s.Root], maxParallelism: 4), progress);
        var scanned = watch.Elapsed;
        peak = Math.Max(peak, GC.GetTotalMemory(false));

        var peakMb = (peak - baseline) / (1024.0 * 1024.0);
        output.WriteLine($"1M itens: criação {created}, varredura {scanned}, pico de memória gerenciada {peakMb:F1} MB acima da base.");

        Assert.Equal(1_000_000, snapshot.FileCount);
        Assert.True(peakMb < 200, $"Pico de {peakMb:F1} MB.");
    }

    private sealed class SyncProgress(Action<ScanProgress> report) : IProgress<ScanProgress>
    {
        public void Report(ScanProgress value) => report(value);
    }
}
