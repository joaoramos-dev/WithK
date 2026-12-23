using System.Diagnostics;
using WithK.Application.Abstractions;
using WithK.Application.Pipeline.Classification;
using WithK.Application.Pipeline.Context;
using WithK.Application.Pipeline.Discovery;
using WithK.Application.Pipeline.Fingerprinting;
using WithK.Domain.Files;

namespace WithK.Application.Analysis;

/// <summary>
/// Executa as etapas da análise na ordem correta, fora do thread de quem chama. Somente leitura.
/// Cancelar lança <see cref="OperationCanceledException"/>, depois que as leituras em curso terminam: um
/// resultado parcial pareceria completo e daria uma visão errada do disco.
/// </summary>
public sealed class AnalysisRunner(
    ContextStage context,
    DiscoveryStage discovery,
    FingerprintStage fingerprint,
    CacheMeasureStage caches,
    ClassificationStage classification,
    IClock clock)
{
    private const int MaxSamples = 200;
    private int _running;

    /// <exception cref="InvalidOperationException">Já existe uma análise em andamento.</exception>
    public async Task<AnalysisReport> RunAsync(ScanRequest request, IProgress<AnalysisProgress>? progress = null, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (Interlocked.Exchange(ref _running, 1) == 1)
            throw new InvalidOperationException("Já existe uma análise em andamento.");
        try
        {
            return await Task.Run(() => ExecuteAsync(request, new Reporter(progress), cancellationToken), cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            Volatile.Write(ref _running, 0);
        }
    }

    private async Task<AnalysisReport> ExecuteAsync(ScanRequest request, Reporter report, CancellationToken ct)
    {
        var watch = Stopwatch.StartNew();

        report.Enter(AnalysisStep.SystemContext);
        var prepared = await context.PrepareAsync(cancellationToken: ct).ConfigureAwait(false);

        report.Enter(AnalysisStep.Scan);
        var found = await discovery.RunAsync(
            request,
            new Relay<ScanProgress>(p => report.Scan(p.Files, p.Bytes, p.CurrentDirectory)),
            new DiscoveryOptions { CandidateFilter = prepared.IsCandidate },
            ct).ConfigureAwait(false);
        ct.ThrowIfCancellationRequested();

        report.Enter(AnalysisStep.Duplicates);
        // Um arquivo de cache já está no item da pasta dele e nunca entra em um grupo de duplicados. Sem duas cópias fora
        // dos caches, ou só com arquivos protegidos, o grupo não gera item utilizável: não vale ler o conteúdo dele.
        var cacheAreas = await ContextStage.FindCacheAreasAsync(found, prepared, ct).ConfigureAwait(false);
        var inCache = new CacheAreaIndex(cacheAreas);
        found = found with { SizeGroups = [.. found.SizeGroups.Where(IsWorthReading)] };
        var duplicates = await fingerprint.RunAsync(
            found,
            new Relay<FingerprintProgress>(p => report.Count(p.GroupsDone, p.GroupsTotal)),
            new FingerprintOptions { IsDisposable = inCache.Contains },
            ct).ConfigureAwait(false);
        ct.ThrowIfCancellationRequested();

        report.Enter(AnalysisStep.Protection);
        var analyzed = await context.RunAsync(found, duplicates, prepared, cacheAreas, ct).ConfigureAwait(false);

        report.Enter(AnalysisStep.Caches);
        var measured = await caches.RunAsync(found, analyzed, new Relay<long>(n => report.Count(n, null)), ct).ConfigureAwait(false);

        report.Enter(AnalysisStep.Classification);
        var result = await classification.RunAsync(
            found, duplicates, analyzed, measured,
            progress: new Relay<UsageProgress>(p => report.Count(p.Done, p.Total)),
            cancellationToken: ct).ConfigureAwait(false);
        ct.ThrowIfCancellationRequested();

        var gaps = new AnalysisGaps(
            found.IssueCount - found.LinksNotFollowed, found.LinksNotFollowed, found.CloudPlaceholderCount,
            duplicates.Unverified.Count, duplicates.Skips.Count, result.UsageSkipped, result.Cuts,
            [.. found.Issues.Where(i => i.Kind is not (ScanIssueKind.LinkNotFollowed or ScanIssueKind.CloudDirectoryNotEntered)).Take(MaxSamples)]);
        return new AnalysisReport(AnalysisSummary.Create(found, result.Items, clock.UtcNow, watch.Elapsed), result.Items, gaps)
        {
            Scope = new AnalysisScope(found.Roots, found.Exclusions, [.. found.CloudDirectories]),
            Held = HeldSpaceFinder.Find(found, analyzed, result.Items),
        };

        bool IsWorthReading(SizeGroup group)
        {
            var outside = group.Files.Where(f => !inCache.Contains(f)).ToList();
            return outside.Count >= 2 && outside.Any(prepared.IsCandidate);
        }
    }

    /// <summary>Repassa na hora, no mesmo thread. Progress&lt;T&gt; poderia entregar fora de ordem.</summary>
    private sealed class Relay<T>(Action<T> handler) : IProgress<T>
    {
        public void Report(T value) => handler(value);
    }

    /// <summary>Reúne o progresso das etapas em um só, com no máximo 10 avisos por segundo fora das trocas de etapa.</summary>
    private sealed class Reporter(IProgress<AnalysisProgress>? sink)
    {
        private static readonly TimeSpan Interval = TimeSpan.FromMilliseconds(100);
        private readonly Lock _gate = new();
        private readonly Stopwatch _sinceLast = new();
        private AnalysisProgress _current = new(AnalysisStep.SystemContext, 0, 0, null, 0, null);

        public void Enter(AnalysisStep step) => Update(p => p with { Step = step, CurrentPath = null, Done = 0, Total = null }, force: true);

        public void Scan(long files, long bytes, string? path) =>
            Update(p => p with { Files = files, Bytes = bytes, CurrentPath = path ?? p.CurrentPath }, force: false);

        // Leituras paralelas podem avisar fora de ordem: vale o maior valor.
        public void Count(long done, long? total) => Update(p => p with { Done = Math.Max(p.Done, done), Total = total }, force: false);

        private void Update(Func<AnalysisProgress, AnalysisProgress> change, bool force)
        {
            lock (_gate)
            {
                _current = change(_current);
                if (sink is null || (!force && _sinceLast.IsRunning && _sinceLast.Elapsed < Interval))
                    return;
                _sinceLast.Restart();
                sink.Report(_current);
            }
        }
    }
}
