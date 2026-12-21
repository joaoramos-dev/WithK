using System.Diagnostics;
using System.Runtime.CompilerServices;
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
        var started = clock.UtcNow;
        var acc = new Accumulator(request, options, started - options.OldAfter);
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

    private sealed class Accumulator(ScanRequest request, DiscoveryOptions options, DateTimeOffset oldBefore)
    {
        private readonly Dictionary<string, (long Bytes, long Files, DateTimeOffset? Newest)> _own = new(StringComparer.OrdinalIgnoreCase);
        private readonly LargestFiles _largest = new(options.LargestFilesCount, null);
        private readonly LargestFiles[] _byKind = [.. Enum.GetValues<CandidateKind>().Select(_ => new LargestFiles(options.CandidatesPerKind, options.CandidateFilter))];
        private readonly HashSet<string> _projects = new(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<long, List<FileEntry>> _bySize = [];
        private readonly List<ScanIssue> _issues = [];
        private long _files, _dirs, _bytes, _cloudCount, _cloudBytes, _reparseFiles, _links, _issueCount;

        public void AddDirectory(string path)
        {
            if (_own.TryAdd(path, default))
                _dirs++;
            if (ProjectMarkers.IsMarkerDirectory(path))
                AddProject(Path.GetDirectoryName(path));
        }

        public void AddFile(FileEntry e)
        {
            _files++;
            ref var own = ref CollectionsMarshal.GetValueRefOrAddDefault(_own, e.Directory, out _);
            var activity = e.ActivityUtc;
            // Placeholders e links também contam como atividade da pasta.
            own.Newest = Later(own.Newest, activity);
            if (ProjectMarkers.IsMarkerFile(e.Name))
                AddProject(e.Directory);

            if (e.IsCloudPlaceholder)
            {
                // Tamanho lógico, não ocupado no disco: não entra no total nem nos candidatos.
                _cloudCount++;
                _cloudBytes += e.Length;
                return;
            }

            _bytes += e.Length;
            own.Bytes += e.Length;
            own.Files++;

            if (e.IsReparsePoint)
            {
                _reparseFiles++;
                return;
            }

            _largest.Add(e);
            if (FileKinds.Of(e.Name) is var kind and not FileKind.Other)
                _byKind[(int)CandidateOf(kind)].Add(e);
            if (activity < oldBefore)
                _byKind[(int)CandidateKind.Old].Add(e);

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
            else
                MarkUnread(issue.Path);
            if (_issues.Count < options.MaxRecordedIssues)
                _issues.Add(issue);
        }

        public ScanProgress Progress(string? current, TimeSpan elapsed) =>
            new(_files, _dirs, _bytes, _issueCount, current, elapsed);

        public DiscoverySnapshot Build(DiscoveryStatus status, DateTimeOffset started, TimeSpan elapsed)
        {
            // Pasta excluída pelo usuário não foi lida: a pasta que a contém nunca parece parada.
            foreach (var excluded in request.Exclusions)
                MarkUnread(excluded);

            var kinds = Enum.GetValues<CandidateKind>();
            var notable = new Dictionary<string, FileEntry>(StringComparer.OrdinalIgnoreCase);
            foreach (var e in _byKind.SelectMany(k => k.Sorted()))
                notable.TryAdd(e.FullPath, e);

            var groups = _bySize
                .Where(kv => kv.Value.Count >= 2)
                .Select(kv => new SizeGroup(kv.Key, kv.Value))
                .OrderByDescending(g => g.PotentialBytes)
                .ToList();

            return new DiscoverySnapshot(
                request.Roots, status, started, elapsed,
                _files, _dirs, _bytes, _cloudCount, _cloudBytes, _reparseFiles, _links,
                RollUp(), _largest.Sorted(), groups, _issues, _issueCount)
            {
                Exclusions = request.Exclusions,
                Notable = [.. notable.Values],
                Cuts = [.. kinds.Where(k => _byKind[(int)k].Found > _byKind[(int)k].Count)
                    .Select(k => new CandidateCut(k, _byKind[(int)k].Count, _byKind[(int)k].Found))],
                ProjectDirectories = [.. _projects],
            };
        }

        private void AddProject(string? directory)
        {
            // Cada pacote de node_modules tem um package.json: o projeto é a pasta de fora.
            if (directory is not null && !directory.Contains(@"\node_modules\", StringComparison.OrdinalIgnoreCase))
                _projects.Add(directory);
        }

        /// <summary>Marca a pasta listada mais próxima como não lida por inteiro.</summary>
        private void MarkUnread(string path)
        {
            for (var p = path; p is not null; p = Path.GetDirectoryName(p))
            {
                ref var own = ref CollectionsMarshal.GetValueRefOrNullRef(_own, p);
                if (Unsafe.IsNullRef(ref own))
                    continue;
                own.Newest = DateTimeOffset.MaxValue;
                return;
            }
        }

        private static DateTimeOffset? Later(DateTimeOffset? a, DateTimeOffset? b) => a is null || b > a ? b : a;

        private static CandidateKind CandidateOf(FileKind kind) => kind switch
        {
            FileKind.Installer => CandidateKind.Installer,
            FileKind.Log => CandidateKind.Log,
            FileKind.Dump => CandidateKind.Dump,
            _ => CandidateKind.Partial,
        };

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
                    t = new DirectoryTotal(t.Bytes + own.Bytes, t.Files + own.Files, t.Directories + (self || isRoot ? 0 : 1))
                    {
                        NewestActivityUtc = Later(t.NewestActivityUtc, own.Newest),
                    };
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

    /// <summary>Guarda só os N maiores arquivos, em memória constante.</summary>
    private sealed class LargestFiles(int limit, Func<FileEntry, bool>? accept)
    {
        private readonly PriorityQueue<FileEntry, long> _queue = new();

        /// <summary>Total recebido, sem os recusados pelo filtro. Os pequenos demais para entrar não passam pelo filtro.</summary>
        public long Found { get; private set; }

        public int Count => _queue.Count;

        public void Add(FileEntry e)
        {
            Found++;
            var full = _queue.Count >= limit;
            if (limit <= 0 || (full && _queue.TryPeek(out _, out var smallest) && e.Length <= smallest))
                return;
            if (accept is not null && !accept(e))
            {
                Found--;
                return;
            }
            if (full)
                _queue.EnqueueDequeue(e, e.Length);
            else
                _queue.Enqueue(e, e.Length);
        }

        public List<FileEntry> Sorted() => [.. _queue.UnorderedItems.OrderByDescending(i => i.Priority).Select(i => i.Element)];
    }
}
