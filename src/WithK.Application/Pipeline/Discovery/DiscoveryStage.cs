using System.Diagnostics;
using System.Runtime.InteropServices;
using WithK.Application.Abstractions;
using WithK.Domain.Files;

namespace WithK.Application.Pipeline.Discovery;

/// <summary>
/// Etapa 1 do pipeline: consome o scanner e resume a varredura em um <see cref="DiscoverySnapshot"/>.
/// Somente leitura. Cancelamento devolve o resultado parcial com <see cref="DiscoveryStatus.Cancelled"/>.
/// </summary>
public sealed class DiscoveryStage(IFileSystemScanner scanner, IClock clock)
{
    public async Task<DiscoverySnapshot> RunAsync(
        ScanRequest request,
        IProgress<ScanProgress>? progress = null,
        DiscoveryOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        options ??= new DiscoveryOptions();
        var acc = new Accumulator(request, options);
        var started = clock.UtcNow;
        var watch = Stopwatch.StartNew();
        var lastReport = TimeSpan.Zero;
        string? current = null;
        var status = DiscoveryStatus.Completed;
        var cloudDirectories = new List<string>();

        try
        {
            // ConfigureAwait(false): milhões de eventos não podem voltar ao thread da UI um a um.
            await foreach (var ev in scanner.ScanAsync(request, cancellationToken).ConfigureAwait(false))
            {
                switch (ev)
                {
                    case DirectoryEntered d:
                        acc.AddDirectory(d.Path);
                        current = d.Path;
                        break;
                    case FileFound f:
                        acc.AddFile(f.Entry);
                        break;
                    case CloudDirectoryEntered c:
                        cloudDirectories.Add(c.Path);
                        break;
                    case IssueFound i:
                        acc.AddIssue(i.Issue);
                        break;
                }

                if (progress != null && watch.Elapsed - lastReport >= options.ProgressInterval)
                {
                    lastReport = watch.Elapsed;
                    progress.Report(acc.Progress(current, watch.Elapsed));
                }
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            status = DiscoveryStatus.Cancelled;
        }

        watch.Stop();
        progress?.Report(acc.Progress(null, watch.Elapsed));
        return acc.Build(status, started, watch.Elapsed) with { CloudDirectories = cloudDirectories };
    }

    private sealed class Accumulator(ScanRequest request, DiscoveryOptions options)
    {
        private readonly Dictionary<string, (long Bytes, long Files)> _own = new(StringComparer.OrdinalIgnoreCase);
        private readonly PriorityQueue<FileEntry, long> _largest = new();
        private readonly Dictionary<long, List<FileEntry>> _bySize = [];
        private readonly List<ScanIssue> _issues = [];
        private long _files, _dirs, _bytes, _cloudCount, _cloudBytes, _reparseFiles, _links, _issueCount;

        public void AddDirectory(string path)
        {
            if (_own.TryAdd(path, default))
                _dirs++;
        }

        public void AddFile(FileEntry e)
        {
            _files++;
            if (e.IsCloudPlaceholder)
            {
                // Tamanho lógico, não ocupado no disco: não entra no total nem nos candidatos.
                _cloudCount++;
                _cloudBytes += e.Length;
                return;
            }

            _bytes += e.Length;
            ref var own = ref CollectionsMarshal.GetValueRefOrAddDefault(_own, e.Directory, out _);
            own = (own.Bytes + e.Length, own.Files + 1);

            if (e.IsReparsePoint)
            {
                _reparseFiles++;
                return;
            }

            if (options.LargestFilesCount > 0)
            {
                if (_largest.Count < options.LargestFilesCount)
                    _largest.Enqueue(e, e.Length);
                else if (_largest.TryPeek(out _, out var smallest) && e.Length > smallest)
                    _largest.EnqueueDequeue(e, e.Length);
            }

            if (e.Length >= options.MinDuplicateCandidateBytes && e.Length > 0)
            {
                ref var list = ref CollectionsMarshal.GetValueRefOrAddDefault(_bySize, e.Length, out _);
                (list ??= []).Add(e);
            }
        }

        public void AddIssue(ScanIssue issue)
        {
            _issueCount++;
            if (issue.Kind is ScanIssueKind.LinkNotFollowed or ScanIssueKind.CloudDirectoryNotEntered)
                _links++;
            if (_issues.Count < options.MaxRecordedIssues)
                _issues.Add(issue);
        }

        public ScanProgress Progress(string? current, TimeSpan elapsed) =>
            new(_files, _dirs, _bytes, _issueCount, current, elapsed);

        public DiscoverySnapshot Build(DiscoveryStatus status, DateTimeOffset started, TimeSpan elapsed)
        {
            var largest = new List<FileEntry>(_largest.Count);
            while (_largest.TryDequeue(out var e, out _))
                largest.Add(e);
            largest.Reverse();

            var groups = _bySize
                .Where(kv => kv.Value.Count >= 2)
                .Select(kv => new SizeGroup(kv.Key, kv.Value))
                .OrderByDescending(g => g.PotentialBytes)
                .ToList();

            return new DiscoverySnapshot(
                request.Roots, status, started, elapsed,
                _files, _dirs, _bytes, _cloudCount, _cloudBytes, _reparseFiles, _links,
                RollUp(), largest, groups, _issues, _issueCount);
        }

        /// <summary>Soma o conteúdo de cada pasta em todas as pastas acima dela, até a raiz da varredura.</summary>
        private Dictionary<string, DirectoryTotal> RollUp()
        {
            var roots = new HashSet<string>(request.Roots, StringComparer.OrdinalIgnoreCase);
            var totals = new Dictionary<string, DirectoryTotal>(_own.Count, StringComparer.OrdinalIgnoreCase);
            foreach (var (dir, own) in _own)
            {
                var isRoot = roots.Contains(dir);
                var path = dir;
                var self = true;
                while (true)
                {
                    ref var t = ref CollectionsMarshal.GetValueRefOrAddDefault(totals, path, out _);
                    t = new DirectoryTotal(t.Bytes + own.Bytes, t.Files + own.Files, t.Directories + (self || isRoot ? 0 : 1));
                    if (roots.Contains(path))
                        break;
                    var parent = Path.GetDirectoryName(path);
                    if (parent is null)
                        break;
                    path = parent;
                    self = false;
                }
            }
            return totals;
        }
    }
}
