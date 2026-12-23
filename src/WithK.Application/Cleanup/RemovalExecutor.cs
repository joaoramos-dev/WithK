using System.Diagnostics;
using WithK.Application.Abstractions;
using WithK.Application.Pipeline.Context;
using WithK.Domain.Cleanup;
using WithK.Domain.Files;

namespace WithK.Application.Cleanup;

/// <param name="Bytes">Bytes já conferidos: em arquivos grandes, é o que mostra que a operação avança.</param>
public readonly record struct OperationProgress(int Done, int Total, long Bytes, long TotalBytes, string? CurrentPath);

/// <summary>
/// Move para a quarentena só o que um plano confirmado contém, um arquivo por vez, validando cada um outra vez.
/// Nada é apagado nem substituído. Cancelar para entre dois arquivos e devolve o que já foi feito.
/// </summary>
public sealed class RemovalExecutor(ContextStage context, IFileHolder holder, IQuarantineStore quarantine, IOperationJournal journal, IClock clock)
{
    private readonly ContextStage _context = context;
    private readonly IFileHolder _holder = holder;
    private readonly IQuarantineStore _quarantine = quarantine;
    private readonly IOperationJournal _journal = journal;
    private readonly IClock _clock = clock;

    /// <summary>Em operações longas, programas podem abrir no meio, até de uma mesma pasta: a foto do sistema é refeita.</summary>
    public TimeSpan ContextValidity { get; init; } = TimeSpan.FromSeconds(30);

    /// <exception cref="InvalidOperationException">Confirmação já usada ou vencida, ou outra operação em andamento.</exception>
    public Task<OperationRecord> ExecuteAsync(RemovalApproval approval, IProgress<OperationProgress>? progress = null, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(approval);
        return Task.Run(async () =>
        {
            using var gate = _journal.TryLock() ?? throw new InvalidOperationException("Já existe uma operação em andamento.");
            if (!approval.TryUse(_clock.UtcNow))
                throw new InvalidOperationException("A confirmação venceu ou já foi usada. Revise os itens de novo.");
            using var run = new Run(this, approval.Plan, progress);
            return await run.ExecuteAsync(cancellationToken).ConfigureAwait(false);
        }, CancellationToken.None);
    }

    private sealed class Run(RemovalExecutor owner, RemovalPlan plan, IProgress<OperationProgress>? progress) : IDisposable
    {
        private readonly List<OperationEntry> _entries = [];
        private readonly Dictionary<string, IQuarantineFolder> _folders = new(StringComparer.OrdinalIgnoreCase);
        private readonly Stopwatch _contextAge = new();
        private readonly int _total = plan.FileCount;
        private readonly long _totalBytes = plan.Items.Sum(i => i.Files.Sum(f => f.Stamp.Length));
        private RemovalCheck? _check;
        private IOperationLog? _log;
        private (string Group, IHeldFile File)? _keeper;
        private long _bytes;

        /// <summary>Uma falha que impede continuar com segurança.</summary>
        private RemovalRefusal? _fatal;

        public async Task<OperationRecord> ExecuteAsync(CancellationToken ct)
        {
            var started = owner._clock.UtcNow;
            try
            {
                _log = owner._journal.Create(plan.OperationId, started);
            }
            catch (Exception ex) when (IsIo(ex))
            {
                _fatal = RemovalRefusal.JournalFailed;
            }

            foreach (var item in plan.Items)
                await ItemAsync(item, ct).ConfigureAwait(false);
            ReleaseKeeper();

            var status = _fatal is not null ? OperationStatus.Stopped
                : _entries.Any(e => e.Reason == RemovalRefusal.NotReached) ? OperationStatus.Cancelled
                : OperationStatus.Completed;
            try
            {
                _log?.Write(status);
            }
            catch (Exception ex) when (IsIo(ex))
            {
                // Sem o fim gravado, a próxima abertura confere a operação de novo. O resultado em memória está certo.
                status = OperationStatus.Stopped;
            }
            return new OperationRecord(plan.OperationId, started, status, _entries);
        }

        public void Dispose()
        {
            ReleaseKeeper();
            foreach (var folder in _folders.Values)
                folder.Dispose();
            _log?.Dispose();
        }

        private async Task ItemAsync(PlannedItem item, CancellationToken ct)
        {
            RemovalRefusal? blocked = null;
            RemovalCheck? seen = null;
            // Quem apagar da quarentena mais tarde precisa saber se este era um duplicado e onde estão as outras cópias.
            string[] copies = item.Item.DuplicateGroup is null ? [] : [.. item.Copies.Select(c => c.Path)];
            foreach (var file in item.Files)
            {
                var number = _entries.Count + 1;
                var entry = new OperationEntry(number, item.Item.Path, file.Path, null, null, file.Stamp, EntryState.NotMoved, Copies: copies);
                Report(file.Path);
                if (_fatal is null && blocked is null && !ct.IsCancellationRequested)
                {
                    await RefreshContextAsync().ConfigureAwait(false);
                    // Uma vez por foto: com a mesma, a resposta seria igual para todos os arquivos do item.
                    if (_check != seen && _check!.IsOwnerRunning(item.Item.Facts))
                        blocked = RemovalRefusal.OwnerRunning;
                    seen = _check;
                }
                var refusal = _fatal ?? blocked ?? (ct.IsCancellationRequested ? RemovalRefusal.NotReached : null);
                if (refusal is not null)
                    Refuse(entry, _fatal is null ? refusal.Value : RemovalRefusal.NotReached);
                else
                    Move(item, file, entry, ct);

                // Um arquivo aberto indica que algum programa voltou a usar a pasta: o resto dela fica.
                if (item.IsFolder && _entries[^1].Reason == RemovalRefusal.InUse)
                    blocked ??= RemovalRefusal.InUse;
            }
            Report(null);
        }

        private void Move(PlannedItem item, PlannedFile file, OperationEntry entry, CancellationToken ct)
        {
            var ruleId = item.Item.Facts.Verdict.CatalogRuleId;
            var held = _check!.Hold(file.Path, file.Stamp, file.Identity, item.IsFolder ? 1 : item.Files.Count, ruleId);
            if (held.File is not { } source)
            {
                Refuse(entry, held.Refusal!.Value);
                return;
            }
            using (source)
            {
                try
                {
                    var before = _bytes;
                    var hash = source.ComputeHash(new Relay(n => { _bytes = before + n; Report(file.Path); }), ct).Hex;
                    entry = entry with { Sha256 = hash };
                    if (source.Stamp != file.Stamp)
                    {
                        Refuse(entry, RemovalRefusal.Changed);
                        return;
                    }
                    if (item.Item.DuplicateGroup is { } group && (hash != group || !HoldKeeper(item, group, ct)))
                    {
                        Refuse(entry, hash != group ? RemovalRefusal.Changed : RemovalRefusal.NoCopyLeft);
                        return;
                    }
                    ct.ThrowIfCancellationRequested();

                    if (FolderFor(file.Path) is not { } folder)
                    {
                        Refuse(entry, RemovalRefusal.QuarantineUnsafe);
                        return;
                    }
                    entry = entry with { Quarantine = folder.PathFor(entry.Number), State = EntryState.Moving };
                    try
                    {
                        // A ordem importa: manifesto e intenção no disco, e só então o arquivo sai do lugar.
                        folder.Record(entry);
                        _log!.Write(entry);
                    }
                    catch (Exception ex) when (IsIo(ex))
                    {
                        _fatal = RemovalRefusal.JournalFailed;
                        Keep(entry with { Quarantine = null, State = EntryState.NotMoved, Reason = RemovalRefusal.JournalFailed });
                        return;
                    }
                }
                catch (OperationCanceledException)
                {
                    Refuse(entry, RemovalRefusal.NotReached);
                    return;
                }
                catch (Exception ex) when (IsIo(ex))
                {
                    Refuse(entry, ex is UnauthorizedAccessException ? RemovalRefusal.AccessDenied : RemovalRefusal.ReadError);
                    return;
                }

                var result = source.MoveTo(entry.Quarantine);
                if (result == RemovalRefusal.UnexpectedLocation)
                {
                    // Não se sabe onde o arquivo está: a operação para e o estado fica em aberto.
                    _fatal = result;
                    Write(entry with { State = EntryState.Unconfirmed, Reason = result });
                    return;
                }
                Write(result is null ? entry with { State = EntryState.Moved } : entry with { State = EntryState.NotMoved, Reason = result });
            }
        }

        /// <summary>
        /// Prende e lê uma das cópias que ficam. Enquanto o grupo é movido, ninguém consegue alterá-la ou apagá-la.
        /// </summary>
        private bool HoldKeeper(PlannedItem item, string group, CancellationToken ct)
        {
            if (_keeper is { } current && current.Group == group)
                return true;
            ReleaseKeeper();
            foreach (var copy in item.Copies)
            {
                if (RemovalCheck.Keep(owner._holder, copy).File is not { } file)
                    continue;
                try
                {
                    if (file.ComputeHash(cancellationToken: ct).Hex == group)
                    {
                        _keeper = (group, file);
                        return true;
                    }
                }
                catch (Exception ex) when (IsIo(ex))
                {
                    // Ilegível: tenta a próxima cópia.
                }
                finally
                {
                    if (_keeper?.File != file)
                        file.Dispose();
                }
            }
            return false;
        }

        private void ReleaseKeeper()
        {
            _keeper?.File.Dispose();
            _keeper = null;
        }

        private async Task RefreshContextAsync()
        {
            if (_check is not null && _contextAge.Elapsed < owner.ContextValidity)
                return;
            _check = new RemovalCheck(owner._holder, await owner._context.PrepareAsync(plan.Scope.CloudDirectories).ConfigureAwait(false), plan.Scope);
            _contextAge.Restart();
        }

        /// <summary>Null se a pasta não pôde ser criada ou não é segura.</summary>
        private IQuarantineFolder? FolderFor(string path)
        {
            var root = Path.GetPathRoot(path)!;
            if (_folders.TryGetValue(root, out var folder))
                return folder;
            try
            {
                folder = owner._quarantine.Create(root, plan.OperationId);
            }
            catch (Exception ex) when (IsIo(ex))
            {
                return null;
            }
            _folders.Add(root, folder);
            return folder;
        }

        private void Refuse(OperationEntry entry, RemovalRefusal reason) => Write(entry with { State = EntryState.NotMoved, Reason = reason });

        private void Write(OperationEntry entry)
        {
            Keep(entry);
            if (_log is null || _fatal == RemovalRefusal.JournalFailed)
                return;
            try
            {
                _log.Write(entry);
            }
            catch (Exception ex) when (IsIo(ex))
            {
                _fatal = RemovalRefusal.JournalFailed;
            }
        }

        private void Keep(OperationEntry entry) => _entries.Add(entry);

        private void Report(string? path) => progress?.Report(new OperationProgress(_entries.Count, _total, Math.Min(_bytes, _totalBytes), _totalBytes, path));
    }

    internal static bool IsIo(Exception ex) => ex is IOException or UnauthorizedAccessException;

    private sealed class Relay(Action<long> handler) : IProgress<long>
    {
        public void Report(long value) => handler(value);
    }
}
