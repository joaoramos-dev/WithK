using WithK.Application.Abstractions;
using WithK.Application.Pipeline.Classification;
using WithK.Application.Pipeline.Context;
using WithK.Application.Pipeline.Discovery;
using WithK.Application.Pipeline.Fingerprinting;
using WithK.Domain.Apps;
using WithK.Domain.Classification;
using WithK.Domain.Files;
using WithK.Domain.Fingerprinting;
using WithK.Domain.Protection;
using WithK.Domain.Risk;
using WithK.TestKit;
using static WithK.TestKit.SyntheticSystem;

namespace WithK.Application.Tests.Classification;

/// <summary>Discovery, contexto, medição e classificação encadeados sobre um sistema fictício, sem tocar no disco.</summary>
public class ClassificationStageTests
{
    private const string Downloads = @"C:\Users\u\Downloads";
    private const string Cache = Roaming + @"\App\Cache";
    private static readonly DateTimeOffset Now = FakeClock.DefaultStart;

    private sealed class Fakes(SystemSnapshot system) : ISystemContextProvider, IAppRuleSource, IVolumeInfoProvider, IFileUsageProbe
    {
        public List<string> Checked { get; } = [];
        public HashSet<string> InUse { get; } = [];

        public SystemSnapshot Capture(CancellationToken cancellationToken = default) => system;

        public AppRuleCatalog Load() => AppRuleCatalog.FromDefinitions(
        [
            new AppRuleDefinition("app", "App", 1, new AppMatch { Installed = ["App"], Processes = ["app"] }, [@"%APPDATA%\App\Cache"], [], "app.json"),
            new AppRuleDefinition("temp", "Temporários", 1, new AppMatch { Os = true }, ["%TEMP%"], [], "temp.json"),
        ]);

        public VolumeInfo Describe(string path) => new(path, VolumeKind.Fixed, "NTFS", LastAccessTracking.Disabled);

        public FileUsage Check(string path)
        {
            Checked.Add(path);
            return InUse.Contains(path) ? FileUsage.InUse : FileUsage.Free;
        }
    }

    /// <summary>Devolve só o que está dentro das raízes pedidas, como o scanner real.</summary>
    private sealed class TreeScanner(IReadOnlyList<FileEntry> files) : IFileSystemScanner
    {
        public IAsyncEnumerable<ScanEvent> ScanAsync(ScanRequest request, CancellationToken cancellationToken = default)
        {
            var inside = files.Where(f => request.Roots.Any(r => PathScope.IsSameOrUnder(f.FullPath, r)) && !request.IsExcluded(f.Directory)).ToList();
            var dirs = inside.SelectMany(f => Up(f.Directory)).Where(d => request.Roots.Any(r => PathScope.IsSameOrUnder(d, r))).Distinct();
            return new FakeFileSystemScanner([.. dirs.Select(d => new DirectoryEntered(d) { CreatedUtc = Now.AddHours(-3) }), .. inside.Select(f => new FileFound(f))]).ScanAsync(request, cancellationToken);
        }

        private static IEnumerable<string> Up(string? d)
        {
            for (; d is not null; d = Path.GetDirectoryName(d))
                yield return d;
        }
    }

    private static FileEntry Entry(string path, long size = 1000, int age = 500)
    {
        var date = Now.AddDays(-age);
        return new(Path.GetDirectoryName(path)!, Path.GetFileName(path), size, date, date, date, FileAttributes.Normal);
    }

    private static PhysicalCopy Copy(ulong id, params FileEntry[] paths) => CopyWithLinks(id, (uint)paths.Length, paths);

    private static PhysicalCopy CopyWithLinks(ulong id, uint links, params FileEntry[] paths) =>
        new(new FileIdentity(1, id, links, paths[0].Length, paths[0].LastWriteUtc), paths);

    private static FingerprintResult Fingerprint(PhysicalCopy[][] groups, params HardlinkSet[] links) =>
        new(FingerprintStatus.Completed, TimeSpan.Zero,
            [.. groups.Select((g, i) => new DuplicateGroup(g[0].Paths[0].Length, new ContentHash(new string((char)('a' + i), 64)), g))],
            links, [], [], 0, 0, 0, 0);

    private static async Task<(ClassificationResult Result, Fakes Fakes)> Run(
        FileEntry[] files, FingerprintResult? fingerprint = null, Action<Fakes>? setup = null, ClassificationOptions? options = null,
        bool installed = true, bool running = false, RunningProcess[]? processes = null, bool complete = true, IReadOnlyList<string>? exclusions = null, int perKind = 1000)
    {
        var fakes = new Fakes(Create() with
        {
            InstalledApps = installed ? [new InstalledApp("App", null, null)] : [],
            Processes = processes ?? (running ? [new RunningProcess("app", null)] : []),
            InstalledAppsComplete = complete,
        });
        setup?.Invoke(fakes);
        var scanner = new TreeScanner(files);
        var clock = new FakeClock();
        var contextStage = new ContextStage(fakes, fakes);
        var prepared = await contextStage.PrepareAsync();
        var discovery = await new DiscoveryStage(scanner, clock).RunAsync(new ScanRequest([@"C:\", @"D:\"], exclusions: exclusions),
            options: new DiscoveryOptions { CandidateFilter = prepared.IsCandidate, CandidatesPerKind = perKind });
        var context = await contextStage.RunAsync(discovery, fingerprint, prepared);
        var measured = await new CacheMeasureStage(scanner).RunAsync(discovery, context);
        var result = await new ClassificationStage(fakes, fakes, clock).RunAsync(discovery, fingerprint, context, measured, options);
        return (result, fakes);
    }

    private static ClassifiedItem Item(ClassificationResult r, string path) => Assert.Single(r.Items, i => i.Path == path);

    [Fact]
    public async Task Cache_folder_is_one_item_with_only_the_eligible_bytes()
    {
        var (r, _) = await Run([Entry(Cache + @"\a", 700), Entry(Cache + @"\sub\b", 300), Entry(Cache + @"\dados.db", 5000)]);
        var item = Item(r, Cache);
        Assert.Equal((ItemCategory.Cache, Confidence.High), (item.Category, item.Confidence));
        Assert.Equal((1000L, 2L, 1L), (item.RecoverableBytes, item.FileCount, item.ProtectedFileCount));
        Assert.Null(Item(r, Cache + @"\dados.db").Confidence);
        Assert.Equal(new ItemTotal(1, 1000), r.ByCategory[ItemCategory.Cache]);
    }

    [Fact]
    public async Task Cache_of_a_running_app_is_low_and_of_a_missing_app_is_moderate()
    {
        FileEntry[] files = [Entry(Cache + @"\a")];
        Assert.Equal(Confidence.Low, Item((await Run(files, running: true)).Result, Cache).Confidence);
        var orphan = Item((await Run(files, installed: false)).Result, Cache);
        Assert.Equal((ItemCategory.Orphan, Confidence.Moderate), (orphan.Category, orphan.Confidence));
        Assert.DoesNotContain((await Run(files, installed: false, complete: false)).Result.Items, i => i.IsSelectable);
    }

    [Fact]
    public async Task Throwaway_profile_is_suggested_only_when_no_browser_can_be_using_it()
    {
        const string profile = Temp + @"\puppeteer_dev_chrome_profile-0PicF7";
        FileEntry[] files = [Entry(profile + @"\Default\Cache\data_1", 400, age: 2), Entry(profile + @"\Local State.json", 9, age: 2), Entry(Temp + @"\outra-pasta\a", 400, age: 2)];
        async Task<ClassificationResult> With(params RunningProcess[] open) => (await Run(files, processes: open)).Result;
        static RunningProcess Browser(string? folder) => new("msedge", null) { ArgumentsRead = true, DataDirectory = folder };

        var unused = await With(Browser(null), Browser(Temp + @"\puppeteer_dev_chrome_profile-OutroX"));
        Assert.Equal((ItemCategory.Temporary, Confidence.Moderate, 400L), (Item(unused, profile).Category, Item(unused, profile).Confidence, Item(unused, profile).RecoverableBytes));
        Assert.Equal(Confidence.Low, Item(unused, Temp + @"\outra-pasta").Confidence);

        Assert.Equal(Confidence.Low, Item(await With(Browser(profile)), profile).Confidence);
        // Um navegador que não deixa ler a pasta dele pode ser o dono deste perfil.
        Assert.Equal(Confidence.Low, Item(await With(new RunningProcess("chrome", null)), profile).Confidence);
    }

    [Fact]
    public async Task Profile_age_comes_from_the_folder_and_origin_from_the_open_browser()
    {
        // O navegador copia para o perfil arquivos com a data original, de anos atrás.
        const string profile = Temp + @"\puppeteer_dev_chrome_profile-0PicF7";
        FileEntry[] files = [Entry(profile + @"\Default\antigo", 400, age: 1500), Entry(profile + @"\Default\novo", 9, age: 0), Entry(Cache + @"\a", 700)];
        var browser = new RunningProcess("msedge", null) { ArgumentsRead = true, DataDirectory = profile, OpenedBy = "ferramenta" };
        var used = (await Run(files, processes: [browser])).Result;
        Assert.Equal((Now.AddHours(-3), "ferramenta"), (Item(used, profile).Facts.CreatedUtc, Item(used, profile).Facts.OpenedBy));
        Assert.Null(Item(used, Cache).Facts.CreatedUtc);

        var idle = (await Run(files)).Result;
        Assert.Null(Item(idle, profile).Facts.OpenedBy);
    }

    [Fact]
    public async Task Cache_inside_the_data_folder_of_an_open_program_is_low() =>
        Assert.Equal(Confidence.Low, Item((await Run([Entry(Cache + @"\a")], processes: [new RunningProcess("outro-nome", null) { ArgumentsRead = true, DataDirectory = Roaming + @"\App" }])).Result, Cache).Confidence);

    [Fact]
    public async Task Excluded_folders_are_not_read_when_measuring()
    {
        var (r, _) = await Run([Entry(Cache + @"\a", 700), Entry(Cache + @"\privado\b", 300)], exclusions: [Cache + @"\privado"]);
        Assert.Equal(700, Item(r, Cache).RecoverableBytes);
    }

    [Fact]
    public async Task Temp_is_split_by_first_level()
    {
        var (r, f) = await Run([Entry(Temp + @"\a.bin", age: 10), Entry(Temp + @"\p\x\1", age: 10), Entry(Temp + @"\p\2", age: 10), Entry(Temp + @"\novo\1", age: 1)]);
        Assert.Equal((ItemKind.File, Confidence.High), (Item(r, Temp + @"\a.bin").Facts.Kind, Item(r, Temp + @"\a.bin").Confidence));
        var folder = Item(r, Temp + @"\p");
        Assert.Equal((ItemKind.TemporaryFolder, 2L, Confidence.Moderate), (folder.Facts.Kind, folder.FileCount, folder.Confidence));
        Assert.Equal((ItemCategory.Other, Confidence.Low), (Item(r, Temp + @"\novo").Category, Item(r, Temp + @"\novo").Confidence));
        Assert.Equal([Temp + @"\a.bin"], f.Checked);
        Assert.Equal(3, r.Items.Count);
    }

    [Fact]
    public async Task Duplicates_keep_a_reference_and_count_only_the_excess()
    {
        FileEntry a = Entry(@"D:\x\a.bin"), b = Entry(Downloads + @"\a.bin"), c = Entry(Downloads + @"\a (1).bin", age: 600);
        var (r, _) = await Run([a, b, c], Fingerprint([[Copy(1, b), Copy(2, c), Copy(3, a)]]));
        Assert.Equal((0L, Confidence.Low), (Item(r, a.FullPath).RecoverableBytes, Item(r, a.FullPath).Confidence));
        Assert.All([b, c], e => Assert.Equal((1000L, Confidence.Moderate), (Item(r, e.FullPath).RecoverableBytes, Item(r, e.FullPath).Confidence)));
        Assert.Equal(new ItemTotal(3, 2000), r.ByCategory[ItemCategory.Duplicate]);
    }

    [Fact]
    public async Task When_every_copy_looks_like_a_copy_one_is_still_the_reference()
    {
        FileEntry a = Entry(Downloads + @"\a.bin", age: 700), b = Entry(Downloads + @"\a (1).bin", age: 600);
        var (r, _) = await Run([a, b], Fingerprint([[Copy(1, b), Copy(2, a)]]));
        Assert.Equal(Confidence.Low, Item(r, a.FullPath).Confidence);
        Assert.Equal(1000, r.Items.Sum(i => i.RecoverableBytes));
    }

    [Fact]
    public async Task Protected_copy_is_the_reference()
    {
        FileEntry a = Entry(@"C:\Windows\a.bin", age: 10), b = Entry(@"D:\x\a.bin");
        var (r, _) = await Run([a, b], Fingerprint([[Copy(1, b), Copy(2, a)]]));
        Assert.Null(Item(r, a.FullPath).Confidence);
        Assert.Equal(1000, Item(r, b.FullPath).RecoverableBytes);
    }

    [Theory]
    [InlineData(Cache + @"\a.bin")]
    [InlineData(Local + @"\Temp\a.bin")]
    [InlineData(Local + @"\Temp\pasta\a.bin")]
    public async Task Copy_in_a_disposable_folder_never_vouches_for_the_others(string disposable)
    {
        FileEntry cached = Entry(disposable, age: 900), a = Entry(Downloads + @"\a.bin"), b = Entry(@"D:\x\a.bin");

        // Só uma cópia fora: ela é um arquivo comum, e não um excedente.
        var (one, _) = await Run([cached, a], Fingerprint([[Copy(1, cached), Copy(2, a)]]));
        Assert.NotEqual(ItemCategory.Duplicate, Item(one, a.FullPath).Category);
        Assert.Null(Item(one, a.FullPath).DuplicateGroup);
        Assert.Equal(Confidence.Low, Item(one, a.FullPath).Confidence);

        // Duas cópias fora: uma delas é a referência.
        var (two, _) = await Run([cached, a, b], Fingerprint([[Copy(1, cached), Copy(2, a), Copy(3, b)]]));
        Assert.True(Item(two, b.FullPath).Facts.IsReferenceCopy);
        Assert.Equal((0L, 1000L), (Item(two, b.FullPath).RecoverableBytes, Item(two, b.FullPath).OwnBytes));
        Assert.Equal(2, two.Items.Count(i => i.DuplicateGroup is not null));
        Assert.All(two.Items, i => Assert.False(i.DuplicateGroup is not null && i.Facts.IsFromCatalog));
    }

    [Fact]
    public async Task Hardlinks_share_the_worst_risk_and_free_space_only_if_all_links_are_known()
    {
        FileEntry a = Entry(@"D:\x\a.log"), b = Entry(@"C:\Windows\a.log"), c = Entry(@"D:\y\c.log"), d = Entry(@"D:\y\d.log");
        HardlinkSet Set(PhysicalCopy p) => new(p.Identity, p.Paths);
        var (r, _) = await Run([a, b, c, d], Fingerprint([], Set(Copy(1, a, b)), Set(CopyWithLinks(2, 3, c, d))));
        Assert.Null(Item(r, b.FullPath).Confidence); // o caminho protegido representa o conjunto
        Assert.DoesNotContain(r.Items, i => i.Path == a.FullPath);
        Assert.Equal(0, r.Items.Sum(i => i.RecoverableBytes));
        Assert.Equal([d.FullPath], Item(r, c.FullPath).OtherPaths);
    }

    [Fact]
    public async Task Each_file_counts_once_across_all_sources()
    {
        FileEntry cached = Entry(Cache + @"\a.bin"), plain = Entry(@"D:\x\a.bin"), log = Entry(@"D:\x\b.log", 50);
        var (r, _) = await Run([cached, plain, log], Fingerprint([[Copy(1, cached), Copy(2, plain)]]));
        Assert.True(r.ByCategory.Values.Sum(t => t.Bytes) <= 2050);
        Assert.Equal(r.ByCategory.Values.Sum(t => t.Bytes), r.ByConfidence.Values.Sum(t => t.Bytes));
        Assert.Equal(r.Items.Count, r.Items.Select(i => i.Path).Distinct().Count());
    }

    [Fact]
    public async Task File_in_use_is_blocked_and_recovers_nothing()
    {
        var log = Entry(@"D:\x\a.log");
        var (r, _) = await Run([log], setup: f => f.InUse.Add(log.FullPath));
        Assert.Equal((null, 0L), (Item(r, log.FullPath).Confidence, Item(r, log.FullPath).RecoverableBytes));
    }

    [Fact]
    public async Task Without_time_to_check_nothing_is_high()
    {
        var (r, f) = await Run([Entry(Temp + @"\a.bin"), Entry(@"D:\x\a.log")], options: new ClassificationOptions { UsageBudget = TimeSpan.Zero });
        Assert.Empty(f.Checked);
        Assert.Equal((0, 2), (r.UsageChecked, r.UsageSkipped));
        Assert.DoesNotContain(r.Items, i => i.Confidence == Confidence.High);
    }

    [Fact]
    public async Task Protected_files_do_not_use_up_the_candidate_limit()
    {
        // Os maiores são protegidos (AppData sem regra); o elegível é o menor.
        FileEntry[] files = [.. Enumerable.Range(0, 200).Select(i => Entry(Local + $@"\Outro\{i}.log", 10_000 + i)), Entry(@"D:\x\a.log", 10)];
        var (r, _) = await Run(files, perKind: 5);
        Assert.Equal(Confidence.Moderate, Item(r, @"D:\x\a.log").Confidence);
        Assert.Empty(r.Cuts);
    }

    [Fact]
    public async Task Projects_raise_the_risk_but_a_stray_marker_in_the_profile_does_not()
    {
        var (r, _) = await Run([Entry(@"D:\p\package.json"), Entry(@"D:\p\node_modules\m\a.log"), Entry(Profile + @"\package.json"), Entry(Downloads + @"\b.log")]);
        Assert.Equal(Confidence.Low, Item(r, @"D:\p\node_modules\m\a.log").Confidence);
        Assert.Equal(Confidence.Moderate, Item(r, Downloads + @"\b.log").Confidence);
    }

    [Fact]
    public async Task Abandoned_folders_are_the_outermost_idle_ones_and_never_projects()
    {
        const long big = 20_000_000;
        var (r, _) = await Run(
        [
            Entry(@"D:\velha\a.bin", big), Entry(@"D:\velha\sub\b.bin", big), Entry(@"D:\ativa\a.bin", big), Entry(@"D:\ativa\b.bin", big, age: 3),
            Entry(@"D:\proj\go.mod"), Entry(@"D:\proj\a.bin", big), Entry(@"D:\pequena\a.bin", 5),
        ]);
        var folder = Assert.Single(r.Items, i => i.Category == ItemCategory.AbandonedFolder);
        Assert.Equal((@"D:\velha", 0L, false), (folder.Path, folder.RecoverableBytes, folder.IsSelectable));
    }

    [Fact]
    public async Task Result_does_not_depend_on_the_order_of_the_files()
    {
        FileEntry[] files = [.. Enumerable.Range(0, 60).Select(i => Entry($@"D:\{i % 7}\{i}.{(i % 2 == 0 ? "log" : "msi")}", 100 + i, 10 * i)), Entry(Cache + @"\a"), Entry(Temp + @"\b")];
        static string Text(ClassificationResult r) => string.Join('\n', r.Items.Select(i => $"{i.Path}|{i.Category}|{i.Confidence}|{i.RecoverableBytes}"));
        var expected = Text((await Run(files)).Result);
        Array.Reverse(files);
        Assert.Equal(expected, Text((await Run(files)).Result));
    }
}
