using System.Security.AccessControl;
using System.Security.Principal;
using WithK.Application.Abstractions;
using WithK.Application.Cleanup;
using WithK.Domain.Cleanup;
using WithK.Infrastructure.Cleanup;
using WithK.TestKit;

namespace WithK.Infrastructure.Tests.Cleanup;

/// <summary>Falhas raras em cada passo. Em todas, o que se informa é o que houve, e nenhum conteúdo se perde.</summary>
public sealed class RareFailureTests : RemovalTestBase
{
    private static readonly IOException NoSpace = new("sem espaço");

    [Fact]
    public async Task Approval_works_once()
    {
        await Ready();
        var approval = RemovalApproval.Grant(await _rig.PlanAsync(Log), true, _rig.Clock.UtcNow)!;
        Assert.True(approval.TryUse(_rig.Clock.UtcNow));
        await Assert.ThrowsAsync<InvalidOperationException>(() => _rig.ExecuteAsync(approval));
        Assert.True(File.Exists(_rig.PathOf(Log)));
    }

    [Fact]
    public async Task Operation_that_cannot_be_recorded_does_not_start()
    {
        await Ready();
        var plan = await _rig.PlanAsync(Log, CopyB);
        _rig.OnCreateLog = () => throw NoSpace;
        var record = await _rig.ExecuteAsync(plan);
        Assert.Equal(OperationStatus.Stopped, record.Status);
        Assert.All(record.Entries, e => Assert.Equal(EntryState.NotMoved, e.State));
        Assert.True(File.Exists(_rig.PathOf(Log)) && File.Exists(_rig.PathOf(CopyB)));
    }

    [Fact]
    public async Task End_that_was_not_recorded_is_checked_later()
    {
        await Ready();
        var plan = await _rig.PlanAsync(Log);
        _rig.OnStatus = () => throw NoSpace;
        Assert.Equal(OperationStatus.Stopped, (await _rig.ExecuteAsync(plan)).Status);
        // A conferência também pode não conseguir gravar: continua pendente.
        Assert.Single(await _rig.Recovery.ReconcileAsync());
        _rig.OnStatus = null;
        Assert.Equal(EntryState.Moved, Only(Assert.Single(await _rig.Recovery.ReconcileAsync())).State);
        Assert.Empty(await _rig.Recovery.ReconcileAsync());
    }

    [Fact]
    public async Task Result_that_was_not_recorded_stops_the_operation()
    {
        await Ready();
        var contents = _rig.Contents();
        var plan = await _rig.PlanAsync(Log, CopyB);
        _rig.OnWrite = e => { if (e.State == EntryState.Moved) throw NoSpace; };
        var record = await _rig.ExecuteAsync(plan);
        Assert.Equal(OperationStatus.Stopped, record.Status);
        Assert.Single(record.Entries, e => e.State == EntryState.Moved);
        Assert.Single(record.Entries, e => e.Reason == RemovalRefusal.NotReached);
        Assert.Equal(contents, _rig.Contents());
    }

    [Fact]
    public async Task Open_file_keeps_the_rest_of_the_folder()
    {
        await Ready();
        var plan = await _rig.PlanAsync(Cache);
        var first = plan.Items[0].Files[0].Path;
        OperationRecord record;
        using (File.OpenRead(first))
            record = await _rig.ExecuteAsync(plan);
        Assert.True(record.Entries.Count > 1);
        Assert.All(record.Entries, e => Assert.Equal((EntryState.NotMoved, RemovalRefusal.InUse), Outcome(e)));
    }

    [Fact]
    public async Task Quarantine_that_became_unsafe_after_the_review_is_not_used()
    {
        await Ready();
        var plan = await _rig.PlanAsync(Log);
        _rig.Box.Junction(@".withk\quarantine", _rig.Box.Dir("fora"));
        Assert.Equal((EntryState.NotMoved, RemovalRefusal.QuarantineUnsafe), Outcome(Only(await _rig.ExecuteAsync(plan))));
        Assert.Empty(Directory.EnumerateFileSystemEntries(_rig.Box.PathOf("fora")));
        // Com um arquivo no lugar da pasta, nada pode ser criado.
        Assert.Equal(RemovalRefusal.QuarantineUnsafe, ReasonOf(await _rig.PlanAsync(CopyB)));
    }

    [Fact]
    public async Task Cancelling_while_reading_moves_nothing()
    {
        await Ready();
        var plan = await _rig.PlanAsync(CopyB);
        using var cancel = new CancellationTokenSource();
        _rig.OnHash = _ => cancel.Cancel();
        var record = await _rig.ExecuteAsync(plan, ct: cancel.Token);
        Assert.Equal((EntryState.NotMoved, RemovalRefusal.NotReached), Outcome(Only(record)));
        Assert.Equal(OperationStatus.Cancelled, record.Status);
    }

    [Theory]
    [InlineData(false, RemovalRefusal.ReadError)]
    [InlineData(true, RemovalRefusal.AccessDenied)]
    public async Task Unreadable_file_stays(bool denied, RemovalRefusal reason)
    {
        await Ready();
        var plan = await _rig.PlanAsync(Log);
        _rig.OnHash = _ => throw (denied ? new UnauthorizedAccessException() : new IOException("setor defeituoso"));
        Assert.Equal((EntryState.NotMoved, reason), Outcome(Only(await _rig.ExecuteAsync(plan))));
        Assert.True(File.Exists(_rig.PathOf(Log)));
    }

    [Fact]
    public async Task File_that_ended_somewhere_else_stops_everything()
    {
        await Ready();
        var plan = await _rig.PlanAsync(Log, CopyB);
        _rig.AfterMove = r => r ?? RemovalRefusal.UnexpectedLocation;
        var record = await _rig.ExecuteAsync(plan);
        Assert.Equal(OperationStatus.Stopped, record.Status);
        Assert.Single(record.Entries, e => e.State == EntryState.Unconfirmed);
        Assert.Single(record.Entries, e => e.Reason == RemovalRefusal.NotReached);
    }

    [Fact]
    public async Task Copy_that_cannot_be_read_does_not_vouch_and_the_next_one_does()
    {
        foreach (var (name, age) in new[] { ("a", 500), ("b", 450), ("c", 420), ("d", 410) })
            _rig.File($@"cópias\{name} (1).log", 1_500_000, age, fill: 9);
        await _rig.AnalyzeAsync();
        var copies = _rig.Report.Items.Where(i => i.DuplicateGroup is not null).ToArray();
        var leaving = copies[..2];
        var plan = await _rig.PlanAsync(_rig.Report, leaving);
        Assert.Equal(2, plan.FileCount);
        var staying = copies[2..].Select(c => c.Path).ToList();
        // Uma não abre, a outra não é lida: ninguém garante a cópia.
        _rig.OnHash = p => { if (p == staying[1]) throw NoSpace; };
        using (new FileStream(staying[0], FileMode.Open, FileAccess.ReadWrite, FileShare.None))
            Assert.All((await _rig.ExecuteAsync(plan)).Entries, e => Assert.Equal((EntryState.NotMoved, RemovalRefusal.NoCopyLeft), Outcome(e)));
        // A segunda cópia responde: as duas do grupo saem com a mesma garantia.
        _rig.OnHash = p => { if (p == staying[0]) throw NoSpace; };
        Assert.All((await _rig.ExecuteAsync(await _rig.PlanAsync(_rig.Report, leaving))).Entries, e => Assert.Equal(EntryState.Moved, e.State));
    }

    [Fact]
    public async Task Return_reports_each_failure_and_keeps_the_file()
    {
        await Ready();
        var contents = _rig.Contents();
        var record = await _rig.RemoveAsync(Log);
        var stored = Only(record).Quarantine!;

        async Task<OperationEntry> Return() => Only(await _rig.Recovery.RestoreAsync(record.Id));

        using (File.OpenRead(stored))
            Assert.Equal((EntryState.Moved, RemovalRefusal.InUse), Outcome(await Return()));
        _rig.OnHash = _ => throw NoSpace;
        Assert.Equal((EntryState.Moved, RemovalRefusal.ReadError), Outcome(await Return()));
        _rig.OnHash = null;
        _rig.OnWrite = e => { if (e.State == EntryState.Restoring) throw NoSpace; };
        Assert.Equal((EntryState.Moved, RemovalRefusal.JournalFailed), Outcome(await Return()));
        _rig.OnWrite = null;
        using (var cancel = new CancellationTokenSource())
        {
            _rig.OnHash = _ => cancel.Cancel();
            Assert.Equal(EntryState.Moved, Only(await _rig.Recovery.RestoreAsync(record.Id, cancellationToken: cancel.Token)).State);
            _rig.OnHash = null;
            Assert.Equal(EntryState.Moved, Only(await _rig.Recovery.RestoreAsync(record.Id, cancellationToken: cancel.Token)).State);
        }
        Assert.Equal(contents, _rig.Contents());
        Assert.True(File.Exists(stored));
        Assert.Equal(EntryState.Restored, (await Return()).State);
        Assert.Equal(contents, _rig.Contents());
    }

    [Fact]
    public async Task Return_that_was_not_recorded_stops_the_rest_and_is_found_later()
    {
        await Ready();
        await _rig.RemoveAsync(Log);
        _rig.Clock.Advance(TimeSpan.FromMinutes(1));
        await _rig.RemoveAsync(CopyB);
        var items = (await _rig.Catalog.LoadAsync()).Items;
        _rig.OnWrite = e => { if (e.State == EntryState.Restored) throw NoSpace; };
        var results = await _rig.Recovery.RestoreItemsAsync(items);
        Assert.Single(results, e => e.State == EntryState.Restored);
        Assert.Single(results, e => e.Reason == RemovalRefusal.NotReached);
        _rig.OnWrite = null;
        // O que voltou sem registro é encontrado na abertura; o outro ainda pode voltar.
        await _rig.Recovery.ReconcileAsync();
        Assert.Single((await _rig.Catalog.LoadAsync()).Items);
    }

    [Fact]
    public async Task Item_whose_record_is_unreadable_is_not_touched()
    {
        await Ready();
        var record = await _rig.RemoveAsync(Log);
        var items = (await _rig.Catalog.LoadAsync()).Items;
        await File.WriteAllTextAsync(Path.Join(_rig.Box.PathOf(@"dados\data\operations"), record.Id + ".jsonl"), "lixo");
        Assert.Equal(RemovalRefusal.JournalFailed, Assert.Single(await _rig.Recovery.RestoreItemsAsync(items)).Reason);
        await Assert.ThrowsAsync<InvalidOperationException>(() => _rig.Recovery.RestoreAsync(record.Id));
        var plan = await _rig.Purger.PlanAsync(items);
        Assert.Equal(RemovalRefusal.JournalFailed, Assert.Single((await _rig.PurgeAsync(plan)).Entries).Reason);
        Assert.True(File.Exists(Only(record).Quarantine));
    }

    [Fact]
    public async Task Record_rebuilt_in_two_attempts_covers_every_file()
    {
        await Ready();
        var record = await _rig.RemoveAsync(Log, CopyB, Cache);
        var journal = Path.Join(_rig.Box.PathOf(@"dados\data\operations"), record.Id + ".jsonl");
        // O registro se perdeu e a primeira reconstrução parou no meio: sobra só o arquivo temporário.
        File.WriteAllLines(journal + ".tmp", File.ReadLines(journal).Take(2));
        File.Delete(journal);
        var items = (await _rig.Catalog.LoadAsync()).Items;
        var moved = record.Entries.Count(e => e.State == EntryState.Moved);
        Assert.Equal(moved, items.Sum(i => i.Entries.Count));

        Assert.All(await _rig.Recovery.RestoreItemsAsync(items), e => Assert.Equal(EntryState.Restored, e.State));
        Assert.Equal(moved, _rig.Journal.Load(record.Id)!.Entries.Count);
        Assert.False(File.Exists(journal + ".tmp"));
    }

    [Fact]
    public async Task Other_names_are_tried_until_a_free_one()
    {
        await Ready();
        await _rig.RemoveAsync(Log);
        foreach (var name in new[] { "velho.log", "velho (restaurado).log", "velho (restaurado 2).log" })
            _rig.File(name, 10, 1);
        var back = Assert.Single(await _rig.Recovery.RestoreItemsAsync((await _rig.Catalog.LoadAsync()).Items, rename: true));
        Assert.Equal((EntryState.Restored, _rig.PathOf("velho (restaurado 3).log")), (back.State, back.RestoredTo));
    }

    [Fact]
    public async Task Interrupted_file_found_nowhere_is_not_guessed()
    {
        await Ready();
        var plan = await _rig.PlanAsync(Log);
        _rig.OnMove = _ => throw new CrashException();
        await Assert.ThrowsAsync<CrashException>(() => _rig.ExecuteAsync(plan));
        _rig.OnMove = null;
        File.Move(_rig.PathOf(Log), _rig.Box.PathOf("sumiu.log"));
        Assert.Equal(EntryState.Unconfirmed, Only(Assert.Single(await _rig.Recovery.ReconcileAsync())).State);
    }

    [Fact]
    public async Task Copy_that_changed_after_the_review_keeps_the_one_in_the_quarantine()
    {
        await Ready();
        await _rig.RemoveAsync(CopyB);
        var plan = await _rig.PurgePlanAsync();
        Assert.Equal(CopyCheck.Confirmed, plan.Items[0].Copy);
        // Cancelar enquanto a cópia é lida também não apaga.
        using (var cancel = new CancellationTokenSource())
        {
            _rig.OnHash = _ => cancel.Cancel();
            Assert.Equal(RemovalRefusal.NotReached, Assert.Single((await _rig.PurgeAsync(plan, ct: cancel.Token)).Entries).Reason);
        }
        plan = await _rig.PurgePlanWithoutHooksAsync();
        _rig.OnHash = _ => throw NoSpace;
        Assert.Equal(RemovalRefusal.NoCopyLeft, Assert.Single((await _rig.PurgeAsync(plan)).Entries).Reason);
        Assert.True(File.Exists(plan.Items[0].Files[0].Entry.Quarantine));
    }

    [Fact]
    public async Task Folder_without_permission_is_refused_without_an_error()
    {
        await Ready();
        var record = await _rig.RemoveAsync(Log);
        var own = Path.GetDirectoryName(Path.GetDirectoryName(Only(record).Quarantine))!;
        var root = Path.GetPathRoot(_rig.Root)!;
        using (Deny(own, FileSystemRights.ListDirectory))
        {
            Assert.Null(_rig.Store.List(root));
            _rig.Store.RemoveIfEmpty(root, record.Id);
        }
        using (Deny(Path.GetDirectoryName(Only(record).Quarantine)!, FileSystemRights.ListDirectory))
        {
            Assert.Null(_rig.Store.List(root));
            _rig.Store.RemoveIfEmpty(root, record.Id);
        }
        Assert.True(File.Exists(Only(record).Quarantine));
        Assert.Empty(_rig.Store.ReadManifest(root, "20200101-000000-nada"));

        var closed = _rig.Box.Dir(@"disco\fechada");
        using (Deny(closed, FileSystemRights.CreateDirectories))
            Assert.False(_rig.Store.PrepareReturn(Path.Join(closed, "nova")));
        var free = Enumerable.Range('D', 23).Select(c => $@"{(char)c}:\").First(d => !Directory.Exists(d));
        Assert.False(_rig.Store.PrepareReturn(free + "pasta"));
        // A quarentena de verdade só é localizada, nunca criada, por este teste.
        Assert.False(new QuarantineStore().IsOwn(_rig.PathOf(Log), record.Id));
    }

    private static Restore Deny(string directory, FileSystemRights rights)
    {
        using var me = WindowsIdentity.GetCurrent();
        var info = new DirectoryInfo(directory);
        var rule = new FileSystemAccessRule(me.User!, rights, AccessControlType.Deny);
        var security = info.GetAccessControl(AccessControlSections.Access);
        security.AddAccessRule(rule);
        info.SetAccessControl(security);
        return new Restore(() =>
        {
            security.RemoveAccessRuleSpecific(rule);
            info.SetAccessControl(security);
        });
    }

    private sealed class Restore(Action undo) : IDisposable
    {
        public void Dispose() => undo();
    }
}
