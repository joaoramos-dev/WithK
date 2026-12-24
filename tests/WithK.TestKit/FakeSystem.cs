using WithK.Application.Abstractions;
using WithK.Application.Analysis;
using WithK.Application.Pipeline.Classification;
using WithK.Application.Pipeline.Context;
using WithK.Application.Pipeline.Discovery;
using WithK.Application.Pipeline.Fingerprinting;
using WithK.Domain.Apps;
using WithK.Domain.Classification;
using WithK.Domain.Files;
using WithK.Domain.Fingerprinting;
using WithK.Domain.Protection;

namespace WithK.TestKit;

/// <summary>Computador fictício completo, só em memória, para executar a análise inteira sem tocar no disco.</summary>
public sealed partial class FakeSystem : IFileSystemScanner, IFileIdentityReader, IContentHasher, IVolumeInfoProvider, ISystemContextProvider, IAppRuleSource, IFileUsageProbe
{
    private readonly List<FileEntry> _files = [];
    private readonly Dictionary<string, (ulong Id, int Content, FileEntry Entry)> _byPath = new(StringComparer.OrdinalIgnoreCase);

    public FakeClock Clock { get; } = new();

    public HashSet<string> InUse { get; } = new(StringComparer.OrdinalIgnoreCase);

    public List<ScanIssue> Issues { get; } = [];

    public SystemSnapshot Computer { get; set; } = SyntheticSystem.Create() with { InstalledApps = [new InstalledApp("App", null, null)], InstalledAppsComplete = true };

    /// <summary>Chamado antes de cada arquivo entregue pelo scanner.</summary>
    public Action? OnFile { get; set; }

    public int HashCount { get; private set; }

    /// <param name="content">Arquivos de mesmo tamanho e mesmo valor são cópias idênticas. Zero: conteúdo único.</param>
    public FakeSystem Add(string path, long size, int ageDays = 500, int content = 0)
    {
        var date = Clock.UtcNow.AddDays(-ageDays);
        var entry = new FileEntry(Path.GetDirectoryName(path)!, Path.GetFileName(path), size, date, date, date, FileAttributes.Normal);
        lock (_byPath)
        {
            _files.Add(entry);
            _byPath[path] = ((ulong)_files.Count, content == 0 ? -_files.Count : content, entry);
        }
        return this;
    }

    public AnalysisRunner CreateRunner() => new(
        new ContextStage(this, this), new DiscoveryStage(this, Clock), new FingerprintStage(this, this, this),
        new CacheMeasureStage(this), new ClassificationStage(this, this, Clock), Clock);

    public async IAsyncEnumerable<ScanEvent> ScanAsync(ScanRequest request, [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        await Task.CompletedTask;
        var entered = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var file in _files)
        {
            if (request.Roots.FirstOrDefault(r => PathScope.IsSameOrUnder(file.FullPath, r)) is not { } root || request.IsExcluded(file.Directory))
                continue;
            for (var d = file.Directory; d is not null && PathScope.IsSameOrUnder(d, root) && entered.Add(d); d = Path.GetDirectoryName(d))
                yield return new DirectoryEntered(d) { CreatedUtc = file.CreatedUtc };
            OnFile?.Invoke();
            cancellationToken.ThrowIfCancellationRequested();
            yield return new FileFound(file);
        }
        foreach (var issue in Issues.Where(i => request.Roots.Any(r => PathScope.IsSameOrUnder(i.Path, r))))
            yield return new IssueFound(issue);
    }

    public IdentityResult Read(string path)
    {
        if (!_byPath.TryGetValue(path, out var found))
            return IdentityResult.Fail(SkipReason.NotFound);
        var (id, _, entry) = found;
        return IdentityResult.Ok(new FileIdentity(1, id, 1, entry.Length, entry.LastWriteUtc));
    }

    public Task<HashResult> HashAsync(string path, FileIdentity expected, HashMode mode, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var content = _byPath[path].Content;
        lock (_files)
            HashCount++;
        return Task.FromResult(mode == HashMode.Partial
            ? new HashResult((ulong)content, null, null, null, 1, true)
            : new HashResult(null, FullHash(content), null, null, 1, true));
    }

    private static ContentHash FullHash(int content) => new(((uint)content).ToString("x8", null).PadLeft(64, '0'));

    public VolumeInfo Describe(string path) => new(path, VolumeKind.Fixed, "NTFS", LastAccessTracking.Disabled);

    public SystemSnapshot Capture(CancellationToken cancellationToken = default) => Computer;

    public AppRuleCatalog Load() => AppRuleCatalog.FromDefinitions(
    [
        new AppRuleDefinition("app", "App", 1, new AppMatch { Installed = ["App"], Processes = ["app"] }, [@"%APPDATA%\App\Cache"], [], "app.json"),
        new AppRuleDefinition("velho", "Editor Antigo", 1, new AppMatch { Installed = ["Editor Antigo"] }, [@"%LOCALAPPDATA%\EditorAntigo\Cache"], [], "velho.json"),
        new AppRuleDefinition("temp", "Temporários", 1, new AppMatch { Os = true }, ["%TEMP%"], [], "temp.json"),
    ]);

    public FileUsage Check(string path) => InUse.Contains(path) ? FileUsage.InUse : FileUsage.Free;

    /// <summary>Perfil pequeno com um exemplo de cada situação que a interface precisa mostrar.</summary>
    public static FakeSystem Typical()
    {
        const long MB = 1024 * 1024, GB = 1024 * MB;
        const string downloads = SyntheticSystem.Profile + @"\Downloads", videos = SyntheticSystem.Profile + @"\Videos", documents = SyntheticSystem.Profile + @"\Documents";
        var system = new FakeSystem()
            .Add(SyntheticSystem.Roaming + @"\App\Cache\data_1", 1800 * MB, 20)
            .Add(SyntheticSystem.Roaming + @"\App\Cache\data_2", 640 * MB, 12)
            .Add(SyntheticSystem.Roaming + @"\App\Cache\estado.db", 40 * MB, 3)
            .Add(SyntheticSystem.Local + @"\EditorAntigo\Cache\blob", 910 * MB, 420)
            .Add(SyntheticSystem.Temp + @"\instalacao-3f2a\pacote.cab", 730 * MB, 48)
            .Add(SyntheticSystem.Temp + @"\render_0042.tmp", 212 * MB, 60)
            .Add(SyntheticSystem.Temp + @"\sessao-aberta.tmp", 95 * MB, 60)
            .Add(downloads + @"\ubuntu-24.04-desktop-amd64.iso", 5700 * MB, 410)
            .Add(downloads + @"\Relatório anual, versão final (d'água).zip", 380 * MB, 90, content: 7)
            .Add(downloads + @"\Relatório anual, versão final (d'água) (1).zip", 380 * MB, 80, content: 7)
            .Add(downloads + @"\DriverSetup-v2.msi", 145 * MB, 500)
            .Add(videos + @"\Gravações\palestra-completa-sem-cortes-2023.mp4", 9 * GB, 700)
            .Add(documents + @"\Projetos antigos\levantamento\fotos-aereas.tif", 1300 * MB, 900)
            .Add(SyntheticSystem.Profile + @"\OldDumps\servico.dmp", 620 * MB, 300)
            .Add(SyntheticSystem.Profile + @"\ferramentas\conversor.exe", 610 * MB, 800);
        system.InUse.Add(SyntheticSystem.Temp + @"\sessao-aberta.tmp");
        system.Issues.Add(new ScanIssue(SyntheticSystem.Profile + @"\Privado", ScanIssueKind.AccessDenied, "Acesso negado."));
        return system;
    }
}

/// <summary>Repassa na hora, no mesmo thread.</summary>
public sealed class SyncProgress<T>(Action<T> handler) : IProgress<T>
{
    public void Report(T value) => handler(value);
}
