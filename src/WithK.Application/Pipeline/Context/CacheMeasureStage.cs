using WithK.Application.Abstractions;
using WithK.Application.Pipeline.Discovery;
using WithK.Domain.Files;
using WithK.Domain.Protection;

namespace WithK.Application.Pipeline.Context;

/// <summary>
/// Conteúdo medido de uma pasta de cache, ou de um item de primeiro nível em %TEMP%. Ao contrário de
/// <see cref="CacheArea.Total"/>, separa o que é elegível do que é protegido individualmente.
/// </summary>
public sealed record MeasuredItem(
    CacheArea Area,
    string Path,
    bool IsFolder,
    ProtectionVerdict Verdict,
    long EligibleBytes,
    long EligibleFiles,
    long ProtectedFiles,
    DateTimeOffset NewestActivityUtc)
{
    /// <summary>Só quando o item é um arquivo.</summary>
    public FileStamp? Stamp { get; init; }

    /// <summary>
    /// Criação da pasta de primeiro nível em %TEMP%. A dos arquivos não serve: navegadores copiam para o perfil
    /// arquivos com a data original, de anos atrás.
    /// </summary>
    public DateTimeOffset? FolderCreatedUtc { get; init; }
}

/// <summary>
/// Percorre de novo só as pastas de cache reconhecidas e avalia cada arquivo com a política de proteção.
/// Vale esta segunda leitura; diferenças em relação à varredura não são erro. Somente leitura.
/// </summary>
public sealed class CacheMeasureStage(IFileSystemScanner scanner)
{
    public async Task<IReadOnlyList<MeasuredItem>> RunAsync(DiscoverySnapshot discovery, ContextResult context, IProgress<long>? progress = null, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(discovery);
        ArgumentNullException.ThrowIfNull(context);
        if (context.CacheAreas.Count == 0)
            return [];

        var policy = context.Policy;
        var areas = context.CacheAreas.ToDictionary(a => a.Directory, StringComparer.OrdinalIgnoreCase);
        var items = new Dictionary<string, Accumulator>(StringComparer.OrdinalIgnoreCase);

        var created = new Dictionary<string, DateTimeOffset>(StringComparer.OrdinalIgnoreCase);

        long measured = 0;
        await foreach (var ev in scanner.ScanAsync(new ScanRequest([.. areas.Keys], exclusions: discovery.Exclusions), cancellationToken).ConfigureAwait(false))
        {
            switch (ev)
            {
                case FileFound { Entry: var entry } when Locate(entry.FullPath) is { } item:
                    item.Add(entry, policy.Evaluate(entry));
                    progress?.Report(++measured);
                    break;
                // Só anota a data: uma pasta vazia não vira item.
                case DirectoryEntered { CreatedUtc: { Year: >= 1980 } date } d
                    when Path.GetDirectoryName(d.Path) is { } parent && areas.TryGetValue(parent, out var area) && policy.IsTemporaryRule(area.RuleId):
                    created[d.Path] = date;
                    break;
                // Parte não lida: a pasta nunca é tratada como parada.
                case IssueFound { Issue: { Kind: not (ScanIssueKind.LinkNotFollowed or ScanIssueKind.CloudDirectoryNotEntered) } issue }
                    when Locate(issue.Path) is { } item:
                    item.MarkUnread();
                    break;
            }
        }
        cancellationToken.ThrowIfCancellationRequested();

        return [.. items.Select(i => i.Value.ToItem() with { FolderCreatedUtc = created.TryGetValue(i.Key, out var date) ? date : null }).OrderByDescending(i => i.EligibleBytes).ThenBy(i => i.Path, StringComparer.OrdinalIgnoreCase)];

        Accumulator? Locate(string path)
        {
            // Sobe até a pasta de cache mais próxima.
            var child = path;
            for (var dir = path; dir is not null; child = dir, dir = Path.GetDirectoryName(dir))
            {
                if (!areas.TryGetValue(dir, out var area))
                    continue;
                // %TEMP% reúne coisas sem relação entre si: cada arquivo ou pasta de primeiro nível é um item.
                var split = policy.IsTemporaryRule(area.RuleId);
                var key = split ? child : dir;
                if (!items.TryGetValue(key, out var item))
                    items.Add(key, item = new Accumulator(area, key));
                item.IsFolder |= !split || !string.Equals(key, path, StringComparison.OrdinalIgnoreCase);
                return item;
            }
            return null;
        }
    }

    private sealed class Accumulator(CacheArea area, string path)
    {
        private long _eligibleBytes, _eligibleFiles, _protectedFiles;
        private DateTimeOffset _newest = DateTimeOffset.MinValue;
        private ProtectionVerdict? _eligible, _protected;
        private FileStamp? _stamp;

        public bool IsFolder { get; set; }

        public void Add(FileEntry entry, ProtectionVerdict verdict)
        {
            // Arquivos protegidos também contam como atividade.
            if (entry.ActivityUtc > _newest)
                _newest = entry.ActivityUtc;
            if (verdict.IsProtected || entry.IsReparsePoint)
            {
                _protectedFiles++;
                _protected ??= verdict.IsProtected ? verdict : ProtectionVerdict.Protect(ProtectionRules.PathSafety, "Link: nunca é seguido.");
                return;
            }
            _eligible ??= verdict;
            _stamp = FileStamp.Of(entry);
            _eligibleFiles++;
            _eligibleBytes += entry.Length;
        }

        public void MarkUnread() => _newest = DateTimeOffset.MaxValue;

        public MeasuredItem ToItem() => new(
            area, path, IsFolder,
            _eligible ?? _protected ?? ProtectionVerdict.Protect(ProtectionRules.PathSafety, "Não foi possível ler o conteúdo."),
            _eligibleBytes, _eligibleFiles, _protectedFiles, _newest) { Stamp = IsFolder ? null : _stamp };
    }
}
