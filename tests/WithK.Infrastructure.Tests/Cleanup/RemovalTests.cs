using System.Security.AccessControl;
using System.Security.Principal;
using WithK.Application.Abstractions;
using WithK.Application.Cleanup;
using WithK.Domain.Classification;
using WithK.Domain.Cleanup;
using WithK.Domain.Protection;
using WithK.Domain.Recommendations;
using WithK.Domain.Risk;
using WithK.Infrastructure.Cleanup;
using WithK.TestKit;

namespace WithK.Infrastructure.Tests.Cleanup;

/// <summary>O caminho normal, as recusas da revisão e a volta.</summary>
public sealed class RemovalTests(Xunit.Abstractions.ITestOutputHelper output) : RemovalTestBase
{
    [Fact]
    public async Task Reviewing_changes_nothing_on_disk()
    {
        await Ready();
        var before = await _rig.Box.StableSnapshotAsync();
        var plan = await _rig.PlanAsync(Log, Cache, CopyB);
        Assert.Equal(3, plan.Items.Count);
        Assert.Empty(plan.Refused);
        Assert.Equal(4, plan.FileCount);
        Assert.Equal(60_000 + 5000 + 1_500_000, plan.Bytes);
        Assert.Equal(before, _rig.Box.Snapshot());
    }

    [Fact]
    public async Task Moves_only_the_confirmed_files_and_restores_them_identical()
    {
        await Ready();
        var contents = _rig.Contents();
        var before = Snapshot();

        var record = await _rig.RemoveAsync(Log, Cache, CopyB);
        Assert.Equal(OperationStatus.Completed, record.Status);
        Assert.Equal(4, record.Entries.Count);
        Assert.All(record.Entries, e =>
        {
            Assert.Equal(EntryState.Moved, e.State);
            Assert.False(File.Exists(e.Source));
            Assert.True(File.Exists(e.Quarantine));
        });
        // O protegido, a cópia de referência e as pastas ficam onde estavam.
        Assert.True(File.Exists(_rig.PathOf(Cache + @"\estado.db")));
        Assert.True(File.Exists(_rig.PathOf(CopyA)));
        Assert.True(Directory.Exists(_rig.PathOf(Cache + @"\sub")));
        // O registro no disco conta a mesma história, e o manifesto da quarentena traz a origem de cada arquivo.
        var saved = _rig.Journal.Load(record.Id)!.Entries;
        Assert.Equal(record.Entries.Select(e => e with { Copies = null }), saved.Select(e => e with { Copies = null }));
        Assert.All(saved, e => Assert.Equal(e.Source == _rig.PathOf(CopyB) ? [_rig.PathOf(CopyA)] : [], e.Copies!));
        var manifest = await File.ReadAllLinesAsync(Path.Join(Path.GetDirectoryName(record.Entries[0].Quarantine), "manifest.jsonl"));
        Assert.Equal(4, manifest.Length);
        Assert.All(record.Entries, e => Assert.Contains(manifest, l => l.Contains(e.Sha256!, StringComparison.Ordinal)));

        var restored = await _rig.Recovery.RestoreAsync(record.Id);
        Assert.All(restored.Entries, e => Assert.Equal(EntryState.Restored, e.State));
        var after = Snapshot();
        Assert.True(before.SequenceEqual(after), string.Join("\n", before.Except(after).Concat(after.Except(before))));
        Assert.Equal(contents, _rig.Contents());
        Assert.False(_rig.Journal.Load(record.Id)!.CanRestore);

        List<string> Snapshot() => [.. Directory.EnumerateFiles(_rig.Root, "*", SearchOption.AllDirectories).Order()
            .Select(f => new FileInfo(f)).Select(f => $"{f.FullName}|{f.Length}|{f.CreationTimeUtc.Ticks}|{f.LastWriteTimeUtc.Ticks}|{f.LastAccessTimeUtc.Ticks}|{f.Attributes}")];
    }

    /// <summary>Caches têm milhares de arquivos pequenos, e cada um é gravado no registro com escrita forçada no disco.</summary>
    [Fact]
    public async Task Thousands_of_small_files_leave_and_return()
    {
        for (var i = 0; i < 2000; i++)
            _rig.File($@"{Cache}\{i % 20}\{i}", 50 + i, 60, (byte)i);
        await _rig.AnalyzeAsync();
        var contents = _rig.Contents();
        var watch = System.Diagnostics.Stopwatch.StartNew();
        var plan = await _rig.PlanAsync(Cache);
        var review = watch.Elapsed;
        var record = await _rig.ExecuteAsync(plan);
        var move = watch.Elapsed - review;
        Assert.Equal(2000, record.Entries.Count(e => e.State == EntryState.Moved));
        Assert.Equal(contents, _rig.Contents());
        var restored = await _rig.Recovery.RestoreAsync(record.Id);
        Assert.All(restored.Entries, e => Assert.Equal(EntryState.Restored, e.State));
        output.WriteLine($"TEMPO revisão {review.TotalSeconds:0.0} s, mover {move.TotalSeconds:0.0} s");
        Assert.True(watch.Elapsed < TimeSpan.FromMinutes(2), $"{watch.Elapsed}");
    }

    [Fact]
    public async Task Review_explains_each_refusal()
    {
        await Ready();
        var path = _rig.PathOf(Log);

        File.AppendAllText(path, "x");
        Assert.Equal(RemovalRefusal.Changed, ReasonOf(await _rig.PlanAsync(Log)));

        await Reset();
        File.SetLastWriteTimeUtc(path, DateTime.UtcNow);
        Assert.Equal(RemovalRefusal.Changed, ReasonOf(await _rig.PlanAsync(Log)));

        await Reset();
        using (new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
            Assert.Equal(RemovalRefusal.InUse, ReasonOf(await _rig.PlanAsync(Log)));

        _rig.Box.Hardlink(@"disco\outro.txt", path);
        Assert.Equal(RemovalRefusal.OtherLinks, ReasonOf(await _rig.PlanAsync(Log)));

        await Reset();
        File.Move(path, path + ".x");
        Assert.Equal(RemovalRefusal.NotFound, ReasonOf(await _rig.PlanAsync(Log)));

        await Reset();
        File.SetAttributes(path, FileAttributes.System);
        Assert.Equal(RemovalRefusal.Protected, ReasonOf(await _rig.PlanAsync(Log)));

        await Reset();
        _rig.Computer = _rig.Computer with { SyncRoots = [new SyncRoot("Nuvem", _rig.Root)] };
        Assert.Equal(RemovalRefusal.Protected, ReasonOf(await _rig.PlanAsync(Log)));

        async Task Reset()
        {
            foreach (var f in Directory.EnumerateFiles(_rig.Root))
            {
                File.SetAttributes(f, FileAttributes.Normal);
                File.Delete(f);
            }
            _rig.File(Log, 60_000);
            await _rig.AnalyzeAsync();
        }
    }

    [Fact]
    public async Task Open_app_or_open_file_keeps_the_whole_cache()
    {
        await Ready();
        using (File.OpenRead(_rig.PathOf(Cache + @"\sub\dois")))
            Assert.Equal(RemovalRefusal.InUse, ReasonOf(await _rig.PlanAsync(Cache)));

        var plan = await _rig.PlanAsync(Cache);
        Assert.Single(plan.Items);
        _rig.Computer = _rig.Computer with { Processes = [new RunningProcess("app", null)] };
        Assert.Equal(RemovalRefusal.OwnerRunning, ReasonOf(await _rig.PlanAsync(Cache)));
        // A aplicação abriu entre a revisão e a confirmação.
        var record = await _rig.ExecuteAsync(plan);
        Assert.All(record.Entries, e => Assert.Equal((EntryState.NotMoved, RemovalRefusal.OwnerRunning), (e.State, e.Reason)));
    }

    [Fact]
    public async Task App_that_opens_in_the_middle_of_a_folder_keeps_the_rest()
    {
        await Ready();
        var plan = await _rig.PlanAsync(Cache);
        Assert.True(plan.FileCount >= 2);
        _rig.ContextValidity = TimeSpan.Zero;
        _rig.OnMove = _ => _rig.Computer = _rig.Computer with { Processes = [new RunningProcess("app", null)] };

        var record = await _rig.ExecuteAsync(plan);

        Assert.Equal(EntryState.Moved, record.Entries[0].State);
        Assert.All(record.Entries.Skip(1), e => Assert.Equal((EntryState.NotMoved, RemovalRefusal.OwnerRunning), (e.State, e.Reason)));
        Assert.True(record.CanRestore);
    }

    [Fact]
    public async Task Throwaway_profile_leaves_only_while_no_browser_uses_it()
    {
        const string profile = @"Local\Temp\puppeteer_dev_chrome_profile-0PicF7";
        _rig.File(profile + @"\Default\Cache\data_1", 5000, age: 2);
        _rig.File(profile + @"\Default\Cache\data_2", 5000, age: 2, fill: 2);
        await _rig.AnalyzeAsync();
        Assert.Equal(Confidence.Moderate, _rig.Item(profile).Confidence);
        Assert.Equal([_rig.Item(profile)], SafeGroups.Of(_rig.Report.Items).Single(g => g.Kind == SafeGroupKind.ThrowawayProfiles).Items);
        var closed = _rig.Computer;
        var plan = await _rig.PlanAsync(profile);
        Assert.Equal(2, plan.FileCount);

        // O navegador abriu entre a revisão e a confirmação, ou abriu um que não deixa ler a pasta que usa.
        RunningProcess[] browsers = [new("msedge", null) { ArgumentsRead = true, DataDirectory = _rig.PathOf(profile) }, new("chrome", null)];
        foreach (var browser in browsers)
        {
            _rig.Computer = closed with { Processes = [browser] };
            Assert.Equal(RemovalRefusal.OwnerRunning, ReasonOf(await _rig.PlanAsync(profile)));
        }
        Assert.All((await _rig.ExecuteAsync(plan)).Entries, e => Assert.Equal((EntryState.NotMoved, RemovalRefusal.OwnerRunning), (e.State, e.Reason)));

        _rig.Computer = closed;
        Assert.All((await _rig.RemoveAsync(profile)).Entries, e => Assert.Equal(EntryState.Moved, e.State));
    }

    [Fact]
    public async Task Uninstalled_app_changes_the_rule_and_keeps_the_cache()
    {
        await Ready();
        _rig.Computer = _rig.Computer with { InstalledAppsComplete = false, InstalledApps = [] };
        Assert.Equal(RemovalRefusal.NothingToMove, ReasonOf(await _rig.PlanAsync(Cache)));
    }

    [Fact]
    public async Task Files_newer_than_the_analysis_stay_in_the_cache()
    {
        await Ready();
        var added = _rig.File(Cache + @"\novo", 10, age: 1);
        var plan = await _rig.PlanAsync(Cache);
        var item = Assert.Single(plan.Items);
        Assert.Equal(2, item.Files.Count);
        Assert.Contains(new KeptFile(added, RemovalRefusal.Changed), item.Kept);
        Assert.Contains(new KeptFile(_rig.PathOf(Cache + @"\estado.db"), RemovalRefusal.Protected), item.Kept);
        await _rig.ExecuteAsync(plan);
        Assert.True(File.Exists(added));
    }

    [Fact]
    public async Task Nothing_outside_the_analyzed_places_can_leave()
    {
        await Ready("cópias");
        var outside = _rig.Box.File(@"fora\x.log", 60_000);
        var item = _rig.Item(Log);
        // Um item adulterado: aponta para fora do local analisado.
        var forged = item with { Facts = item.Facts with { Path = outside } };
        var report = _rig.Report with { Items = [forged] };
        Assert.Equal(RemovalRefusal.OutOfScope, ReasonOf(await _rig.PlanAsync(report, forged)));
        // Item que não é da análise atual.
        Assert.Equal(RemovalRefusal.NotSelectable, ReasonOf(await _rig.PlanAsync(_rig.Report, forged)));
        Assert.True(File.Exists(outside));
    }

    [Fact]
    public async Task All_paths_of_the_same_data_leave_together()
    {
        var a = _rig.File("a.log", 1_200_000);
        _rig.Box.Hardlink(@"disco\b.log", a);
        await _rig.AnalyzeAsync();
        var item = Assert.Single(_rig.Report.Items, i => i.OtherPaths.Count == 1);
        var plan = await _rig.PlanAsync(Path.GetFileName(item.Path));
        Assert.Equal((2, 1_200_000L), (plan.FileCount, plan.Bytes));
        var record = await _rig.ExecuteAsync(plan);
        Assert.All(record.Entries, e => Assert.Equal(EntryState.Moved, e.State));
        Assert.Empty(Directory.EnumerateFiles(_rig.Root));
        await _rig.Recovery.RestoreAsync(record.Id);
        Assert.Equal(2, Directory.EnumerateFiles(_rig.Root).Count());
    }

    [Fact]
    public async Task Long_paths_and_read_only_files_leave_and_return()
    {
        var name = string.Join('\\', Enumerable.Repeat(new string('d', 60), 5)) + @"\longo, d'água.log";
        var path = _rig.File(name, 60_000);
        File.SetAttributes(path, FileAttributes.ReadOnly);
        await _rig.AnalyzeAsync();
        var record = await _rig.RemoveAsync(name);
        Assert.Equal(EntryState.Moved, Only(record).State);
        // A pasta de origem pode ter sumido: ela é recriada.
        Directory.Delete(_rig.PathOf(new string('d', 60)), recursive: true);
        Assert.Equal(EntryState.Restored, Only(await _rig.Recovery.RestoreAsync(record.Id)).State);
        Assert.Equal(FileAttributes.ReadOnly, File.GetAttributes(path) & FileAttributes.ReadOnly);
        File.SetAttributes(path, FileAttributes.Normal);
    }

    [Fact]
    public void Files_can_only_go_to_the_quarantine_or_back()
    {
        var path = _rig.File("a.txt");
        using var held = new FileHolder().Hold(path, HoldMode.Move).File!;
        Assert.Throws<InvalidOperationException>(() => held.MoveTo(_rig.PathOf("b.txt")));
        Assert.Throws<InvalidOperationException>(() => held.MoveTo(_rig.Box.PathOf(@".withk\quarantine\..\x")));
        Assert.True(File.Exists(path));
    }

    [Fact]
    public async Task Items_after_the_operation_no_longer_count()
    {
        await Ready();
        var report = _rig.Report.Without(new HashSet<string> { _rig.PathOf(CopyB), _rig.PathOf(Log) });
        Assert.DoesNotContain(report.Items, i => i.Category == ItemCategory.Duplicate);
        Assert.True(report.Summary.RecoverableBytes + report.Summary.LowBytes < _rig.Report.Summary.RecoverableBytes + _rig.Report.Summary.LowBytes);
        Assert.Equal(_rig.Report.Summary.FileCount, report.Summary.FileCount);
    }
}
