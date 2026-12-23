using System.Globalization;
using WithK.Application.Abstractions;
using WithK.Domain.Cleanup;
using WithK.Domain.Files;

namespace WithK.Application.Cleanup;

/// <summary>
/// O que está guardado na quarentena. Junta os registros das operações com o que existe de fato no disco. Se um
/// registro se perdeu, a operação é reconstruída pelo manifesto que fica junto dos arquivos.
/// </summary>
public sealed class QuarantineCatalog(IOperationJournal journal, IQuarantineStore quarantine, IDriveSpaceProvider drives)
{
    private static readonly int Parallelism = Math.Clamp(Environment.ProcessorCount / 2, 2, 8);

    /// <summary>Só lê. Operações em aberto (outra janela do WithK, por exemplo) ficam de fora dos itens.</summary>
    public Task<QuarantineContents> LoadAsync(CancellationToken cancellationToken = default) => Task.Run(async () =>
    {
        // Ler os registros e percorrer as pastas são esperas independentes: cada uma leva quase metade do tempo.
        var fixedDrives = drives.FixedDrives().Select(d => d.Root).ToList();
        var listing = Task.Run(() => fixedDrives.ToDictionary(r => r, quarantine.List, StringComparer.OrdinalIgnoreCase), cancellationToken);
        var ids = journal.List();
        var records = ids.AsParallel().AsOrdered().WithDegreeOfParallelism(Parallelism).WithCancellation(cancellationToken)
            .Select(journal.Load).OfType<OperationRecord>().ToList();
        var known = ids.ToHashSet(StringComparer.OrdinalIgnoreCase);

        var listed = await listing.ConfigureAwait(false);
        var roots = fixedDrives
            .Concat(records.SelectMany(r => r.Entries).Where(e => e.CanRestore).Select(e => Path.GetPathRoot(e.Quarantine!)!))
            .Distinct(StringComparer.OrdinalIgnoreCase).Order(StringComparer.OrdinalIgnoreCase).ToList();
        var unavailable = new List<string>();
        var found = new List<(string Root, QuarantinedFolder Folder)>();
        var files = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);
        var lost = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var root in roots)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if ((listed.TryGetValue(root, out var early) ? early : quarantine.List(root)) is not { } folders)
            {
                unavailable.Add(root);
                continue;
            }
            foreach (var folder in folders)
            {
                found.Add((root, folder));
                files.EnsureCapacity(files.Count + folder.Files.Count);
                foreach (var (path, length) in folder.Files)
                    files[path] = length;
                if (folder.Files.Count > 0 && !known.Contains(folder.OperationId))
                    lost.Add(folder.OperationId);
            }
        }
        records.AddRange(lost.Select(id => Rebuild(id, found)).OfType<OperationRecord>());
        records.Sort((a, b) => b.StartedUtc.CompareTo(a.StartedUtc));

        var items = new List<QuarantinedItem>();
        var missing = 0;
        foreach (var record in records)
        {
            // Arquivos de uma operação em aberto não são desconhecidos, mas também não podem ser tocados.
            var guarded = record.Entries.Where(e => (e.CanRestore || (record.NeedsReconciliation && e.Quarantine is not null)) && files.Remove(e.Quarantine!)).ToHashSet<OperationEntry>(ReferenceEqualityComparer.Instance); // o hash do conteúdo leria todos os textos
            if (record.NeedsReconciliation)
                continue;
            missing += record.Entries.Count(e => e.CanRestore && !guarded.Contains(e) && !unavailable.Contains(Path.GetPathRoot(e.Quarantine!)!, StringComparer.OrdinalIgnoreCase));
            items.AddRange(guarded.OrderBy(e => e.Number).GroupBy(e => e.Item, StringComparer.OrdinalIgnoreCase).Select(g => new QuarantinedItem(record.Id, record.StartedUtc, g.Key, [.. g])));
        }
        return new QuarantineContents(items, records, files.Count, files.Values.Sum(), missing, unavailable);
    }, cancellationToken);

    /// <summary>
    /// O registro da operação para mudá-la. Se ele se perdeu, é recriado a partir do manifesto: nada é devolvido nem
    /// apagado sem um registro. Só deve ser chamado com a trava das operações.
    /// </summary>
    /// <exception cref="InvalidOperationException">Registro ilegível, ou operação ainda em aberto.</exception>
    internal OperationRecord Open(string operationId)
    {
        if (journal.Load(operationId) is { } record)
            return record.NeedsReconciliation ? throw new InvalidOperationException("A operação ainda não foi conferida. Feche e abra o WithK.") : record;
        var found = drives.FixedDrives().SelectMany(d => (quarantine.List(d.Root) ?? []).Select(f => (d.Root, f)));
        if (journal.List().Contains(operationId, StringComparer.OrdinalIgnoreCase) || Rebuild(operationId, found) is not { } rebuilt)
            throw new InvalidOperationException("O registro da operação não pôde ser lido.");
        journal.Import(rebuilt);
        return rebuilt;
    }

    /// <summary>Null se o nome da pasta não é de uma operação, ou se nada do manifesto corresponde aos arquivos.</summary>
    private OperationRecord? Rebuild(string id, IEnumerable<(string Root, QuarantinedFolder Folder)> found)
    {
        if (id.Length < 15 || !DateTimeOffset.TryParseExact(id[..15], "yyyyMMdd-HHmmss", CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var started))
            return null;
        var entries = new List<OperationEntry>();
        foreach (var (root, folder) in found.Where(f => string.Equals(f.Folder.OperationId, id, StringComparison.OrdinalIgnoreCase)))
        {
            // Só vale a entrada cujo arquivo existe nesta pasta, com o mesmo tamanho. O caminho de origem é conferido ao devolver.
            entries.AddRange(OperationRecord.Latest(quarantine.ReadManifest(root, id))
                .Where(e => e is { Quarantine: not null, Sha256: not null } && folder.Files.TryGetValue(e.Quarantine, out var length) && length == e.Stamp.Length && PathSafety.Problem(e.Source) is null)
                .Select(e => e with { State = EntryState.Moved, Reason = null }));
        }
        return entries.Count == 0 ? null : new OperationRecord(id, started, OperationStatus.Completed, [.. entries.OrderBy(e => e.Number)]);
    }
}
