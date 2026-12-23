using System.Diagnostics;
using System.Text.Json;
using WithK.Domain.Cleanup;
using WithK.Domain.Files;
using WithK.Infrastructure.Cleanup;
using Xunit.Abstractions;

namespace WithK.Infrastructure.Tests.Cleanup;

public sealed class QuarantineCatalogTests(ITestOutputHelper output) : RemovalTestBase
{
    private string JournalFolder => _rig.Box.PathOf(@"dados\data\operations");

    private void LoseJournals()
    {
        foreach (var file in Directory.GetFiles(JournalFolder, "*.jsonl"))
            File.Delete(file);
    }

    [Fact]
    public async Task Items_of_every_operation_are_listed_from_the_newest()
    {
        await Ready();
        await _rig.RemoveAsync(Log);
        _rig.Clock.Advance(TimeSpan.FromMinutes(5));
        await _rig.AnalyzeAsync();
        await _rig.RemoveAsync(CopyB, Cache);
        var contents = await _rig.Catalog.LoadAsync();
        Assert.Equal(2, contents.Operations.Count);
        Assert.Equal(new[] { CopyB, Cache }.Select(_rig.PathOf).Order().Append(_rig.PathOf(Log)), [.. contents.Items.Take(2).Select(i => i.Path).Order(), contents.Items[2].Path]);
        Assert.Equal(60_000 + 1_500_000 + 5000, contents.Bytes);
        Assert.Equal((0, 0), (contents.UnknownFiles, contents.MissingFiles));
    }

    [Fact]
    public async Task Vanished_file_is_told_and_unknown_file_is_only_counted()
    {
        await Ready();
        var record = await _rig.RemoveAsync(Log, CopyB);
        File.Delete(record.Entries[0].Quarantine!);
        await File.WriteAllBytesAsync(Path.Join(Path.GetDirectoryName(record.Entries[1].Quarantine), "000099.withk"), new byte[77]);
        var contents = await _rig.Catalog.LoadAsync();
        Assert.Equal((1, 1, 1, 77L), (contents.Items.Count, contents.MissingFiles, contents.UnknownFiles, contents.UnknownBytes));
    }

    [Fact]
    public async Task Disconnected_drive_is_not_a_loss()
    {
        await Ready();
        await _rig.RemoveAsync(Log);
        Directory.Move(_rig.Box.PathOf(".withk"), _rig.Box.PathOf("guardada"));
        await File.WriteAllTextAsync(_rig.Box.PathOf(".withk"), "arquivo no lugar da pasta");
        var contents = await _rig.Catalog.LoadAsync();
        Assert.Equal((0, 0, 1), (contents.Items.Count, contents.MissingFiles, contents.Unavailable.Count));
    }

    [Fact]
    public async Task Without_the_record_the_manifest_is_enough_to_return()
    {
        await Ready();
        var before = _rig.Contents();
        var record = await _rig.RemoveAsync(Log, Cache);
        LoseJournals();
        var contents = await _rig.Catalog.LoadAsync();
        Assert.Equal((2, record.Id, 0), (contents.Items.Count, Assert.Single(contents.Operations).Id, contents.UnknownFiles));
        Assert.Empty(Directory.GetFiles(JournalFolder, "*.jsonl")); // listar não grava nada
        Assert.All(await _rig.Recovery.RestoreItemsAsync(contents.Items), e => Assert.Equal(EntryState.Restored, e.State));
        Assert.Equal(before, _rig.Contents());
        Assert.True(File.Exists(_rig.PathOf(Log)));
        Assert.False(_rig.Journal.Load(record.Id)!.CanRestore); // e a devolução ficou registrada
    }

    [Fact]
    public async Task Forged_manifest_never_reaches_protected_folders()
    {
        await Ready();
        var entry = Only(await _rig.RemoveAsync(Log));
        LoseJournals();
        var windows = _rig.Box.Dir(@"disco\Windows");
        _rig.Computer = _rig.Computer with { Folders = _rig.Computer.Folders with { Windows = windows } };
        var manifest = Path.Join(Path.GetDirectoryName(entry.Quarantine), "manifest.jsonl");
        foreach (var target in new[] { Path.Join(windows, "plantado.dll"), Path.Join(_rig.Quarantine, "x.log"), @"Q:\outro volume.log" })
        {
            await File.WriteAllTextAsync(manifest, JsonSerializer.Serialize(entry with { Source = target, Item = target, State = EntryState.Moving }, DurableLines.Options) + "\n");
            LoseJournals();
            var item = Assert.Single((await _rig.Catalog.LoadAsync()).Items);
            Assert.Equal(RemovalRefusal.Protected, Assert.Single(await _rig.Recovery.RestoreItemsAsync([item], rename: true)).Reason);
            Assert.False(File.Exists(target));
        }
        // Caminho impossível: nem aparece como item.
        await File.WriteAllTextAsync(manifest, JsonSerializer.Serialize(entry with { Source = @"C:\a\..\b" }, DurableLines.Options) + "\n");
        LoseJournals();
        Assert.Equal((0, 1), ((await _rig.Catalog.LoadAsync()).Items.Count, (await _rig.Catalog.LoadAsync()).UnknownFiles));
        Assert.True(File.Exists(entry.Quarantine));
    }

    [Fact]
    public async Task Occupied_name_is_kept_and_the_file_can_return_beside_it()
    {
        await Ready();
        await _rig.RemoveAsync(Log);
        await File.WriteAllTextAsync(_rig.PathOf(Log), "novo");
        await File.WriteAllTextAsync(_rig.PathOf("velho (restaurado).log"), "outro");
        var items = (await _rig.Catalog.LoadAsync()).Items;
        Assert.Equal((EntryState.Moved, RemovalRefusal.DestinationExists), Outcome(Assert.Single(await _rig.Recovery.RestoreItemsAsync(items))));
        var back = Assert.Single(await _rig.Recovery.RestoreItemsAsync(items, rename: true));
        Assert.Equal((EntryState.Restored, _rig.PathOf("velho (restaurado 2).log")), (back.State, back.RestoredTo));
        Assert.Equal(60_000, new FileInfo(back.RestoredTo!).Length);
        Assert.Equal(("novo", "outro"), (await File.ReadAllTextAsync(_rig.PathOf(Log)), await File.ReadAllTextAsync(_rig.PathOf("velho (restaurado).log"))));
    }

    [Fact]
    public async Task Interruption_while_returning_with_another_name_is_found()
    {
        await Ready();
        await _rig.RemoveAsync(Log);
        await File.WriteAllTextAsync(_rig.PathOf(Log), "novo");
        var items = (await _rig.Catalog.LoadAsync()).Items;
        _rig.OnWrite = e => { if (e.State == EntryState.Restored) throw new CrashException(); };
        await Assert.ThrowsAsync<CrashException>(() => _rig.Recovery.RestoreItemsAsync(items, rename: true));
        _rig.OnWrite = null;
        var entry = Only(Assert.Single(await _rig.Recovery.ReconcileAsync()));
        Assert.Equal((EntryState.Restored, true), (entry.State, File.Exists(entry.RestoredTo)));
    }

    [Fact]
    [Trait("Category", "Timing")]
    public async Task Hundred_thousand_files_in_fifty_operations_open_quickly()
    {
        const int Operations = 50, Files = 2000;
        Directory.CreateDirectory(JournalFolder);
        var stamp = new FileStamp(0, _rig.Clock.UtcNow, _rig.Clock.UtcNow);
        var root = Path.GetPathRoot(_rig.Root)!;
        var json = new JsonSerializerOptions(DurableLines.Options) { IgnoreReadOnlyProperties = false }; // os tipos anônimos só têm leitura
        Parallel.For(0, Operations, new ParallelOptions { MaxDegreeOfParallelism = 4 }, o =>
        {
            var id = $"20261201-10{o:D2}00-abc{o:D3}";
            string[] paths;
            using (var folder = _rig.Store.Create(root, id))
                paths = [.. Enumerable.Range(1, Files).Select(folder.PathFor)];
            using var journal = new StreamWriter(Path.Join(JournalFolder, id + ".jsonl"));
            journal.WriteLine(JsonSerializer.Serialize(new { Version = 1, StartedUtc = _rig.Clock.UtcNow.AddMinutes(-o) }, json));
            for (var i = 0; i < Files; i++)
            {
                using (new FileStream(paths[i], FileMode.CreateNew, FileAccess.Write, FileShare.None, 1))
                {
                }
                var source = $@"C:\Users\alguem\AppData\Local\Aplicativo\Cache\pasta {i % 20}\arquivo-{i:D6}.bin";
                var entry = new OperationEntry(i + 1, $@"C:\Users\alguem\AppData\Local\Aplicativo\Cache\{i % 200}", source, paths[i], new string('a', 64), stamp, EntryState.Moving, Copies: []);
                journal.WriteLine(JsonSerializer.Serialize(new { AtUtc = _rig.Clock.UtcNow, Entry = entry }, json));
                journal.WriteLine(JsonSerializer.Serialize(new { AtUtc = _rig.Clock.UtcNow, Entry = entry with { State = EntryState.Moved } }, json));
            }
            journal.WriteLine(JsonSerializer.Serialize(new { AtUtc = _rig.Clock.UtcNow, Status = OperationStatus.Completed }, json));
        });

        var best = TimeSpan.MaxValue;
        for (var i = 0; i < 3; i++)
        {
            var watch = Stopwatch.StartNew();
            var contents = await _rig.Catalog.LoadAsync();
            best = watch.Elapsed < best ? watch.Elapsed : best;
            Assert.Equal((Operations * 200, 0, 0), (contents.Items.Count, contents.UnknownFiles, contents.MissingFiles));
        }
        output.WriteLine($"TEMPO abrir {best.TotalSeconds:0.00} s");
        Assert.True(best < TimeSpan.FromSeconds(2), $"{best}");
    }
}
