using WithK.Application.Abstractions;
using WithK.Domain.Cleanup;
using WithK.Domain.Files;
using WithK.Domain.Fingerprinting;

namespace WithK.Application.Cleanup;

/// <param name="Entries">Cada arquivo que o plano continha, com o que aconteceu.</param>
/// <param name="Before">Espaço livre das unidades envolvidas antes. Outros programas também o mudam.</param>
public sealed record PurgeResult(IReadOnlyList<OperationEntry> Entries, bool Stopped, IReadOnlyList<DriveSpace> Before, IReadOnlyList<DriveSpace> After);

/// <summary>
/// Apaga de vez arquivos da quarentena, e só dela. Cada um é conferido pelo arquivo aberto e apagado por essa mesma
/// abertura, um por vez, com a intenção gravada antes. Não há exclusão de pastas com conteúdo.
/// </summary>
public sealed class QuarantinePurger(IFileHolder holder, IFileIdentityReader identities, IQuarantineStore quarantine, IOperationJournal journal, QuarantineCatalog catalog, IDriveSpaceProvider drives, IClock clock)
{
    /// <summary>Confere os itens e procura as cópias que ficaram dos duplicados. Não altera nada.</summary>
    public Task<PurgePlan> PlanAsync(IReadOnlyCollection<QuarantinedItem> selected, IProgress<int>? progress = null, CancellationToken cancellationToken = default) => Task.Run(() =>
    {
        ArgumentNullException.ThrowIfNull(selected);
        var started = clock.UtcNow;
        var items = new List<PurgeItem>();
        var refused = new List<OperationEntry>();
        var done = 0;
        foreach (var item in selected)
        {
            var files = new List<PurgeFile>();
            var kept = new List<OperationEntry>();
            foreach (var entry in item.Entries)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var held = Hold(entry, item.OperationId);
                using (held.File)
                {
                    if (held.File is { } file)
                        files.Add(new PurgeFile(entry, file.Identity));
                    else
                        kept.Add(entry with { Reason = held.Refusal });
                }
                progress?.Report(++done);
            }
            if (files.Count == 0)
            {
                refused.AddRange(kept);
                continue;
            }
            var (copy, keeper) = FindCopy(item, files[0], cancellationToken);
            items.Add(new PurgeItem(item, files, kept, copy, keeper));
        }
        return new PurgePlan(items, refused, started);
    }, cancellationToken);

    /// <exception cref="InvalidOperationException">Confirmação já usada ou vencida, ou outra operação em andamento.</exception>
    public Task<PurgeResult> ExecuteAsync(PurgeApproval approval, IProgress<OperationProgress>? progress = null, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(approval);
        return Task.Run(() =>
        {
            using var gate = journal.TryLock() ?? throw new InvalidOperationException("Já existe uma operação em andamento.");
            if (!approval.TryUse(clock.UtcNow))
                throw new InvalidOperationException("A confirmação venceu ou já foi usada. Revise os itens de novo.");
            return Execute(approval.Plan, progress, cancellationToken);
        }, CancellationToken.None);
    }

    private PurgeResult Execute(PurgePlan plan, IProgress<OperationProgress>? progress, CancellationToken ct)
    {
        var roots = plan.Items.SelectMany(i => i.Files).Select(f => Path.GetPathRoot(f.Entry.Quarantine!)!).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var before = Space(roots);
        var results = new List<OperationEntry>();
        var total = plan.FileCount;
        var totalBytes = plan.Items.Sum(i => i.Files.Sum(f => f.Entry.Stamp.Length));
        long bytes = 0;
        var stopped = false;

        foreach (var operation in plan.Items.GroupBy(i => i.Item.OperationId, StringComparer.OrdinalIgnoreCase))
        {
            IOperationLog? log = null;
            var changes = new List<OperationEntry>();
            try
            {
                if (!stopped && !ct.IsCancellationRequested)
                {
                    try
                    {
                        changes.AddRange(catalog.Open(operation.Key).Entries);
                        log = journal.Append(operation.Key);
                    }
                    catch (Exception ex) when (RemovalExecutor.IsIo(ex) || ex is InvalidOperationException)
                    {
                        // Sem o registro desta operação, nada dela é apagado; as outras seguem.
                    }
                }
                foreach (var item in operation)
                {
                    using var keeper = item.Copy == CopyCheck.Confirmed && log is not null && !stopped && !ct.IsCancellationRequested ? HoldCopy(item, ct) : null;
                    foreach (var file in item.Files)
                    {
                        var entry = file.Entry;
                        progress?.Report(new OperationProgress(results.Count, total, bytes, totalBytes, entry.Source));
                        var result = stopped || ct.IsCancellationRequested ? entry with { Reason = RemovalRefusal.NotReached }
                            : log is null ? entry with { Reason = RemovalRefusal.JournalFailed }
                            : item.Copy == CopyCheck.Confirmed && keeper is null ? entry with { Reason = RemovalRefusal.NoCopyLeft }
                            : changes.LastOrDefault(e => e.Number == entry.Number) is not { CanRestore: true } now || now.Quarantine != entry.Quarantine ? entry with { Reason = RemovalRefusal.Changed }
                            : Delete(file, operation.Key, log);
                        results.Add(result);
                        bytes += entry.Stamp.Length;
                        if (result.State != entry.State)
                            changes.Add(result);
                        stopped |= result.Reason is RemovalRefusal.JournalFailed && log is not null;
                    }
                }
            }
            finally
            {
                log?.Dispose();
            }
            // Sem o último resultado gravado, a pasta precisa continuar: é ela que prova, depois, que o arquivo foi apagado.
            if (log is not null && !stopped)
                Tidy(quarantine, operation.Key, OperationRecord.Latest(changes));
        }
        progress?.Report(new OperationProgress(total, total, totalBytes, totalBytes, null));
        return new PurgeResult(results, stopped, before, Space(roots));
    }

    /// <summary>Remove a pasta da operação se ela não guarda mais nada. O registro continua no histórico.</summary>
    internal static void Tidy(IQuarantineStore quarantine, string operationId, IReadOnlyList<OperationEntry> entries)
    {
        foreach (var volume in entries.Where(e => e.Quarantine is not null).GroupBy(e => Path.GetPathRoot(e.Quarantine)!, StringComparer.OrdinalIgnoreCase))
        {
            if (!volume.Any(e => e.CanRestore))
                quarantine.RemoveIfEmpty(volume.Key, operationId);
        }
    }

    private OperationEntry Delete(PurgeFile planned, string operationId, IOperationLog log)
    {
        var entry = planned.Entry;
        var held = Hold(entry, operationId);
        RemovalRefusal? refusal;
        using (held.File)
        {
            if (held.File is not { } file)
                return entry with { Reason = held.Refusal };
            if (!file.Identity.SameContentStamp(planned.Identity))
                return entry with { Reason = RemovalRefusal.Changed };
            if (!Write(log, entry with { State = EntryState.Deleting, Reason = null }))
                return entry with { Reason = RemovalRefusal.JournalFailed };
            refusal = file.Delete();
        }
        // O nome só some quando o arquivo é solto: aí se confirma.
        var gone = refusal is null && identities.Read(entry.Quarantine!).Failure == SkipReason.NotFound;
        var result = gone ? entry with { State = EntryState.Deleted, Reason = null }
            : refusal is null ? entry with { State = EntryState.Unconfirmed, Reason = RemovalRefusal.UnexpectedLocation }
            : entry with { State = EntryState.Moved, Reason = refusal };
        // Se só o resultado não pôde ser gravado, a próxima abertura confere no disco. O que se devolve é o que houve.
        return Write(log, result) ? result : result with { Reason = RemovalRefusal.JournalFailed };
    }

    private static bool Write(IOperationLog log, OperationEntry entry)
    {
        try
        {
            log.Write(entry);
            return true;
        }
        catch (Exception ex) when (RemovalExecutor.IsIo(ex))
        {
            return false;
        }
    }

    /// <summary>Prende um arquivo da quarentena deste usuário e confere que é o do registro.</summary>
    private HoldResult Hold(OperationEntry entry, string operationId)
    {
        if (!entry.CanRestore || !quarantine.IsOwn(entry.Quarantine!, operationId))
            return HoldResult.Fail(RemovalRefusal.QuarantineUnsafe);
        var held = holder.Hold(entry.Quarantine!, HoldMode.Move);
        if (held.File is not { } file)
            return held;
        RemovalRefusal? refusal = !string.Equals(file.FinalPath, entry.Quarantine, StringComparison.OrdinalIgnoreCase) ? RemovalRefusal.Link
            : file.Stamp != entry.Stamp ? RemovalRefusal.Changed
            : null;
        if (refusal is null)
            return held;
        file.Dispose();
        return HoldResult.Fail(refusal.Value);
    }

    private (CopyCheck, PlannedFile?) FindCopy(QuarantinedItem item, PurgeFile guarded, CancellationToken ct)
    {
        if (item.IsFolder || guarded.Entry.Copies is { Count: 0 })
            return (CopyCheck.NotDuplicate, null);
        if (guarded.Entry.Copies is not { } copies)
            return (CopyCheck.Unknown, null);
        foreach (var path in copies)
        {
            // O registro é um arquivo comum: um caminho estranho ou de rede nele não é aberto.
            if (PathSafety.Problem(path) is not null || path.StartsWith(@"\\", StringComparison.Ordinal) || QuarantineArea.Contains(path))
                continue;
            using var file = holder.Hold(path, HoldMode.Keep).File;
            if (file is not null && IsCopy(file, path, guarded, ct))
                return (CopyCheck.Confirmed, new PlannedFile(path, file.Stamp, file.Identity));
        }
        return (CopyCheck.Missing, null);
    }

    /// <summary>Lê a cópia de novo e a mantém presa: ninguém a apaga enquanto a da quarentena é apagada.</summary>
    private IHeldFile? HoldCopy(PurgeItem item, CancellationToken ct)
    {
        if (item.Keeper is not { } copy || holder.Hold(copy.Path, HoldMode.Keep).File is not { } file)
            return null;
        try
        {
            if (file.Identity.SameContentStamp(copy.Identity) && IsCopy(file, copy.Path, item.Files[0], ct))
                return file;
        }
        catch (OperationCanceledException)
        {
            // Sem a cópia confirmada, nada deste item é apagado.
        }
        file.Dispose();
        return null;
    }

    private static bool IsCopy(IHeldFile file, string path, PurgeFile guarded, CancellationToken ct)
    {
        try
        {
            // Outro nome para os mesmos dados não é uma cópia que preocupe: os dados continuam lá.
            return string.Equals(file.FinalPath, path, StringComparison.OrdinalIgnoreCase)
                && file.Stamp.Length == guarded.Entry.Stamp.Length
                && file.ComputeHash(cancellationToken: ct).Hex == guarded.Entry.Sha256;
        }
        catch (Exception ex) when (RemovalExecutor.IsIo(ex))
        {
            return false;
        }
    }

    private List<DriveSpace> Space(HashSet<string> roots) => [.. drives.FixedDrives().Where(d => roots.Contains(d.Root))];
}
