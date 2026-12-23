using System.Collections.Concurrent;
using System.Diagnostics;
using WithK.Application.Abstractions;
using WithK.Application.Pipeline.Discovery;
using WithK.Domain.Files;
using WithK.Domain.Fingerprinting;

namespace WithK.Application.Pipeline.Fingerprinting;

/// <summary>
/// Etapa 2 do pipeline: confirma duplicatas lendo o mínimo possível.
/// Tamanho igual, depois identidade física (hardlinks contam como uma cópia), depois hash parcial e, por fim, SHA-256.
/// Somente leitura; cancelamento devolve o resultado parcial.
/// </summary>
public sealed class FingerprintStage(IFileIdentityReader identities, IContentHasher hasher, IVolumeInfoProvider volumes)
{
    private IFileIdentityReader Identities { get; } = identities;

    private IContentHasher Hasher { get; } = hasher;

    private IVolumeInfoProvider Volumes { get; } = volumes;

    public async Task<FingerprintResult> RunAsync(
        DiscoverySnapshot snapshot,
        IProgress<FingerprintProgress>? progress = null,
        FingerprintOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        options ??= new FingerprintOptions();
        var run = new Run(this, snapshot, options, progress);
        var status = FingerprintStatus.Completed;
        try
        {
            await run.ExecuteAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            status = FingerprintStatus.Cancelled;
        }
        return run.Build(status);
    }

    private sealed class Run(FingerprintStage stage, DiscoverySnapshot snapshot, FingerprintOptions options, IProgress<FingerprintProgress>? progress)
    {
        private readonly Stopwatch _watch = Stopwatch.StartNew();
        // Um resultado por grupo, na ordem dos grupos: comparar vários ao mesmo tempo não muda a ordem da saída.
        private readonly GroupResult?[] _results = new GroupResult?[snapshot.SizeGroups.Count];
        private readonly ConcurrentBag<FingerprintSkip> _skips = [];
        private readonly ConcurrentDictionary<string, bool> _hashableRoot = new(StringComparer.OrdinalIgnoreCase);
        private readonly long _candidateBytes = snapshot.SizeGroups.Sum(g => g.Length * g.Files.Count);
        private long _bytesRead, _filesRead, _partial, _full, _lastAccessLost;
        private int _groupsDone;
        private volatile string _step = "Identidade";
        private TimeSpan _lastReport;

        public async Task ExecuteAsync(CancellationToken ct)
        {
            var solidState = snapshot.Roots.Count > 0 && snapshot.Roots.All(r => stage.Volumes.Describe(r).IsSolidState);
            var parallel = new ParallelOptions { MaxDegreeOfParallelism = solidState ? Math.Max(1, options.SolidStateGroups) : 1, CancellationToken = ct };
            await Parallel.ForEachAsync(Enumerable.Range(0, snapshot.SizeGroups.Count), parallel, async (n, token) =>
            {
                _results[n] = await ProcessGroupAsync(snapshot.SizeGroups[n], token).ConfigureAwait(false);
                Interlocked.Increment(ref _groupsDone);
                Report(force: false);
            }).ConfigureAwait(false);
        }

        private async Task<GroupResult> ProcessGroupAsync(SizeGroup group, CancellationToken ct)
        {
            var result = new GroupResult([], [], []);
            // Unidades de rede e removíveis: lento e possivelmente caro; ficam como não verificadas.
            var hashable = new List<FileEntry>(group.Files.Count);
            var skipped = new List<FileEntry>();
            foreach (var f in group.Files)
                (IsHashableVolume(f.Directory) ? hashable : skipped).Add(f);
            if (skipped.Count >= 2)
                result.Unverified.Add(new SizeGroup(group.Length, skipped));

            _step = "Identidade";
            var copies = ReadCopies(hashable, group.Length, result.Hardlinks);
            if (options.IsDisposable is { } disposable)
                copies.RemoveAll(c => c.Paths.Any(disposable));
            if (copies.Count < 2)
                return result;

            _step = "Hash parcial";
            var partial = await HashAllAsync(copies, HashMode.Partial, ct).ConfigureAwait(false);
            foreach (var bucket in partial.GroupBy(r => r.Result.Partial!.Value).Where(b => b.Count() >= 2))
            {
                // Arquivos pequenos já vêm com o SHA-256 do hash parcial; os demais precisam da leitura completa.
                var known = bucket.Where(r => r.Result.Full is not null).ToList();
                var pending = bucket.Where(r => r.Result.Full is null).Select(r => r.Copy).ToList();
                _step = "Hash completo";
                var full = pending.Count > 0 ? await HashAllAsync(pending, HashMode.Full, ct).ConfigureAwait(false) : [];

                foreach (var same in known.Concat(full).GroupBy(r => r.Result.Full!.Value).Where(g => g.Count() >= 2))
                {
                    result.Duplicates.Add(new DuplicateGroup(group.Length, same.Key, same.Select(r => r.Copy).ToList()));
                }
            }
            return result;
        }

        /// <summary>Lê identidades e agrupa caminhos pelo mesmo dado físico.</summary>
        private List<PhysicalCopy> ReadCopies(List<FileEntry> files, long expectedLength, List<HardlinkSet> hardlinks)
        {
            var byKey = new Dictionary<(ulong, UInt128), (FileIdentity Identity, List<FileEntry> Paths)>();
            foreach (var f in files)
            {
                var r = stage.Identities.Read(f.FullPath);
                if (r.Identity is not { } id)
                {
                    _skips.Add(new FingerprintSkip(f, r.Failure ?? SkipReason.IoError, r.Detail));
                    continue;
                }
                if (id.Length != expectedLength || id.LastWriteUtc != f.LastWriteUtc)
                {
                    _skips.Add(new FingerprintSkip(f, SkipReason.ChangedDuringRead, "Mudou desde a varredura."));
                    continue;
                }
                if (byKey.TryGetValue(id.PhysicalKey, out var existing))
                    existing.Paths.Add(f);
                else
                    byKey[id.PhysicalKey] = (id, [f]);
            }

            foreach (var (identity, paths) in byKey.Values.Where(v => v.Paths.Count >= 2))
                hardlinks.Add(new HardlinkSet(identity, paths));

            return byKey.Values.Select(v => new PhysicalCopy(v.Identity, v.Paths)).ToList();
        }

        private async Task<List<(PhysicalCopy Copy, HashResult Result)>> HashAllAsync(List<PhysicalCopy> copies, HashMode mode, CancellationToken ct)
        {
            var results = new ConcurrentBag<(int Index, PhysicalCopy Copy, HashResult Result)>();
            var parallel = new ParallelOptions
            {
                MaxDegreeOfParallelism = Math.Clamp(options.MaxConcurrency, 1, FingerprintOptions.MaxConcurrencyLimit),
                CancellationToken = ct,
            };
            await Parallel.ForEachAsync(copies.Select((c, i) => (c, i)), parallel, async (item, token) =>
            {
                var (copy, index) = item;
                Report(force: false); // antes da leitura: arquivos grandes demoram, a UI precisa saber a etapa
                // Um caminho basta: todos os caminhos da cópia apontam para os mesmos dados.
                var r = await stage.Hasher.HashAsync(copy.Paths[0].FullPath, copy.Identity, mode, token).ConfigureAwait(false);
                Interlocked.Add(ref _bytesRead, r.BytesRead);
                Interlocked.Increment(ref _filesRead);
                if (!r.LastAccessPreserved)
                    Interlocked.Increment(ref _lastAccessLost);
                if (r.Failure is { } reason)
                {
                    foreach (var p in copy.Paths)
                        _skips.Add(new FingerprintSkip(p, reason, r.Detail));
                    return;
                }
                Interlocked.Increment(ref mode == HashMode.Partial ? ref _partial : ref _full);
                results.Add((index, copy, r));
                Report(force: false);
            }).ConfigureAwait(false);

            return results.OrderBy(r => r.Index).Select(r => (r.Copy, r.Result)).ToList();
        }

        private bool IsHashableVolume(string directory)
        {
            if (options.HashRemovableAndNetwork)
                return true;
            var root = Path.GetPathRoot(directory) ?? directory;
            return _hashableRoot.GetOrAdd(root, r => stage.Volumes.Describe(r).Kind is VolumeKind.Fixed or VolumeKind.Ram);
        }

        private void Report(bool force)
        {
            if (progress is null)
                return;
            var now = _watch.Elapsed;
            lock (_watch)
            {
                if (!force && now - _lastReport < options.ProgressInterval)
                    return;
                _lastReport = now;
            }
            progress.Report(new FingerprintProgress(
                Volatile.Read(ref _groupsDone), snapshot.SizeGroups.Count,
                Interlocked.Read(ref _filesRead), Interlocked.Read(ref _bytesRead), _candidateBytes, _step, now));
        }

        public FingerprintResult Build(FingerprintStatus status)
        {
            _watch.Stop();
            Report(force: true);
            var results = _results.OfType<GroupResult>().ToList();
            return new FingerprintResult(
                status, _watch.Elapsed,
                results.SelectMany(r => r.Duplicates).OrderByDescending(d => d.RecoverableBytes).ToList(),
                results.SelectMany(r => r.Hardlinks).ToList(), results.SelectMany(r => r.Unverified).ToList(), _skips.ToList(),
                _bytesRead, _partial, _full, _lastAccessLost);
        }

        private sealed record GroupResult(List<DuplicateGroup> Duplicates, List<HardlinkSet> Hardlinks, List<SizeGroup> Unverified);
    }
}
