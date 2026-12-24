using System.Diagnostics;
using WithK.Application.Abstractions;
using WithK.Application.Pipeline.Context;
using WithK.Application.Pipeline.Discovery;
using WithK.Application.Pipeline.Fingerprinting;
using WithK.Domain.Apps;
using WithK.Domain.Classification;
using WithK.Domain.Files;
using WithK.Domain.Fingerprinting;
using WithK.Domain.Protection;
using WithK.Domain.Risk;

namespace WithK.Application.Pipeline.Classification;

/// <summary>
/// Etapas 4 e 5 do pipeline (risco e classificação): transforma os resultados anteriores em itens com categoria,
/// risco e confiança. Somente leitura: não seleciona e não remove nada.
/// </summary>
public sealed class ClassificationStage(IVolumeInfoProvider volumes, IFileUsageProbe usage, IClock clock)
{
    public Task<ClassificationResult> RunAsync(
        DiscoverySnapshot discovery,
        FingerprintResult? fingerprint,
        ContextResult context,
        IReadOnlyList<MeasuredItem> measured,
        ClassificationOptions? options = null,
        IProgress<UsageProgress>? progress = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(discovery);
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(measured);
        var run = new Run(discovery, fingerprint, context, measured, options ?? new ClassificationOptions(), volumes, usage, progress, clock.UtcNow, cancellationToken);
        // Milhares de avaliações e consultas síncronas ao Windows: fora do thread da UI.
        return Task.Run(run.Execute, cancellationToken);
    }

    private sealed class Run(
        DiscoverySnapshot discovery,
        FingerprintResult? fingerprint,
        ContextResult context,
        IReadOnlyList<MeasuredItem> measured,
        ClassificationOptions options,
        IVolumeInfoProvider volumes,
        IFileUsageProbe usage,
        IProgress<UsageProgress>? progress,
        DateTimeOffset now,
        CancellationToken ct)
    {
        private readonly CacheAreaIndex _areas = new(context.CacheAreas);
        // Um package.json perdido no perfil ou na raiz da unidade não transforma tudo em projeto.
        private readonly HashSet<string> _projects = new(discovery.ProjectDirectories.Where(d => !context.Policy.IsBroad(d)), StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, bool> _lastAccess = new(StringComparer.OrdinalIgnoreCase);
        private readonly HashSet<string> _seen = new(StringComparer.OrdinalIgnoreCase);
        private readonly List<ClassifiedItem> _items = [];

        public ClassificationResult Execute()
        {
            var watch = Stopwatch.StartNew();
            // A ordem garante que cada arquivo conte uma vez: caches, duplicados, hardlinks e depois o resto.
            foreach (var item in measured)
                AddMeasured(item);
            foreach (var group in fingerprint?.Duplicates ?? [])
                AddDuplicates(group);
            foreach (var set in fingerprint?.Hardlinks ?? [])
                AddHardlinks(set);
            foreach (var file in context.Files.Values)
                AddFile(file);
            AddAbandonedFolders();

            var (done, skipped) = CheckUsage();
            ct.ThrowIfCancellationRequested();

            var sorted = _items
                .OrderByDescending(i => i.RecoverableBytes)
                .ThenByDescending(i => i.Facts.SizeBytes)
                .ThenBy(i => i.Path, StringComparer.OrdinalIgnoreCase)
                .ToList();
            var open = sorted.Where(i => i.Confidence is not null).ToList();
            return new ClassificationResult(
                sorted,
                open.GroupBy(i => i.Category).ToDictionary(g => g.Key, Total),
                open.GroupBy(i => i.Confidence!.Value).ToDictionary(g => g.Key, Total),
                discovery.Cuts, done, skipped, watch.Elapsed);
        }

        private static ItemTotal Total(IEnumerable<ClassifiedItem> items) =>
            items.Aggregate(default(ItemTotal), (t, i) => new ItemTotal(t.Items + 1, t.Bytes + i.RecoverableBytes));

        private void AddMeasured(MeasuredItem m)
        {
            ct.ThrowIfCancellationRequested();
            var temporary = context.Policy.IsTemporaryRule(m.Area.RuleId);
            var facts = new ItemFacts
            {
                Path = m.Path,
                Kind = !m.IsFolder ? ItemKind.File : temporary ? ItemKind.TemporaryFolder : ItemKind.CacheFolder,
                Verdict = m.Verdict,
                SizeBytes = m.EligibleBytes,
                Stamp = m.Stamp,
                ActivityUtc = m.NewestActivityUtc,
                CreatedUtc = m.FolderCreatedUtc,
                IsTemporaryArea = temporary,
                IsThrowawayProfile = temporary && m.IsFolder && context.Policy.BrowserFoldersKnown && ThrowawayProfiles.IsMatch(Path.GetFileName(m.Path)),
                IsDiagnostics = RuleOf(m.Verdict)?.Diagnostics == true,
                IsReviewFirst = RuleOf(m.Verdict)?.ReviewFirst == true,
                FolderInUse = context.Policy.IsUsedByProcess(m.Path),
                OpenedBy = context.Policy.OpenerOf(m.Path),
                OwnerRunning = OwnerRunning(m.Verdict) || context.Policy.IsUsedByProcess(m.Path),
                OwnerProcessesKnown = RuleOf(m.Verdict)?.Match.Processes.Count > 0,
                FileKind = RuleOf(m.Verdict)?.Diagnostics == true ? FileKind.Dump : m.IsFolder ? FileKind.Other : FileKinds.Of(Path.GetFileName(m.Path)),
            };
            Add(facts, m.EligibleBytes, i => i with { FileCount = m.EligibleFiles, ProtectedFileCount = m.ProtectedFiles });
        }

        private void AddDuplicates(DuplicateGroup group)
        {
            ct.ThrowIfCancellationRequested();
            // Uma cópia em cache ou em pasta temporária pode sumir a qualquer momento: não garante o conteúdo das outras
            // e não entra no grupo. As de uma pasta de cache já estão no item da pasta; outras seguem como arquivo comum.
            var outside = group.Copies
                .Where(c => !c.Paths.Any(IsInArea))
                .Select(c => (Copy: c, Facts: c.Paths.Select(FactsOf).ToList()))
                .ToList();
            var copies = outside
                .Where(c => !c.Facts.Any(f => f.IsFromCatalog))
                .Select(c => (c.Copy, Facts: c.Facts.Select(f => f with { IsDuplicate = true }).ToList()))
                .ToList();
            if (copies.Count < 2)
                copies.Clear();
            foreach (var (copy, facts) in outside.Where(o => !copies.Any(c => ReferenceEquals(c.Copy, o.Copy))))
                AddPhysical(copy.Identity, facts, copy.Paths[0].Length, null);
            if (copies.Count == 0)
                return;

            // Referência: uma cópia que ficará de qualquer forma (protegida ou com links fora da análise); senão,
            // uma sem sinal de cópia; no empate, a mais antiga. É só uma sugestão: a escolha final é do usuário.
            var reference = copies
                .OrderBy(c => c.Facts.Any(f => f.Verdict.IsProtected) || !AllLinksKnown(c.Copy) ? 0
                    : c.Facts.Any(f => f.InDownloads || ClassificationEngine.HasCopyName(f.Path)) ? 2 : 1)
                .ThenBy(c => c.Copy.Paths.Min(p => p.ActivityUtc))
                .ThenBy(c => c.Facts[0].Path, StringComparer.OrdinalIgnoreCase)
                .First().Copy;

            foreach (var (copy, facts) in copies)
            {
                var isReference = ReferenceEquals(copy, reference);
                AddPhysical(copy.Identity, [.. facts.Select(f => f with { IsReferenceCopy = isReference })], copy.Paths[0].Length, group.Hash.ToString());
            }
        }

        private void AddHardlinks(HardlinkSet set)
        {
            if (set.Paths.Any(p => IsInArea(p) || _seen.Contains(p.FullPath)))
                return;
            AddPhysical(set.Identity, [.. set.Paths.Select(FactsOf)], set.Paths[0].Length, null);
        }

        /// <summary>Um conjunto de dados com um ou mais caminhos: o risco é o de todos eles juntos.</summary>
        private void AddPhysical(FileIdentity identity, List<ItemFacts> paths, long bytes, string? group)
        {
            foreach (var p in paths)
                _seen.Add(p.Path);
            // O caminho protegido, se houver, representa o conjunto.
            var main = paths.FirstOrDefault(p => p.Verdict.IsProtected) ?? paths[0];
            var others = paths.Where(p => !ReferenceEquals(p, main)).ToList();
            var allLinks = identity.LinkCount <= paths.Count;
            Add(main, allLinks ? bytes : 0, i => i with { Identity = identity, DuplicateGroup = group, OtherPaths = [.. others.Select(o => o.Path)] }, others);
        }

        private static bool AllLinksKnown(PhysicalCopy copy) => copy.Identity.LinkCount <= copy.Paths.Count;

        private void AddFile(AnnotatedFile file)
        {
            ct.ThrowIfCancellationRequested();
            // Dentro de um cache, só o que é protegido aparece à parte; o resto já está no item da pasta.
            if (_seen.Contains(file.Entry.FullPath) || (!file.Verdict.IsProtected && IsInArea(file.Entry)))
                return;
            Add(FactsOf(file.Entry), file.Entry.Length, i => i);
        }

        /// <summary>Pastas mais externas sem nenhuma atividade. Só informativas; o conteúdo delas não soma nos totais.</summary>
        private void AddAbandonedFolders()
        {
            if (discovery.Status != DiscoveryStatus.Completed)
                return; // com a varredura incompleta, a parte não lida pode ter atividade recente
            var t = options.Thresholds;
            var accepted = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var projectAncestors = new HashSet<string>(_projects.SelectMany(Ancestors), StringComparer.OrdinalIgnoreCase);
            foreach (var (dir, total) in discovery.Directories.OrderBy(d => d.Key.Length).ThenBy(d => d.Key, StringComparer.OrdinalIgnoreCase))
            {
                ct.ThrowIfCancellationRequested();
                if (total.Bytes < t.AbandonedFolderMinBytes || total.NewestActivityUtc is not { } newest || now - newest < t.Old)
                    continue;
                if (Ancestors(dir).Any(accepted.Contains) || context.Policy.IsBroad(dir) || projectAncestors.Contains(dir) || IsInProject(dir))
                    continue;
                var verdict = context.Policy.Evaluate(Path.Join(dir, "x"), FileAttributes.Normal);
                if (verdict.IsProtected || verdict.CatalogRuleId is not null || context.Policy.ContainsProtectedArea(dir))
                    continue;
                accepted.Add(dir);
                var facts = new ItemFacts { Path = dir, Kind = ItemKind.Folder, Verdict = verdict, SizeBytes = total.Bytes, ActivityUtc = newest, InDownloads = IsInDownloads(dir) };
                Add(facts, 0, i => i with { FileCount = total.Files });
            }
        }

        private void Add(ItemFacts facts, long bytes, Func<ClassifiedItem, ClassifiedItem> extra, List<ItemFacts>? otherPaths = null)
        {
            var item = extra(ClassifiedItem.Create(facts, options.Thresholds, now));
            if (otherPaths is { Count: > 0 })
            {
                item = item with
                {
                    Risks = [.. item.Risks
                        .Concat(otherPaths.SelectMany(o => RiskEngine.Factors(o, item.Category, options.Thresholds, now)))
                        .OrderByDescending(r => r.Level)
                        .DistinctBy(r => r.Code)],
                };
            }
            var own = item.Confidence is null ? 0 : bytes;
            _items.Add(item with { OwnBytes = own, RecoverableBytes = facts.IsReferenceCopy ? 0 : own });
        }

        private ItemFacts FactsOf(FileEntry e)
        {
            var path = e.FullPath;
            var verdict = context.Files.TryGetValue(path, out var known) ? known.Verdict : context.Policy.Evaluate(e);
            return new ItemFacts
            {
                Path = path,
                Kind = ItemKind.File,
                Verdict = verdict,
                SizeBytes = e.Length,
                Stamp = FileStamp.Of(e),
                ActivityUtc = e.ActivityUtc,
                LastAccessUtc = TracksLastAccess(path) ? e.LastAccessUtc : null,
                FolderActivityUtc = discovery.Status == DiscoveryStatus.Completed && discovery.Directories.TryGetValue(e.Directory, out var folder) && folder.Files > 1
                    ? folder.NewestActivityUtc : null,
                FileKind = FileKinds.Of(e.Name),
                IsTemporaryArea = verdict.CatalogRuleId is { } id && context.Policy.IsTemporaryRule(id),
                OwnerRunning = OwnerRunning(verdict),
                OwnerProcessesKnown = RuleOf(verdict)?.Match.Processes.Count > 0,
                InProject = IsInProject(e.Directory),
                InDownloads = IsInDownloads(path),
            };
        }

        /// <summary>
        /// Consulta o uso só dos arquivos que dependem disso: os que, livres, passariam de confiança baixa.
        /// Do maior para o menor, dentro do tempo permitido.
        /// </summary>
        private (int Done, int Skipped) CheckUsage()
        {
            var finalists = Enumerable.Range(0, _items.Count)
                .Where(n => _items[n] is { Facts.Kind: ItemKind.File, Confidence: Confidence.Moderate or Confidence.High })
                .OrderByDescending(n => _items[n].RecoverableBytes)
                .ToList();
            var watch = Stopwatch.StartNew();
            var done = 0;
            foreach (var n in finalists)
            {
                ct.ThrowIfCancellationRequested();
                if (watch.Elapsed >= options.UsageBudget)
                    break;
                var item = _items[n];
                // Hardlinks são o mesmo arquivo para o Windows: basta consultar um caminho.
                var facts = item.Facts with { Usage = usage.Check(item.Path) };
                var others = item.Risks.Where(r => r.Code is not RiskCodes.UsageUnverified);
                var risks = others.Concat(RiskEngine.Factors(facts, item.Category, options.Thresholds, now)).DistinctBy(r => r.Code);
                item = item with { Facts = facts, Risks = [.. risks] };
                _items[n] = item.Confidence is null ? item with { RecoverableBytes = 0, OwnBytes = 0 } : item;
                done++;
                progress?.Report(new UsageProgress(done, finalists.Count));
            }
            return (done, finalists.Count - done);
        }

        private AppRule? RuleOf(ProtectionVerdict verdict) => verdict.CatalogRuleId is { } id ? context.Policy.FindRule(id) : null;

        private bool OwnerRunning(ProtectionVerdict verdict) => RuleOf(verdict)?.IsRunning(context.System) == true;

        private bool IsInArea(FileEntry e) => _areas.Contains(e);

        private bool IsInProject(string directory) => _projects.Contains(directory) || Ancestors(directory).Any(_projects.Contains);

        private bool IsInDownloads(string path) => context.Policy.Folders.Downloads is { } downloads && PathScope.IsSameOrUnder(path, downloads);

        private bool TracksLastAccess(string path)
        {
            var root = Path.GetPathRoot(path) ?? path;
            if (!_lastAccess.TryGetValue(root, out var tracks))
                _lastAccess.Add(root, tracks = volumes.Describe(root).LastAccess == LastAccessTracking.Enabled);
            return tracks;
        }

        private static IEnumerable<string> Ancestors(string directory)
        {
            for (var p = Path.GetDirectoryName(directory); p is not null; p = Path.GetDirectoryName(p))
                yield return p;
        }
    }
}
