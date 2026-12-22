using WithK.Application.Abstractions;
using WithK.Application.Analysis;
using WithK.Application.Pipeline.Context;
using WithK.Domain.Classification;
using WithK.Domain.Cleanup;
using WithK.Domain.Files;
using WithK.Domain.Recommendations;

namespace WithK.Application.Cleanup;

/// <summary>
/// Última validação antes de mover: captura o sistema de novo e confere cada arquivo dos itens marcados. Não move,
/// não cria e não altera nada. O resultado diz exatamente o que sairia e o que não.
/// </summary>
public sealed class RemovalPlanner(
    ContextStage context,
    IFileSystemScanner scanner,
    IFileHolder holder,
    IFileIdentityReader identities,
    IVolumeInfoProvider volumes,
    IQuarantineStore quarantine,
    IClock clock)
{
    private readonly IFileSystemScanner _scanner = scanner;
    private readonly IFileIdentityReader _identities = identities;
    private readonly IVolumeInfoProvider _volumeInfo = volumes;
    private readonly IQuarantineStore _quarantine = quarantine;

    /// <param name="progress">Arquivos conferidos.</param>
    public Task<RemovalPlan> PlanAsync(AnalysisReport report, IReadOnlyCollection<ClassifiedItem> selected, IProgress<int>? progress = null, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(report);
        ArgumentNullException.ThrowIfNull(selected);
        return Task.Run(() => ExecuteAsync(report, selected, progress, cancellationToken), cancellationToken);
    }

    private async Task<RemovalPlan> ExecuteAsync(AnalysisReport report, IReadOnlyCollection<ClassifiedItem> selected, IProgress<int>? progress, CancellationToken ct)
    {
        var started = clock.UtcNow;
        var check = new RemovalCheck(holder, await context.PrepareAsync(report.Scope.CloudDirectories, ct).ConfigureAwait(false), report.Scope);
        var refused = new List<RefusedItem>();

        // As regras de seleção valem mesmo que a tela falhe em aplicá-las.
        var selection = new RemovalSelection(report.Items);
        foreach (var item in selected)
        {
            if (selection.Add(item) is not null)
                refused.Add(new RefusedItem(item, RemovalRefusal.NotSelectable));
        }

        var run = new Run(this, report, check, selection, progress);
        var planned = new List<PlannedItem>();
        // Duplicados do mesmo grupo ficam juntos: a cópia que fica é presa uma vez para todos.
        foreach (var item in selection.Items.OrderBy(i => i.DuplicateGroup, StringComparer.Ordinal).ThenByDescending(i => i.OwnBytes))
        {
            ct.ThrowIfCancellationRequested();
            var (plan, refusal) = await run.ItemAsync(item, ct).ConfigureAwait(false);
            if (plan is not null)
                planned.Add(plan);
            else
                refused.Add(new RefusedItem(item, refusal));
        }
        var id = started.ToString("yyyyMMdd-HHmmss", System.Globalization.CultureInfo.InvariantCulture) + "-" + Guid.NewGuid().ToString("N")[..6];
        // A validade conta do início: as primeiras conferências são as mais antigas.
        return new RemovalPlan(id, report.Scope, planned, refused, started);
    }

    private sealed class Run(RemovalPlanner owner, AnalysisReport report, RemovalCheck check, RemovalSelection selection, IProgress<int>? progress)
    {
        private readonly Dictionary<string, RemovalRefusal?> _volumes = new(StringComparer.OrdinalIgnoreCase);
        private readonly HashSet<string> _planned = new(StringComparer.OrdinalIgnoreCase);
        private int _checked;

        public async Task<(PlannedItem?, RemovalRefusal)> ItemAsync(ClassifiedItem item, CancellationToken ct)
        {
            if (Volume(item.Path) is { } volume)
                return (null, volume);
            if (check.IsOwnerRunning(item.Facts.Verdict.CatalogRuleId))
                return (null, RemovalRefusal.OwnerRunning);
            return item.Facts.Kind == ItemKind.File ? File(item) : await FolderAsync(item, ct).ConfigureAwait(false);
        }

        /// <summary>Todos os caminhos do mesmo arquivo saem juntos, ou nenhum sai: um que ficasse manteria o espaço ocupado.</summary>
        private (PlannedItem?, RemovalRefusal) File(ClassifiedItem item)
        {
            var copies = Array.Empty<PlannedFile>();
            if (item.DuplicateGroup is not null)
            {
                copies = [.. Copies(item)];
                if (copies.Length == 0)
                    return (null, RemovalRefusal.NoCopyLeft);
            }

            string[] paths = [item.Path, .. item.OtherPaths];
            var files = new List<PlannedFile>();
            foreach (var path in paths)
            {
                // A listagem de um hardlink pode trazer datas antigas: quando há identidade, ela decide.
                var held = check.Hold(path, item.Identity is null ? item.Facts.Stamp : null, item.Identity, paths.Length, item.Facts.Verdict.CatalogRuleId);
                if (held.File is not { } file)
                    return (null, held.Refusal!.Value);
                using (file)
                    files.Add(new PlannedFile(path, file.Stamp, file.Identity));
                Count();
            }
            if (files.Any(f => _planned.Contains(f.Path)))
                return (null, RemovalRefusal.NothingToMove);
            _planned.UnionWith(files.Select(f => f.Path));
            return (new PlannedItem(item, files, [], copies), default);
        }

        /// <summary>Cópias não marcadas que continuam como a análise as viu. As de cache podem sumir e não contam.</summary>
        private IEnumerable<PlannedFile> Copies(ClassifiedItem item)
        {
            foreach (var copy in report.Items.Where(i => i.DuplicateGroup == item.DuplicateGroup && !selection.Contains(i) && !i.Facts.IsFromCatalog && !QuarantineArea.Contains(i.Path)))
            {
                if (copy.Identity is { } seen && item.Identity is { } own && seen.PhysicalKey != own.PhysicalKey
                    && owner._identities.Read(copy.Path).Identity is { } now && now.SameContentStamp(seen))
                    yield return new PlannedFile(copy.Path, copy.Facts.Stamp ?? default, seen);
            }
        }

        private async Task<(PlannedItem?, RemovalRefusal)> FolderAsync(ClassifiedItem item, CancellationToken ct)
        {
            if (!report.Scope.Contains(item.Path))
                return (null, RemovalRefusal.OutOfScope);
            // Outras pastas da lista dentro desta são itens próprios: só saem se também estiverem marcadas.
            var nested = report.Items.Where(i => i.Facts.Kind is not ItemKind.File && !ReferenceEquals(i, item)
                && !string.Equals(i.Path, item.Path, StringComparison.OrdinalIgnoreCase) && PathScope.IsSameOrUnder(i.Path, item.Path) && i.Facts.IsFromCatalog).Select(i => i.Path);
            // O que surgiu depois da medição não foi visto pelo usuário. Pasta com data inválida: vale o fim da análise.
            var newest = item.Facts.ActivityUtc < report.Summary.CompletedUtc ? item.Facts.ActivityUtc : report.Summary.CompletedUtc;

            var files = new List<PlannedFile>();
            var kept = new List<KeptFile>();
            await foreach (var ev in owner._scanner.ScanAsync(new ScanRequest([item.Path], exclusions: [.. report.Scope.Exclusions, .. nested]), ct).ConfigureAwait(false))
            {
                if (ev is not FileFound { Entry: var entry } || _planned.Contains(entry.FullPath))
                    continue;
                Count();
                var path = entry.FullPath;
                if (entry.ActivityUtc > newest)
                {
                    kept.Add(new KeptFile(path, RemovalRefusal.Changed));
                    continue;
                }
                var held = check.Hold(path, FileStamp.Of(entry), null, 1, item.Facts.Verdict.CatalogRuleId);
                if (held.File is { } file)
                {
                    using (file)
                        files.Add(new PlannedFile(path, file.Stamp, file.Identity));
                }
                else if (held.Refusal == RemovalRefusal.InUse)
                {
                    // Um arquivo aberto indica que algum programa usa a pasta: tirar o resto poderia quebrá-lo.
                    return (null, RemovalRefusal.InUse);
                }
                else
                {
                    kept.Add(new KeptFile(path, held.Refusal!.Value));
                }
            }
            ct.ThrowIfCancellationRequested();
            if (files.Count == 0)
                return (null, kept.Count == 0 ? RemovalRefusal.NotFound : RemovalRefusal.NothingToMove);
            _planned.UnionWith(files.Select(f => f.Path));
            return (new PlannedItem(item, files, kept, []), default);
        }

        /// <summary>Só unidades fixas em NTFS ou ReFS garantem mover pelo arquivo aberto, com permissões e identidade.</summary>
        private RemovalRefusal? Volume(string path)
        {
            if (Path.GetPathRoot(path) is not { Length: > 0 } root)
                return RemovalRefusal.VolumeNotSupported;
            if (!_volumes.TryGetValue(root, out var refusal))
            {
                refusal = owner._volumeInfo.Describe(root) is { Kind: VolumeKind.Fixed, FileSystem: "NTFS" or "ReFS" }
                    ? owner._quarantine.Check(root)
                    : RemovalRefusal.VolumeNotSupported;
                _volumes.Add(root, refusal);
            }
            return refusal;
        }

        private void Count() => progress?.Report(++_checked);
    }
}
