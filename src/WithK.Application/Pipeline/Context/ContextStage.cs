using System.Diagnostics;
using WithK.Application.Abstractions;
using WithK.Application.Pipeline.Discovery;
using WithK.Application.Pipeline.Fingerprinting;
using WithK.Domain.Apps;
using WithK.Domain.Files;
using WithK.Domain.Protection;

namespace WithK.Application.Pipeline.Context;

/// <summary>
/// Terceira etapa do pipeline: captura o contexto do sistema e anota cada candidato (maiores arquivos, tipos notáveis, duplicatas,
/// hardlinks e grupos não verificados) com a decisão de proteção. Somente leitura.
/// </summary>
public sealed class ContextStage(ISystemContextProvider systemContext, IAppRuleSource appRules)
{
    private const int CancellationCheckInterval = 256;

    /// <summary>Captura o sistema e o catálogo antes da varredura.</summary>
    /// <param name="cloudDirectories">Pastas de nuvem já conhecidas, que o registro do Windows pode não listar.</param>
    public Task<PreparedContext> PrepareAsync(IReadOnlyList<string>? cloudDirectories = null, CancellationToken cancellationToken = default) => Task.Run(() =>
    {
        var system = WithCloud(systemContext.Capture(cancellationToken), cloudDirectories ?? []);
        var catalog = appRules.Load();
        return new PreparedContext(system, catalog, new ProtectionPolicy(system, catalog));
    }, cancellationToken);

    /// <summary>
    /// Só as pastas de cache, antes da comparação de duplicados. O resultado pode ser entregue a <see cref="RunAsync"/>.
    /// </summary>
    public static Task<IReadOnlyList<CacheArea>> FindCacheAreasAsync(DiscoverySnapshot discovery, PreparedContext prepared, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(discovery);
        ArgumentNullException.ThrowIfNull(prepared);
        return Task.Run<IReadOnlyList<CacheArea>>(() =>
        {
            var policy = new ProtectionPolicy(WithCloud(prepared.System, discovery.CloudDirectories), prepared.Catalog);
            return FindCacheAreas(discovery, policy, policy.Folders, cancellationToken);
        }, cancellationToken);
    }

    /// <param name="cacheAreas">Pastas já encontradas com a mesma varredura e o mesmo <paramref name="prepared"/>.</param>
    public Task<ContextResult> RunAsync(DiscoverySnapshot discovery, FingerprintResult? fingerprint = null, PreparedContext? prepared = null, IReadOnlyList<CacheArea>? cacheAreas = null, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(discovery);
        // Registro e lista de processos são síncronos: fora do thread da UI.
        return Task.Run(() => Analyze(discovery, fingerprint, prepared, cacheAreas, cancellationToken), cancellationToken);
    }

    private static SystemSnapshot WithCloud(SystemSnapshot system, IEnumerable<string> directories) =>
        system with { SyncRoots = [.. system.SyncRoots, .. directories.Select(d => new SyncRoot("provedor de nuvem", d))] };

    private ContextResult Analyze(DiscoverySnapshot discovery, FingerprintResult? fingerprint, PreparedContext? prepared, IReadOnlyList<CacheArea>? cacheAreas, CancellationToken ct)
    {
        var watch = Stopwatch.StartNew();
        var system = prepared?.System ?? systemContext.Capture(ct);
        // Pastas com tag de nuvem vistas na varredura são protegidas mesmo que o provedor não esteja no registro.
        system = WithCloud(system, discovery.CloudDirectories);
        var catalog = prepared?.Catalog ?? appRules.Load();
        var policy = new ProtectionPolicy(system, catalog);

        var files = new Dictionary<string, AnnotatedFile>(StringComparer.OrdinalIgnoreCase);
        var count = 0;
        foreach (var entry in Candidates(discovery, fingerprint))
        {
            if (++count % CancellationCheckInterval == 0)
                ct.ThrowIfCancellationRequested();
            var path = entry.FullPath;
            if (!files.ContainsKey(path))
                files.Add(path, new AnnotatedFile(entry, policy.Evaluate(entry)));
        }

        var caches = cacheAreas ?? FindCacheAreas(discovery, policy, policy.Folders, ct);
        ct.ThrowIfCancellationRequested();
        return new ContextResult(system, catalog, policy, files, caches, watch.Elapsed);
    }

    private static IEnumerable<FileEntry> Candidates(DiscoverySnapshot discovery, FingerprintResult? fingerprint)
    {
        var fromDiscovery = discovery.LargestFiles.Concat(discovery.Notable);
        if (fingerprint is null)
            return fromDiscovery;
        return fromDiscovery
            .Concat(fingerprint.Duplicates.SelectMany(g => g.Copies).SelectMany(c => c.Paths))
            .Concat(fingerprint.Hardlinks.SelectMany(h => h.Paths))
            .Concat(fingerprint.Unverified.SelectMany(g => g.Files));
    }

    private static List<CacheArea> FindCacheAreas(DiscoverySnapshot discovery, ProtectionPolicy policy, KnownFolders folders, CancellationToken ct)
    {
        var areas = new List<CacheArea>();
        var patterns = policy.RecognizedRules.Concat(policy.OrphanRules).SelectMany(r => r.Caches.Select(p => (Rule: r, Pattern: p))).ToList();
        var count = 0;
        foreach (var (directory, total) in discovery.Directories)
        {
            if (++count % CancellationCheckInterval == 0)
                ct.ThrowIfCancellationRequested();
            foreach (var (rule, pattern) in patterns)
            {
                // A pasta pode casar com o padrão e ainda estar em área protegida (ex.: dentro da pasta de um app).
                if (pattern.IsMatchingDirectory(directory, folders) && policy.Evaluate(Path.Join(directory, "x"), FileAttributes.Normal) is { IsProtected: false })
                {
                    areas.Add(new CacheArea(rule.Id, rule.Name, directory, total));
                    break;
                }
            }
        }
        return [.. areas.OrderByDescending(a => a.Total.Bytes)];
    }
}
