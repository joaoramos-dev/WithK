using WithK.Application.Abstractions;
using WithK.Application.Pipeline.Context;
using WithK.Domain.Cleanup;
using WithK.Domain.Files;
using WithK.Domain.Fingerprinting;
using WithK.Domain.Protection;

namespace WithK.Application.Cleanup;

/// <summary>Desfaz uma operação e confere as que foram interrompidas.</summary>
public sealed class OperationRecovery(ContextStage context, IFileHolder holder, IFileIdentityReader identities, IQuarantineStore quarantine, IOperationJournal journal, QuarantineCatalog catalog)
{
    private readonly IFileHolder _holder = holder;
    private readonly IQuarantineStore _quarantine = quarantine;
    private readonly IOperationJournal _journal = journal;

    /// <summary>
    /// Devolve cada arquivo ao local de origem, conferindo o conteúdo. Nunca substitui um arquivo que esteja lá:
    /// nesse caso, o da quarentena continua guardado.
    /// </summary>
    /// <exception cref="InvalidOperationException">Outra operação em andamento, ou registro ilegível.</exception>
    public Task<OperationRecord> RestoreAsync(string operationId, IProgress<OperationProgress>? progress = null, CancellationToken cancellationToken = default) => Task.Run(async () =>
    {
        using var gate = Lock();
        var record = catalog.Open(operationId);
        var run = await StartAsync(record.Entries.Where(e => e.CanRestore), rename: false, progress).ConfigureAwait(false);
        return record with { Entries = OperationRecord.Latest(record.Entries.Concat(run.Restore(record, record.Entries.Where(e => e.CanRestore), cancellationToken))) };
    }, CancellationToken.None);

    /// <summary>Devolve só estes itens, de uma ou mais operações.</summary>
    /// <param name="rename">Se já existe um arquivo com o mesmo nome, devolve ao lado dele com outro nome.</param>
    /// <returns>Cada arquivo dos itens, com o que aconteceu.</returns>
    /// <exception cref="InvalidOperationException">Outra operação em andamento, ou registro ilegível.</exception>
    public Task<IReadOnlyList<OperationEntry>> RestoreItemsAsync(IReadOnlyCollection<QuarantinedItem> items, bool rename = false, IProgress<OperationProgress>? progress = null, CancellationToken cancellationToken = default) => Task.Run<IReadOnlyList<OperationEntry>>(async () =>
    {
        ArgumentNullException.ThrowIfNull(items);
        using var gate = Lock();
        var run = await StartAsync(items.SelectMany(i => i.Entries), rename, progress).ConfigureAwait(false);
        var results = new List<OperationEntry>();
        foreach (var operation in items.GroupBy(i => i.OperationId, StringComparer.OrdinalIgnoreCase))
        {
            var entries = operation.SelectMany(i => i.Entries).ToList();
            var done = new List<OperationEntry>();
            try
            {
                var record = catalog.Open(operation.Key);
                var numbers = entries.Select(e => e.Number).ToHashSet();
                done.AddRange(run.Restore(record, record.Entries.Where(e => e.CanRestore && numbers.Contains(e.Number)), cancellationToken));
            }
            catch (Exception ex) when (RemovalExecutor.IsIo(ex) || ex is InvalidOperationException)
            {
                done.AddRange(entries.Select(e => e with { Reason = RemovalRefusal.JournalFailed }));
            }
            var reached = done.Select(e => e.Number).ToHashSet();
            results.AddRange(done);
            results.AddRange(entries.Where(e => !reached.Contains(e.Number)).Select(e => e with { Reason = RemovalRefusal.NotReached }));
        }
        return results;
    }, CancellationToken.None);

    private IDisposable Lock() => _journal.TryLock() ?? throw new InvalidOperationException("Já existe uma operação em andamento.");

    private async Task<Run> StartAsync(IEnumerable<OperationEntry> pending, bool rename, IProgress<OperationProgress>? progress)
    {
        var all = pending.ToList();
        return new Run(this, (await context.PrepareAsync().ConfigureAwait(false)).Policy, rename, progress, all.Count, all.Sum(e => e.Stamp.Length));
    }

    /// <summary>Uma devolução, que pode passar por mais de uma operação com um só andamento.</summary>
    private sealed class Run(OperationRecovery owner, ProtectionPolicy policy, bool rename, IProgress<OperationProgress>? progress, int total, long totalBytes)
    {
        private readonly OperationRecovery _owner = owner;
        private int _done;
        private long _bytes;
        private bool _stopped;

        public List<OperationEntry> Restore(OperationRecord record, IEnumerable<OperationEntry> pending, CancellationToken ct)
        {
            var results = new List<OperationEntry>();
            if (_stopped || ct.IsCancellationRequested)
                return results;
            using (var log = _owner._journal.Append(record.Id))
            {
                foreach (var entry in pending.ToList())
                {
                    if (_stopped || ct.IsCancellationRequested)
                        break;
                    progress?.Report(new OperationProgress(_done++, total, _bytes, totalBytes, entry.Source));
                    OperationEntry result;
                    try
                    {
                        result = Return(entry, record.Id, log, ct);
                    }
                    catch (OperationCanceledException)
                    {
                        break;
                    }
                    results.Add(result);
                    _bytes += entry.Stamp.Length;
                    // Sem registro não se continua; o que já voltou será conferido na próxima abertura.
                    try
                    {
                        log.Write(result);
                    }
                    catch (Exception ex) when (RemovalExecutor.IsIo(ex))
                    {
                        _stopped = true;
                    }
                    _stopped |= result.Reason is RemovalRefusal.JournalFailed or RemovalRefusal.UnexpectedLocation;
                }
            }
            if (!_stopped)
                QuarantinePurger.Tidy(_owner._quarantine, record.Id, OperationRecord.Latest(record.Entries.Concat(results)));
            progress?.Report(new OperationProgress(_done, total, _bytes, totalBytes, null));
            return results;
        }

        private OperationEntry Return(OperationEntry entry, string operationId, IOperationLog log, CancellationToken ct)
        {
            // O registro e o manifesto são arquivos comuns: um caminho adulterado não pode levar nada a uma pasta do sistema.
            if (PathSafety.Problem(entry.Source) is not null || QuarantineArea.Contains(entry.Source)
                || !string.Equals(Path.GetPathRoot(entry.Source), Path.GetPathRoot(entry.Quarantine), StringComparison.OrdinalIgnoreCase)
                || policy.Evaluate(entry.Source, FileAttributes.Normal).RuleId == ProtectionRules.SystemArea)
                return entry with { Reason = RemovalRefusal.Protected };
            if (!_owner._quarantine.IsOwn(entry.Quarantine!, operationId))
                return entry with { Reason = RemovalRefusal.QuarantineUnsafe };
            var held = _owner._holder.Hold(entry.Quarantine!, HoldMode.Move);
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
                    if (Path.GetDirectoryName(entry.Source) is not { } directory || !_owner._quarantine.PrepareReturn(directory))
                        return entry with { Reason = RemovalRefusal.AccessDenied };
                }
                catch (Exception ex) when (RemovalExecutor.IsIo(ex))
                {
                    return entry with { Reason = RemovalRefusal.ReadError };
                }

                RemovalRefusal? result = null;
                foreach (var destination in Destinations(entry.Source))
                {
                    var target = destination == entry.Source ? null : destination;
                    try
                    {
                        log.Write(entry with { State = EntryState.Restoring, Reason = null, RestoredTo = target });
                    }
                    catch (Exception ex) when (RemovalExecutor.IsIo(ex))
                    {
                        return entry with { Reason = RemovalRefusal.JournalFailed };
                    }
                    result = file.MoveTo(destination);
                    if (result is null)
                        return entry with { State = EntryState.Restored, Reason = null, RestoredTo = target };
                    if (result != RemovalRefusal.DestinationExists)
                        break;
                }
                return result == RemovalRefusal.UnexpectedLocation
                    ? entry with { State = EntryState.Unconfirmed, Reason = result }
                    : entry with { State = EntryState.Moved, Reason = result };
            }
        }

        private IEnumerable<string> Destinations(string source)
        {
            yield return source;
            if (!rename)
                yield break;
            var (stem, extension) = (Path.Join(Path.GetDirectoryName(source), Path.GetFileNameWithoutExtension(source)), Path.GetExtension(source));
            yield return $"{stem} (restaurado){extension}";
            for (var n = 2; n < 100; n++)
                yield return $"{stem} (restaurado {n}){extension}";
        }
    }

    /// <summary>
    /// Confere onde está cada arquivo das operações sem fim gravado e registra o que encontrou. Não move nada.
    /// Devolve só as operações que estavam em aberto.
    /// </summary>
    public Task<IReadOnlyList<OperationRecord>> ReconcileAsync() => Task.Run<IReadOnlyList<OperationRecord>>(() =>
    {
        // Outra janela do WithK pode estar no meio de uma operação: ela não foi interrompida.
        using var gate = _journal.TryLock();
        if (gate is null)
            return [];
        var found = new List<OperationRecord>();
        foreach (var id in _journal.List())
        {
            if (_journal.Load(id) is not { NeedsReconciliation: true } record)
                continue;
            var entries = record.Entries.Select(Reconcile).ToList();
            var status = record.Status == OperationStatus.Running ? OperationStatus.Interrupted : record.Status;
            try
            {
                using var log = _journal.Append(id);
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

    private OperationEntry Reconcile(OperationEntry entry)
    {
        if (entry.State is not (EntryState.Moving or EntryState.Restoring or EntryState.Deleting))
            return entry;
        // O nome na quarentena é único: se o arquivo está lá, é ele.
        if (Exists(entry.Quarantine!) is { } there)
            return there ? entry with { State = EntryState.Moved, Reason = null, RestoredTo = null }
                // Sumir da pasta que ainda existe confirma a exclusão; com a unidade fora, não se sabe.
                : entry.State != EntryState.Deleting ? AtSource(entry)
                : entry with { State = _quarantine.IsReachable(entry.Quarantine!) ? EntryState.Deleted : EntryState.Unconfirmed };
        return entry with { State = EntryState.Unconfirmed };
    }

    private OperationEntry AtSource(OperationEntry entry) => Exists(entry.RestoredTo ?? entry.Source) == true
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
