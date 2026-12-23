using System.Security.Cryptography;
using WithK.Application.Abstractions;
using WithK.Application.Analysis;
using WithK.Application.Cleanup;
using WithK.Application.Pipeline.Classification;
using WithK.Application.Pipeline.Context;
using WithK.Application.Pipeline.Discovery;
using WithK.Application.Pipeline.Fingerprinting;
using WithK.Domain.Apps;
using WithK.Domain.Classification;
using WithK.Domain.Cleanup;
using WithK.Domain.Files;
using WithK.Domain.Fingerprinting;
using WithK.Domain.Protection;
using WithK.Infrastructure.Cleanup;
using WithK.Infrastructure.FileSystem;
using WithK.Infrastructure.Fingerprinting;
using WithK.Infrastructure.Windows;
using WithK.TestKit;

namespace WithK.Infrastructure.Tests.Cleanup;

/// <summary>Simula o encerramento do processo: nenhuma camada trata esta exceção.</summary>
internal sealed class CrashException : Exception;

/// <summary>
/// Análise e remoção com os componentes reais, dentro de uma pasta de teste. A quarentena também fica nela, e só o
/// contexto do sistema é fictício. Os ganchos permitem agir exatamente entre duas etapas.
/// </summary>
internal sealed class RemovalRig : IDisposable, ISystemContextProvider, IAppRuleSource, IDriveSpaceProvider
{
    private readonly FileHolder _holder = new();
    private readonly FileSystemScanner _scanner = new();
    private readonly FakeSystem _fake = new();

    public RemovalRig(SandboxBuilder? box = null)
    {
        Box = box ?? new SandboxBuilder();
        Root = Box.Dir("disco");
        Computer = new SystemSnapshot
        {
            Folders = new KnownFolders
            {
                RoamingAppData = Path.Join(Root, "Roaming"),
                LocalAppData = Path.Join(Root, "Local"),
                Temp = Path.Join(Root, @"Local\Temp"),
                Documents = Path.Join(Root, "Documentos"),
            },
            InstalledApps = [new InstalledApp("App", null, null)],
            InstalledAppsComplete = true,
        };
        Store = new QuarantineStore(_ => Box.Root);
        Journal = new OperationJournal(new AppDataPaths(Box.PathOf("dados")));
    }

    public SandboxBuilder Box { get; }

    public string Root { get; }

    public FakeClock Clock => _fake.Clock;

    public SystemSnapshot Computer { get; set; }

    public QuarantineStore Store { get; }

    public OperationJournal Journal { get; }

    /// <summary>Antes de prender um arquivo.</summary>
    public Action<string, HoldMode>? OnHold { get; set; }

    /// <summary>Com o arquivo preso e já validado, logo antes de renomear.</summary>
    public Action<string>? OnMove { get; set; }

    /// <summary>Com o arquivo da quarentena preso e já validado, logo antes de apagar.</summary>
    public Action<string>? OnDelete { get; set; }

    /// <summary>Antes de gravar uma entrada no registro.</summary>
    public Action<OperationEntry>? OnWrite { get; set; }

    /// <summary>Antes de criar o registro de uma operação.</summary>
    public Action? OnCreateLog { get; set; }

    /// <summary>Antes de gravar o fim de uma operação.</summary>
    public Action? OnStatus { get; set; }

    /// <summary>Antes de ler o conteúdo de um arquivo preso.</summary>
    public Action<string>? OnHash { get; set; }

    /// <summary>Troca a resposta do Windows depois de renomear.</summary>
    public Func<RemovalRefusal?, RemovalRefusal?>? AfterMove { get; set; }

    /// <summary>
    /// A análise não pergunta ao Windows quem usa cada arquivo, o que leva dezenas de milissegundos por arquivo. Só para
    /// testes com milhares de análises que não tratam disso; a remoção continua conferindo ao prender o arquivo.
    /// </summary>
    public bool SkipUsage { get; init; }

    public AnalysisReport Report { get; private set; } = null!;

    public string Quarantine => Box.PathOf(@".withk\quarantine");

    private ContextStage Context => new(this, this);

    private Hooks Hooked => new(this);

    public string PathOf(string relative) => Path.Join(Root, relative);

    public string File(string relative, int size = 100, int age = 400, byte fill = 1) => Box.File(Path.Join("disco", relative), size, age, fill);

    public async Task<AnalysisReport> AnalyzeAsync(params string[] exclusions)
    {
        var volumes = new VolumeInfoProvider();
        var runner = new AnalysisRunner(
            Context, new DiscoveryStage(_scanner, Clock), new FingerprintStage(new FileIdentityReader(), new ContentHasher(), volumes),
            new CacheMeasureStage(_scanner), new ClassificationStage(volumes, SkipUsage ? new NeverInUse() : new SettledUsage(), Clock), Clock);
        return Report = await runner.RunAsync(new ScanRequest([Root], exclusions: [.. exclusions.Select(PathOf)]));
    }

    public ClassifiedItem Item(string relative) => Assert.Single(Report.Items, i => i.Path == PathOf(relative));

    public Task<RemovalPlan> PlanAsync(params string[] items) => PlanAsync(Report, [.. items.Select(Item)]);

    public Task<RemovalPlan> PlanAsync(AnalysisReport report, params ClassifiedItem[] items) =>
        new RemovalPlanner(Context, _scanner, Hooked, new FileIdentityReader(), new VolumeInfoProvider(), Store, Clock).PlanAsync(report, items);

    /// <summary>Por quanto tempo a remoção confia na foto do sistema.</summary>
    public TimeSpan ContextValidity { get; set; } = TimeSpan.FromSeconds(30);

    public Task<OperationRecord> ExecuteAsync(RemovalApproval approval, IProgress<OperationProgress>? progress = null, CancellationToken ct = default) =>
        new RemovalExecutor(Context, Hooked, Store, Hooked, Clock) { ContextValidity = ContextValidity }.ExecuteAsync(approval, progress, ct);

    public Task<OperationRecord> ExecuteAsync(RemovalPlan plan, IProgress<OperationProgress>? progress = null, CancellationToken ct = default) =>
        ExecuteAsync(RemovalApproval.Grant(plan, lowConfidenceAccepted: true, Clock.UtcNow) ?? throw new InvalidOperationException("Nada a mover: " + string.Join(", ", plan.Refused.Select(r => $"{r.Item.Path} {r.Reason} (uso {r.Item.Facts.Usage}, regra {r.Item.Facts.Verdict.RuleId})"))), progress, ct);

    public async Task<OperationRecord> RemoveAsync(params string[] items) => await ExecuteAsync(await PlanAsync(items));

    public QuarantineCatalog Catalog => new(Hooked, Store, this);

    public OperationRecovery Recovery => new(Context, Hooked, new FileIdentityReader(), Store, Hooked, Catalog);

    public QuarantinePurger Purger => new(Hooked, new FileIdentityReader(), Store, Hooked, Catalog, this, Clock);

    public async Task<PurgePlan> PurgePlanAsync() => await Purger.PlanAsync((await Catalog.LoadAsync()).Items);

    public Task<PurgePlan> PurgePlanWithoutHooksAsync()
    {
        OnHash = null;
        return PurgePlanAsync();
    }

    public Task<PurgeResult> PurgeAsync(PurgePlan plan, IProgress<OperationProgress>? progress = null, CancellationToken ct = default) =>
        Purger.ExecuteAsync(PurgeApproval.Grant(plan, permanentAccepted: true, lastCopiesAccepted: true, Clock.UtcNow) ?? throw new InvalidOperationException("Nada a apagar: " + string.Join(", ", plan.Refused.Select(r => $"{r.Source} {r.Reason}"))), progress, ct);

    /// <summary>Só o volume da pasta de teste: a quarentena de verdade nunca é lida.</summary>
    public IReadOnlyList<DriveSpace> FixedDrives() => Unplugged ? [] : [new(Path.GetPathRoot(Root)!, null, 1000, 500)];

    public bool Unplugged { get; set; }

    /// <summary>
    /// Conteúdo de tudo o que existe, onde quer que esteja, fora os registros do WithK. Comparar antes e depois prova
    /// que nenhum dado se perdeu nem foi duplicado.
    /// </summary>
    public IReadOnlyList<string> Contents() =>
        [.. new[] { Root, Quarantine }.Where(Directory.Exists)
            .SelectMany(d => Directory.EnumerateFiles(d, "*", SearchOption.AllDirectories))
            .Where(f => Path.GetFileName(f) != "manifest.jsonl")
            .Select(f => { using var s = new FileStream(f, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete); return Convert.ToHexString(SHA256.HashData(s)); })
            .Order(StringComparer.Ordinal)];

    public SystemSnapshot Capture(CancellationToken cancellationToken = default) => Computer;

    public AppRuleCatalog Load() => _fake.Load();

    public void Dispose() => Box.Dispose();

    /// <summary>
    /// O antivírus pode abrir por instantes um arquivo recém-criado. A análise o trataria como em uso, com razão, e o
    /// teste não teria o que mover. Aqui só um arquivo que continua aberto conta como em uso.
    /// </summary>
    private sealed class SettledUsage : IFileUsageProbe
    {
        private readonly FileUsageProbe _probe = new();

        public FileUsage Check(string path)
        {
            var usage = _probe.Check(path);
            for (var i = 0; usage == FileUsage.InUse && i < 20; i++)
            {
                Thread.Sleep(100);
                usage = _probe.Check(path);
            }
            return usage;
        }
    }

    private sealed class NeverInUse : IFileUsageProbe
    {
        public FileUsage Check(string path) => FileUsage.Free;
    }

    private sealed class Hooks(RemovalRig rig) : IFileHolder, IOperationJournal
    {
        public HoldResult Hold(string path, HoldMode mode)
        {
            rig.OnHold?.Invoke(path, mode);
            var held = rig._holder.Hold(path, mode);
            return held.File is { } file ? HoldResult.Ok(new Held(rig, file)) : held;
        }

        public IDisposable? TryLock() => rig.Journal.TryLock();

        public IOperationLog Create(string id, DateTimeOffset startedUtc)
        {
            rig.OnCreateLog?.Invoke();
            return new Log(rig, rig.Journal.Create(id, startedUtc));
        }

        public void Import(OperationRecord record)
        {
            foreach (var entry in record.Entries)
                rig.OnWrite?.Invoke(entry);
            rig.Journal.Import(record);
        }

        public IOperationLog Append(string id) => new Log(rig, rig.Journal.Append(id));

        public IReadOnlyList<string> List() => rig.Journal.List();

        public OperationRecord? Load(string id) => rig.Journal.Load(id);
    }

    private sealed class Log(RemovalRig rig, IOperationLog inner) : IOperationLog
    {
        public void Write(OperationEntry entry)
        {
            rig.OnWrite?.Invoke(entry);
            inner.Write(entry);
        }

        public void Write(OperationStatus status)
        {
            rig.OnStatus?.Invoke();
            inner.Write(status);
        }

        public void Dispose() => inner.Dispose();
    }

    private sealed class Held(RemovalRig rig, IHeldFile inner) : IHeldFile
    {
        public string FinalPath => inner.FinalPath;

        public FileStamp Stamp => inner.Stamp;

        public FileIdentity Identity => inner.Identity;

        public FileAttributes Attributes => inner.Attributes;

        public ContentHash ComputeHash(IProgress<long>? bytesRead, CancellationToken cancellationToken)
        {
            rig.OnHash?.Invoke(inner.FinalPath);
            return inner.ComputeHash(bytesRead, cancellationToken);
        }

        public RemovalRefusal? MoveTo(string destination)
        {
            rig.OnMove?.Invoke(destination);
            var result = inner.MoveTo(destination);
            return rig.AfterMove is { } change ? change(result) : result;
        }

        public RemovalRefusal? Delete()
        {
            rig.OnDelete?.Invoke(inner.FinalPath);
            return inner.Delete();
        }

        public void Dispose() => inner.Dispose();
    }
}
