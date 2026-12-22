using System.Security.AccessControl;
using System.Security.Principal;
using WithK.Application.Abstractions;
using WithK.Application.Cleanup;
using WithK.Domain.Classification;
using WithK.Domain.Cleanup;
using WithK.Domain.Protection;
using WithK.Infrastructure.Cleanup;
using WithK.TestKit;

namespace WithK.Infrastructure.Tests.Cleanup;

/// <summary>Falhas parciais, interrupções e cancelamento.</summary>
public sealed class RemovalFailureTests : RemovalTestBase
{
    [Fact]
    public async Task One_failure_does_not_stop_the_others()
    {
        await Ready();
        var plan = await _rig.PlanAsync(Log, CopyB, Cache);
        OperationRecord record;
        using (File.OpenRead(_rig.PathOf(Log)))
            record = await _rig.ExecuteAsync(plan);
        Assert.Equal(OperationStatus.Completed, record.Status);
        Assert.Equal(RemovalRefusal.InUse, Assert.Single(record.Entries, e => e.State == EntryState.NotMoved).Reason);
        Assert.Equal(3, record.Entries.Count(e => e.State == EntryState.Moved));
    }

    [Fact]
    public async Task File_without_permission_is_reported_and_stays()
    {
        await Ready();
        var plan = await _rig.PlanAsync(Log);
        var info = new FileInfo(_rig.PathOf(Log));
        var open = info.GetAccessControl();
        using var me = WindowsIdentity.GetCurrent();
        var denied = info.GetAccessControl();
        denied.AddAccessRule(new FileSystemAccessRule(me.User!, FileSystemRights.ReadData, AccessControlType.Deny));
        info.SetAccessControl(denied);
        try
        {
            Assert.Equal((EntryState.NotMoved, RemovalRefusal.AccessDenied), Outcome(Only(await _rig.ExecuteAsync(plan))));
        }
        finally
        {
            denied.RemoveAccessRuleAll(new FileSystemAccessRule(me.User!, FileSystemRights.ReadData, AccessControlType.Deny));
            info.SetAccessControl(denied);
        }
        Assert.True(info.Exists);
        Assert.NotNull(open);
    }

    [Theory]
    [InlineData(EntryState.Moving, false)] // antes de gravar a intenção
    [InlineData(EntryState.Restoring, null)] // com a intenção gravada, antes de mover
    [InlineData(EntryState.Moved, true)] // depois de mover, antes de gravar o resultado
    public async Task Interruption_at_any_point_is_told_as_it_happened(EntryState at, bool? moved)
    {
        await Ready();
        var contents = _rig.Contents();
        var plan = await _rig.PlanAsync(Log);
        if (moved is null)
            _rig.OnMove = _ => throw new CrashException();
        else
            _rig.OnWrite = e => { if (e.State == at) throw new CrashException(); };
        await Assert.ThrowsAsync<CrashException>(() => _rig.ExecuteAsync(plan));
        (_rig.OnMove, _rig.OnWrite) = (null, null);
        // A queda também pode cortar a última linha no meio.
        await File.AppendAllTextAsync(Path.Join(_rig.Box.PathOf(@"dados\data\operations"), plan.OperationId + ".jsonl"), "{\"Entry\":{\"Num");

        var record = Assert.Single(await _rig.Recovery.ReconcileAsync());
        Assert.Equal(OperationStatus.Interrupted, record.Status);
        if (moved == false)
            Assert.Empty(record.Entries);
        else
            Assert.Equal(moved == true ? EntryState.Moved : EntryState.NotMoved, Only(record).State);
        Assert.Equal(moved != true, File.Exists(_rig.PathOf(Log)));
        Assert.Equal(contents, _rig.Contents());

        // Só é contado uma vez, e o que saiu pode voltar.
        Assert.Empty(await _rig.Recovery.ReconcileAsync());
        if (moved == true)
            Assert.Equal(EntryState.Restored, Only(await _rig.Recovery.RestoreAsync(record.Id)).State);
        Assert.True(File.Exists(_rig.PathOf(Log)));
    }

    [Fact]
    public async Task Interruption_while_restoring_is_told_as_it_happened()
    {
        await Ready();
        var record = await _rig.RemoveAsync(Log, CopyB);
        _rig.OnWrite = e => { if (e.State == EntryState.Restored) throw new CrashException(); };
        await Assert.ThrowsAsync<CrashException>(() => _rig.Recovery.RestoreAsync(record.Id));
        _rig.OnWrite = null;
        var found = Assert.Single(await _rig.Recovery.ReconcileAsync());
        Assert.Single(found.Entries, e => e.State == EntryState.Restored && File.Exists(e.Source));
        Assert.Single(found.Entries, e => e.State == EntryState.Moved && File.Exists(e.Quarantine));
        Assert.Equal(record.Id, Assert.Single((await _rig.Catalog.LoadAsync()).Items).OperationId);
    }

    [Fact]
    public async Task Without_a_journal_nothing_moves()
    {
        await Ready();
        var plan = await _rig.PlanAsync(Log, CopyB);
        _rig.OnWrite = _ => throw new IOException("sem espaço");
        var record = await _rig.ExecuteAsync(plan);
        Assert.Equal(OperationStatus.Stopped, record.Status);
        Assert.All(record.Entries, e => Assert.Equal(EntryState.NotMoved, e.State));
        Assert.True(File.Exists(_rig.PathOf(Log)) && File.Exists(_rig.PathOf(CopyB)));
    }

    [Fact]
    public async Task Cancelling_stops_between_files_and_keeps_what_was_done()
    {
        await Ready();
        var plan = await _rig.PlanAsync(Log, CopyB, Cache);
        using var cancel = new CancellationTokenSource();
        var record = await _rig.ExecuteAsync(plan, new SyncProgress<OperationProgress>(p => { if (p.Done == 2) cancel.Cancel(); }), cancel.Token);
        Assert.Equal(OperationStatus.Cancelled, record.Status);
        Assert.Equal(2, record.Entries.Count(e => e.State == EntryState.Moved));
        Assert.Equal(2, record.Entries.Count(e => e.Reason == RemovalRefusal.NotReached && File.Exists(e.Source)));
        Assert.All((await _rig.Recovery.RestoreAsync(record.Id)).Entries.Where(e => e.Quarantine is not null), e => Assert.Equal(EntryState.Restored, e.State));
    }

    [Fact]
    public async Task Only_one_operation_at_a_time()
    {
        await Ready();
        var plan = await _rig.PlanAsync(Log);
        using (_rig.Journal.TryLock())
        {
            await Assert.ThrowsAsync<InvalidOperationException>(() => _rig.ExecuteAsync(plan));
            Assert.Empty(await _rig.Recovery.ReconcileAsync());
        }
        Assert.Equal(EntryState.Moved, Only(await _rig.ExecuteAsync(plan)).State);
    }

    [Fact]
    public async Task Quarantine_belongs_to_the_user_and_unsafe_folders_are_refused()
    {
        await Ready();
        var record = await _rig.RemoveAsync(Log);
        using var me = WindowsIdentity.GetCurrent();
        string[] trusted = [me.User!.Value, "S-1-5-18", "S-1-5-32-544"];
        for (var dir = Path.GetDirectoryName(Only(record).Quarantine)!; dir != _rig.Box.Root; dir = Path.GetDirectoryName(dir)!)
        {
            Assert.All(new DirectoryInfo(dir).GetAccessControl().GetAccessRules(true, true, typeof(SecurityIdentifier)).Cast<FileSystemAccessRule>(),
                r => Assert.Contains(r.IdentityReference.Value, trusted));
        }

        // Aberta a todos.
        var quarantine = new DirectoryInfo(_rig.Quarantine);
        var security = quarantine.GetAccessControl();
        var everyone = new FileSystemAccessRule(new SecurityIdentifier(WellKnownSidType.WorldSid, null), FileSystemRights.Read, AccessControlType.Allow);
        security.AddAccessRule(everyone);
        quarantine.SetAccessControl(security);
        Assert.Equal(RemovalRefusal.QuarantineUnsafe, ReasonOf(await _rig.PlanAsync(CopyB)));

        // Um link no lugar da pasta.
        Directory.Move(_rig.Quarantine, _rig.Box.PathOf(@".withk\antiga"));
        _rig.Box.Junction(@".withk\quarantine", _rig.Box.Dir("fora"));
        Assert.Equal(RemovalRefusal.QuarantineUnsafe, ReasonOf(await _rig.PlanAsync(CopyB)));
    }
}
