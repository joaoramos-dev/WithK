using WithK.Application.Abstractions;
using WithK.Application.Cleanup;
using WithK.Domain.Cleanup;
using WithK.Infrastructure.Cleanup;
using WithK.TestKit;

namespace WithK.Infrastructure.Tests.Cleanup;

/// <summary>Exclusão de verdade, com arquivos fictícios. Só o que está no plano pode sumir.</summary>
public sealed class PurgeTests : RemovalTestBase
{
    private static OperationEntry Only(PurgeResult result) => Assert.Single(result.Entries);

    private async Task<OperationEntry> Quarantined(string item)
    {
        await Ready();
        return Only(await _rig.RemoveAsync(item));
    }

    [Fact]
    public async Task Everything_chosen_goes_and_nothing_else()
    {
        await Ready();
        var record = await _rig.RemoveAsync(Log, CopyB, Cache);
        var outside = Directory.GetFiles(_rig.Root, "*", SearchOption.AllDirectories).Order().ToList();
        var plan = await _rig.PurgePlanAsync();
        Assert.Equal((3, 4, CopyCheck.Confirmed), (plan.Items.Count, plan.FileCount, plan.Items.Single(i => i.Item.Path == _rig.PathOf(CopyB)).Copy));
        Assert.False(plan.HasLastCopies);
        Assert.All(record.Entries, e => Assert.True(File.Exists(e.Quarantine))); // a revisão não apaga nada

        var result = await _rig.PurgeAsync(plan);
        Assert.All(result.Entries, e => Assert.Equal((EntryState.Deleted, null), Outcome(e)));
        Assert.All(record.Entries, e => Assert.False(File.Exists(e.Quarantine)));
        Assert.Equal(outside, Directory.GetFiles(_rig.Root, "*", SearchOption.AllDirectories).Order());
        // A pasta da operação sai, a quarentena fica, e o histórico continua contando o que houve.
        Assert.Empty(Directory.EnumerateDirectories(Directory.GetDirectories(_rig.Quarantine).Single()));
        Assert.All(_rig.Journal.Load(record.Id)!.Entries, e => Assert.Equal(EntryState.Deleted, e.State));
        var contents = await _rig.Catalog.LoadAsync();
        Assert.Equal((0, 1, 0, 0L), (contents.Items.Count, contents.Operations.Count, contents.MissingFiles, contents.Bytes));
        Assert.False(contents.Operations[0].CanRestore);
    }

    [Fact]
    public async Task Only_the_chosen_item_goes()
    {
        await Ready();
        await _rig.RemoveAsync(Log, Cache);
        var items = (await _rig.Catalog.LoadAsync()).Items;
        var plan = await _rig.Purger.PlanAsync([items.Single(i => i.Path == _rig.PathOf(Log))]);
        Assert.Equal(EntryState.Deleted, Only(await _rig.PurgeAsync(plan)).State);
        var left = Assert.Single((await _rig.Catalog.LoadAsync()).Items);
        Assert.Equal((_rig.PathOf(Cache), 2, true), (left.Path, left.Entries.Count, left.IsFolder));
        // O que ficou ainda pode voltar.
        Assert.All(await _rig.Recovery.RestoreItemsAsync([left]), e => Assert.Equal(EntryState.Restored, e.State));
    }

    [Fact]
    public async Task Read_only_files_go_too()
    {
        var entry = await Quarantined(Log);
        File.SetAttributes(entry.Quarantine!, FileAttributes.ReadOnly);
        Assert.Equal(EntryState.Deleted, Only(await _rig.PurgeAsync(await _rig.PurgePlanAsync())).State);
        Assert.False(File.Exists(entry.Quarantine));
    }

    [Fact]
    public async Task File_open_elsewhere_stays()
    {
        var entry = await Quarantined(Log);
        var plan = await _rig.PurgePlanAsync();
        using (File.Open(entry.Quarantine!, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
        {
            Assert.Equal((EntryState.Moved, RemovalRefusal.InUse), Outcome(Only(await _rig.PurgeAsync(plan))));
            Assert.Equal(RemovalRefusal.InUse, Assert.Single((await _rig.PurgePlanAsync()).Refused).Reason);
        }
        Assert.True(File.Exists(entry.Quarantine));
        Assert.Equal(EntryState.Deleted, Only(await _rig.PurgeAsync(await _rig.PurgePlanAsync())).State);
    }

    [Fact]
    public async Task File_swapped_after_the_review_stays()
    {
        var entry = await Quarantined(Log);
        var plan = await _rig.PurgePlanAsync();
        var info = new FileInfo(entry.Quarantine!);
        var (created, written) = (info.CreationTimeUtc, info.LastWriteTimeUtc);
        File.Move(entry.Quarantine!, entry.Quarantine + ".x");
        await File.WriteAllBytesAsync(entry.Quarantine!, new byte[60_000]);
        File.SetCreationTimeUtc(entry.Quarantine!, created);
        File.SetLastWriteTimeUtc(entry.Quarantine!, written);
        Assert.Equal((EntryState.Moved, RemovalRefusal.Changed), Outcome(Only(await _rig.PurgeAsync(plan))));
        Assert.True(File.Exists(entry.Quarantine));
        Assert.True(File.Exists(entry.Quarantine + ".x"));
    }

    [Fact]
    public async Task Folder_swapped_for_a_link_is_never_followed()
    {
        var entry = await Quarantined(Log);
        var plan = await _rig.PurgePlanAsync();
        var folder = Path.GetDirectoryName(entry.Quarantine)!;
        var victim = _rig.Box.Dir("fora");
        Directory.Move(folder, _rig.Box.PathOf("guardada"));
        File.Copy(Path.Join(_rig.Box.PathOf("guardada"), Path.GetFileName(entry.Quarantine)), Path.Join(victim, Path.GetFileName(entry.Quarantine)));
        _rig.Box.Junction(Path.GetRelativePath(_rig.Box.Root, folder), victim);
        Assert.Equal((EntryState.Moved, RemovalRefusal.Link), Outcome(Only(await _rig.PurgeAsync(plan))));
        Assert.Single(Directory.GetFiles(victim));
        Assert.Empty((await _rig.Catalog.LoadAsync()).Items);
    }

    [Fact]
    public async Task Validated_file_cannot_be_swapped_before_it_goes()
    {
        var entry = await Quarantined(Log);
        var plan = await _rig.PurgePlanAsync();
        var attempts = 0;
        _rig.OnDelete = path =>
        {
            Assert.Throws<IOException>(() => File.Move(path, path + "2"));
            Assert.Throws<IOException>(() => File.WriteAllText(path, "x"));
            Assert.ThrowsAny<Exception>(() => Directory.Move(Path.GetDirectoryName(path)!, _rig.Box.PathOf("outra")));
            attempts++;
        };
        Assert.Equal(EntryState.Deleted, Only(await _rig.PurgeAsync(plan)).State);
        Assert.Equal(1, attempts);
        Assert.False(File.Exists(entry.Quarantine));
    }

    [Fact]
    public async Task Other_name_of_the_same_file_is_told_and_survives()
    {
        var entry = await Quarantined(Log);
        var other = _rig.Box.Hardlink(@"disco\outro nome.log", entry.Quarantine!);
        var plan = await _rig.PurgePlanAsync();
        Assert.True(Assert.Single(plan.Items).HasOtherLinks);
        Assert.Equal(EntryState.Deleted, Only(await _rig.PurgeAsync(plan)).State);
        Assert.Equal(60_000, new FileInfo(other).Length);
    }

    [Fact]
    public async Task Files_outside_the_quarantine_are_never_deleted()
    {
        await Ready();
        var path = _rig.PathOf(Log);
        using (var held = new FileHolder().Hold(path, HoldMode.Move).File!)
            Assert.Throws<InvalidOperationException>(() => held.Delete());
        Assert.True(File.Exists(path));

        // Registro adulterado que aponta para um arquivo do usuário, ou para a quarentena de outra operação.
        var record = await _rig.RemoveAsync(CopyB);
        var item = Assert.Single((await _rig.Catalog.LoadAsync()).Items);
        foreach (var forged in new[] { path, Path.Join(_rig.Quarantine, @"S-1-5-32\" + record.Id + @"\000001.withk"), Path.GetDirectoryName(item.Entries[0].Quarantine) + @"\..\x\000001.withk" })
        {
            var plan = await _rig.Purger.PlanAsync([item with { Entries = [item.Entries[0] with { Quarantine = forged }] }]);
            Assert.Equal(RemovalRefusal.QuarantineUnsafe, Assert.Single(plan.Refused).Reason);
        }
        Assert.True(File.Exists(path));
    }

    [Fact]
    public async Task Last_copy_is_noticed_even_with_the_same_size_and_dates()
    {
        await Quarantined(CopyB);
        var kept = _rig.PathOf(CopyA);
        var confirmed = await _rig.PurgePlanAsync();
        Assert.Equal(CopyCheck.Confirmed, Assert.Single(confirmed.Items).Copy);

        var written = File.GetLastWriteTimeUtc(kept);
        using (var stream = File.OpenWrite(kept))
            stream.WriteByte(9);
        File.SetLastWriteTimeUtc(kept, written);
        // Mudou depois da revisão: nada é apagado. Uma revisão nova avisa.
        Assert.Equal((EntryState.Moved, RemovalRefusal.NoCopyLeft), Outcome(Only(await _rig.PurgeAsync(confirmed))));
        var plan = await _rig.PurgePlanAsync();
        Assert.Equal(CopyCheck.Missing, Assert.Single(plan.Items).Copy);
        Assert.Null(PurgeApproval.Grant(plan, permanentAccepted: true, lastCopiesAccepted: false, _rig.Clock.UtcNow));
        Assert.Equal(EntryState.Deleted, Only(await _rig.PurgeAsync(plan)).State);
    }

    [Fact]
    public async Task Kept_copy_cannot_disappear_while_the_other_is_deleted()
    {
        await Quarantined(CopyB);
        var seen = false;
        _rig.OnDelete = _ =>
        {
            Assert.Throws<IOException>(() => File.Delete(_rig.PathOf(CopyA)));
            seen = true;
        };
        Assert.Equal(EntryState.Deleted, Only(await _rig.PurgeAsync(await _rig.PurgePlanAsync())).State);
        Assert.True(seen && File.Exists(_rig.PathOf(CopyA)));
    }

    [Fact]
    public async Task Old_records_are_read_and_say_that_copies_are_unknown()
    {
        var entry = await Quarantined(CopyB);
        // Registro como a versão anterior gravava.
        var journal = Directory.GetFiles(_rig.Box.PathOf(@"dados\data\operations"), "*.jsonl").Single();
        var text = await File.ReadAllTextAsync(journal);
        var start = text.IndexOf(",\"Copies\":", StringComparison.Ordinal);
        Assert.True(start > 0);
        await File.WriteAllTextAsync(journal, System.Text.RegularExpressions.Regex.Replace(text, ",\"Copies\":\\[[^\\]]*\\]", ""));
        var plan = await _rig.PurgePlanAsync();
        Assert.Equal((CopyCheck.Unknown, true), (Assert.Single(plan.Items).Copy, plan.HasLastCopies));
        Assert.True(File.Exists(entry.Quarantine));
    }

    [Theory]
    [InlineData(EntryState.Deleting, false)] // antes de gravar a intenção
    [InlineData(null, false)] // com a intenção gravada, antes de apagar
    [InlineData(EntryState.Deleted, true)] // depois de apagar, antes de gravar o resultado
    public async Task Interruption_is_told_as_it_happened_and_never_resumed(EntryState? at, bool gone)
    {
        var entry = await Quarantined(Log);
        var plan = await _rig.PurgePlanAsync();
        if (at is null)
            _rig.OnDelete = _ => throw new CrashException();
        else
            _rig.OnWrite = e => { if (e.State == at) throw new CrashException(); };
        await Assert.ThrowsAsync<CrashException>(() => _rig.PurgeAsync(plan));
        (_rig.OnDelete, _rig.OnWrite) = (null, null);
        var found = await _rig.Recovery.ReconcileAsync();
        if (at == EntryState.Deleting)
            Assert.Empty(found);
        else
            Assert.Equal(gone ? EntryState.Deleted : EntryState.Moved, Only(Assert.Single(found)).State);
        Assert.Equal(!gone, File.Exists(entry.Quarantine));
        Assert.Equal(gone ? 0 : 1, (await _rig.Catalog.LoadAsync()).Items.Count);
    }

    [Fact]
    public async Task Without_a_journal_nothing_is_deleted()
    {
        await Ready();
        var record = await _rig.RemoveAsync(Log, CopyB);
        var plan = await _rig.PurgePlanAsync();
        _rig.OnWrite = _ => throw new IOException("sem espaço");
        var result = await _rig.PurgeAsync(plan);
        Assert.True(result.Stopped);
        Assert.Equal([RemovalRefusal.JournalFailed, RemovalRefusal.NotReached], result.Entries.Select(e => e.Reason!.Value));
        Assert.All(record.Entries, e => Assert.True(File.Exists(e.Quarantine)));
    }

    [Fact]
    public async Task Cancelling_stops_between_files()
    {
        await Ready();
        await _rig.RemoveAsync(Log, CopyB, Cache);
        using var cancel = new CancellationTokenSource();
        var result = await _rig.PurgeAsync(await _rig.PurgePlanAsync(), new SyncProgress<OperationProgress>(p => { if (p.Done == 1) cancel.Cancel(); }), cancel.Token);
        Assert.Equal(1, result.Entries.Count(e => e.State == EntryState.Deleted));
        Assert.Equal(3, result.Entries.Count(e => e.Reason == RemovalRefusal.NotReached && File.Exists(e.Quarantine)));
    }

    [Fact]
    public async Task Approval_is_spent_and_operations_never_overlap()
    {
        await Quarantined(Log);
        var approval = PurgeApproval.Grant(await _rig.PurgePlanAsync(), true, false, _rig.Clock.UtcNow)!;
        using (_rig.Journal.TryLock())
            await Assert.ThrowsAsync<InvalidOperationException>(() => _rig.Purger.ExecuteAsync(approval));
        Assert.Equal(EntryState.Deleted, Only(await _rig.Purger.ExecuteAsync(approval)).State);
        await Assert.ThrowsAsync<InvalidOperationException>(() => _rig.Purger.ExecuteAsync(approval));
    }

    /// <summary>A pasta da operação só sai se dentro dela só resta o manifesto.</summary>
    [Fact]
    public async Task Unknown_file_in_the_folder_stays()
    {
        var entry = await Quarantined(Log);
        var folder = Path.GetDirectoryName(entry.Quarantine)!;
        var stranger = Path.Join(folder, "anotação.txt");
        await File.WriteAllTextAsync(stranger, "não é do WithK");
        Assert.Equal(EntryState.Deleted, Only(await _rig.PurgeAsync(await _rig.PurgePlanAsync())).State);
        Assert.True(File.Exists(stranger));
        Assert.Equal((0, 1), ((await _rig.Catalog.LoadAsync()).Items.Count, (await _rig.Catalog.LoadAsync()).UnknownFiles));
    }
}
