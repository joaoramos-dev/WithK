using WithK.Application.Abstractions;
using WithK.Domain.Cleanup;
using WithK.Domain.Files;
using WithK.Domain.Fingerprinting;

namespace WithK.Application.Cleanup;

/// <summary>Desfaz uma operação e confere as que foram interrompidas.</summary>
public sealed class OperationRecovery(IFileHolder holder, IFileIdentityReader identities, IQuarantineStore quarantine, IOperationJournal journal)
{
    /// <summary>
    /// Devolve cada arquivo ao local de origem, conferindo o conteúdo. Nunca substitui um arquivo que esteja lá:
    /// nesse caso, o da quarentena continua guardado.
    /// </summary>
    /// <exception cref="InvalidOperationException">Outra operação em andamento, ou registro ilegível.</exception>
    public Task<OperationRecord> RestoreAsync(string operationId, IProgress<OperationProgress>? progress = null, CancellationToken cancellationToken = default) => Task.Run(() =>
    {
        using var gate = journal.TryLock() ?? throw new InvalidOperationException("Já existe uma operação em andamento.");
        var record = journal.Load(operationId) ?? throw new InvalidOperationException("O registro da operação não pôde ser lido.");
        var pending = record.Entries.Where(e => e.CanRestore).ToList();
        var changes = record.Entries.ToList();
        var total = pending.Sum(e => e.Stamp.Length);
        long bytes = 0;
        using var log = journal.Append(operationId);
        for (var n = 0; n < pending.Count && !cancellationToken.IsCancellationRequested; n++)
        {
            var entry = pending[n];
            progress?.Report(new OperationProgress(n, pending.Count, bytes, total, entry.Source));
            OperationEntry result;
            try
            {
                result = Restore(entry, log, cancellationToken);
            }
            catch (OperationCanceledException)
            {
                break;
            }
            changes.Add(result);
            bytes += entry.Stamp.Length;
            // Sem registro não se continua; o que já voltou será conferido na próxima abertura.
            try
            {
                log.Write(result);
            }
            catch (Exception ex) when (RemovalExecutor.IsIo(ex))
            {
                break;
            }
            if (result.Reason is RemovalRefusal.JournalFailed or RemovalRefusal.UnexpectedLocation)
                break;
        }
        progress?.Report(new OperationProgress(pending.Count, pending.Count, bytes, total, null));
        return record with { Entries = OperationRecord.Latest(changes) };
    }, CancellationToken.None);

    /// <summary>
    /// Confere onde está cada arquivo das operações sem fim gravado e registra o que encontrou. Não move nada.
    /// Devolve só as operações que estavam em aberto.
    /// </summary>
    public Task<IReadOnlyList<OperationRecord>> ReconcileAsync() => Task.Run<IReadOnlyList<OperationRecord>>(() =>
    {
        // Outra janela do WithK pode estar no meio de uma operação: ela não foi interrompida.
        using var gate = journal.TryLock();
        if (gate is null)
            return [];
        var found = new List<OperationRecord>();
        foreach (var id in journal.List())
        {
            if (journal.Load(id) is not { NeedsReconciliation: true } record)
                continue;
            var entries = record.Entries.Select(Reconcile).ToList();
            var status = record.Status == OperationStatus.Running ? OperationStatus.Interrupted : record.Status;
            try
            {
                using var log = journal.Append(id);
                foreach (var entry in entries.Except(record.Entries))
                    log.Write(entry);
                log.Write(status);
            }
            catch (Exception ex) when (RemovalExecutor.IsIo(ex))
            {
                // Continua em aberto e será conferida de novo na próxima abertura.
            }
            found.Add(record with { Status = status, Entries = entries });
        }
        return found;
    });

    /// <summary>A operação mais recente que ainda tem algo a devolver.</summary>
    public Task<OperationRecord?> LatestRestorableAsync() =>
        Task.Run(() => journal.List().Select(journal.Load).FirstOrDefault(r => r is { NeedsReconciliation: false, CanRestore: true }));

    private OperationEntry Restore(OperationEntry entry, IOperationLog log, CancellationToken ct)
    {
        var held = holder.Hold(entry.Quarantine!, HoldMode.Move);
        if (held.File is not { } file)
            return entry with { Reason = held.Refusal };
        using (file)
        {
            try
            {
                if (!string.Equals(file.FinalPath, entry.Quarantine, StringComparison.OrdinalIgnoreCase))
                    return entry with { Reason = RemovalRefusal.Link };
                if (file.ComputeHash(cancellationToken: ct).Hex != entry.Sha256)
                    return entry with { Reason = RemovalRefusal.Changed };
                if (PathSafety.Problem(entry.Source) is not null || Path.GetDirectoryName(entry.Source) is not { } directory || !quarantine.PrepareReturn(directory))
                    return entry with { Reason = RemovalRefusal.AccessDenied };
            }
            catch (Exception ex) when (RemovalExecutor.IsIo(ex))
            {
                return entry with { Reason = RemovalRefusal.ReadError };
            }
            try
            {
                log.Write(entry with { State = EntryState.Restoring, Reason = null });
            }
            catch (Exception ex) when (RemovalExecutor.IsIo(ex))
            {
                return entry with { Reason = RemovalRefusal.JournalFailed };
            }
            return file.MoveTo(entry.Source) switch
            {
                null => entry with { State = EntryState.Restored, Reason = null },
                RemovalRefusal.UnexpectedLocation => entry with { State = EntryState.Unconfirmed, Reason = RemovalRefusal.UnexpectedLocation },
                var refusal => entry with { State = EntryState.Moved, Reason = refusal },
            };
        }
    }

    private OperationEntry Reconcile(OperationEntry entry)
    {
        if (entry.State is not (EntryState.Moving or EntryState.Restoring))
            return entry;
        // O nome na quarentena é único: se o arquivo está lá, é ele.
        if (Exists(entry.Quarantine!) is { } there)
            return there ? entry with { State = EntryState.Moved, Reason = null } : AtSource(entry);
        return entry with { State = EntryState.Unconfirmed };
    }

    private OperationEntry AtSource(OperationEntry entry) => Exists(entry.Source) == true
        ? entry with { State = entry.State == EntryState.Moving ? EntryState.NotMoved : EntryState.Restored, Reason = entry.State == EntryState.Moving ? RemovalRefusal.NotReached : null }
        : entry with { State = EntryState.Unconfirmed };

    /// <summary>Null quando não dá para saber.</summary>
    private bool? Exists(string path) => identities.Read(path) switch
    {
        { Identity: not null } => true,
        { Failure: SkipReason.NotFound } => false,
        _ => null,
    };
}
