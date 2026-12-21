using System.Diagnostics;
using WithK.Application.Abstractions;
using WithK.Application.Pipeline.Discovery;
using WithK.Application.Pipeline.Fingerprinting;
using WithK.Domain.Apps;
using WithK.Domain.Files;
using WithK.Domain.Protection;

namespace WithK.Application.Pipeline.Context;

/// <summary>
/// Terceira etapa do pipeline: captura o contexto do sistema e anota cada candidato (maiores arquivos, duplicatas,
/// hardlinks e grupos não verificados) com a decisão de proteção. Somente leitura.
/// </summary>
public sealed class ContextStage(ISystemContextProvider systemContext, IAppRuleSource appRules)
{
    private const int CancellationCheckInterval = 256;

    public Task<ContextResult> RunAsync(DiscoverySnapshot discovery, FingerprintResult? fingerprint = null, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(discovery);
        // Registro e lista de processos são síncronos: fora do thread da UI.
        return Task.Run(() => Analyze(discovery, fingerprint, cancellationToken), cancellationToken);
    }

    private ContextResult Analyze(DiscoverySnapshot discovery, FingerprintResult? fingerprint, CancellationToken ct)
    {
        var watch = Stopwatch.StartNew();
        var system = systemContext.Capture(ct);
        // Pastas com tag de nuvem vistas na varredura são protegidas mesmo que o provedor não esteja no registro.
        system = system with { SyncRoots = [.. system.SyncRoots, .. discovery.CloudDirectories.Select(d => new SyncRoot("provedor de nuvem", d))] };
        var catalog = appRules.Load();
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

        var caches = FindCacheAreas(discovery, policy, policy.Folders, ct);
        ct.ThrowIfCancellationRequested();
        return new ContextResult(system, catalog, policy, files, caches, watch.Elapsed);
    }

    private static IEnumerable<FileEntry> Candidates(DiscoverySnapshot discovery, FingerprintResult? fingerprint)
    {
        var fromDiscovery = (IEnumerable<FileEntry>)discovery.LargestFiles;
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
        var patterns = policy.RecognizedRules.SelectMany(r => r.Caches.Select(p => (Rule: r, Pattern: p))).ToList();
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
