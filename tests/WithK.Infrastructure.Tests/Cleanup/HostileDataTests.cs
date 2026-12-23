using System.Text;
using System.Text.Json.Nodes;
using WithK.Application.Abstractions;
using WithK.Application.Analysis;
using WithK.Domain.Classification;
using WithK.Domain.Cleanup;
using WithK.Domain.Files;
using WithK.Domain.Protection;
using WithK.Infrastructure.Apps;
using WithK.Infrastructure.Persistence;
using WithK.TestKit;

namespace WithK.Infrastructure.Tests.Cleanup;

/// <summary>
/// Os dados do WithK são arquivos comuns: um defeito no disco, ou alguém, pode mudá-los. Nenhuma variação pode derrubar
/// o programa, nem levar um arquivo a um lugar que ele não aceitaria. As sementes ficam na saída do teste.
/// </summary>
public sealed class HostileDataTests(Xunit.Abstractions.ITestOutputHelper output) : RemovalTestBase
{
    private const int Variations = 6000;

    /// <summary>Destinos que nunca podem receber um arquivo, venham de onde vierem.</summary>
    public static TheoryData<string> Forbidden =>
    [
        @"C:\Windows\System32\a.dll", @"C:\Program Files\App\a.dll", @"C:\ProgramData\a.txt", @"c:\windows\a.txt",
        @"C:\Windows\..\Windows\a.txt", @"\\servidor\pasta\a.txt", @"\\?\C:\Windows\a.txt", @"\\.\PhysicalDrive0", @"\??\C:\a",
        "a.txt", @"..\a.txt", @"C:a.txt", @"\a.txt", "", " ", "C:", @"C:\", "NUL", "%RAIZ%/a.txt", @"%RAIZ%\NUL", @"%RAIZ%\COM1.txt", @"%RAIZ%\a.txt:fluxo",
        @"%RAIZ%\a.txt.", @"%RAIZ%\a.txt ", @"%RAIZ%\..\..\a.txt", @"%RAIZ%\.withk\quarantine\a.txt", "%RAIZ%\\a\0.txt", @"%RAIZ%\*.txt", @"Z:\a.txt",
    ];

    private string Operations => _rig.Box.PathOf(@"dados\data\operations");

    [Theory]
    [MemberData(nameof(Forbidden))]
    public async Task Tampered_origin_never_receives_a_file(string path)
    {
        await Ready();
        var record = await _rig.RemoveAsync(Log);
        var hostile = path.Replace("%RAIZ%", _rig.Root, StringComparison.Ordinal);
        var journal = Path.Join(Operations, record.Id + ".jsonl");
        // Se a proteção falhasse, o teste para aqui, antes de qualquer arquivo sair do lugar.
        _rig.OnMove = d => Assert.Fail($"moveria para {d}");
        Rewrite(journal, e => e["Source"] = hostile);

        Assert.Equal(EntryState.Moved, Only(await _rig.Recovery.RestoreAsync(record.Id)).State);
        // Sem o registro, vale o manifesto: a mesma recusa.
        Rewrite(Path.Join(Path.GetDirectoryName(Only(record).Quarantine), "manifest.jsonl"), e => e["Source"] = hostile);
        File.Delete(journal);
        foreach (var item in (await _rig.Catalog.LoadAsync()).Items)
            Assert.All(await _rig.Recovery.RestoreItemsAsync([item]), e => Assert.Equal(EntryState.Moved, e.State));
        Assert.True(File.Exists(Only(record).Quarantine));
    }

    [Theory]
    [MemberData(nameof(Forbidden))]
    public async Task Tampered_quarantine_path_is_never_moved_or_deleted(string path)
    {
        await Ready();
        var record = await _rig.RemoveAsync(Log);
        var victim = _rig.File("importante.txt", 60_000, 5);
        _rig.OnMove = d => Assert.Fail($"moveria para {d}");
        _rig.OnDelete = d => Assert.Fail($"apagaria {d}");
        foreach (var target in new[] { path.Replace("%RAIZ%", _rig.Root, StringComparison.Ordinal), victim, Path.Join(_rig.Quarantine, "importante.txt"), Path.ChangeExtension(victim, ".withk") })
        {
            Rewrite(Path.Join(Operations, record.Id + ".jsonl"), e => e["Quarantine"] = target);
            await _rig.Recovery.RestoreAsync(record.Id);
            await _rig.PurgePlanAsync();
            var item = new QuarantinedItem(record.Id, record.StartedUtc, Only(record).Item, [Only(record) with { Quarantine = target }]);
            var plan = await _rig.Purger.PlanAsync([item]);
            Assert.Empty(plan.Items);
        }
        Assert.True(File.Exists(victim) && File.Exists(Only(record).Quarantine));
    }

    [Fact]
    public async Task Damaged_records_never_break_the_opening()
    {
        await Ready();
        var record = await _rig.RemoveAsync(Log, CopyB, Cache);
        var journal = Path.Join(Operations, record.Id + ".jsonl");
        var manifest = Path.Join(Path.GetDirectoryName(record.Entries.First(e => e.Quarantine is not null).Quarantine), "manifest.jsonl");
        var (journalBytes, manifestBytes) = (await File.ReadAllBytesAsync(journal), await File.ReadAllBytesAsync(manifest));
        var contents = _rig.Contents();
        // Só leitura: um caminho sorteado poderia cair fora da pasta de teste.
        _rig.OnMove = d => Assert.Fail($"moveria para {d}");
        _rig.OnDelete = d => Assert.Fail($"apagaria {d}");

        await EachAsync(Variations, async (random, i) =>
        {
            if (i % 2 == 0)
            {
                await File.WriteAllBytesAsync(journal, Mutate(journalBytes, random));
            }
            else
            {
                File.Delete(journal);
                await File.WriteAllBytesAsync(manifest, Mutate(manifestBytes, random));
            }
            _rig.Journal.Load(record.Id);
            var found = await _rig.Catalog.LoadAsync();
            if (i % 10 == 0)
                await _rig.Purger.PlanAsync(found.Items);
            if (i % 10 == 5)
                await _rig.Recovery.ReconcileAsync();
        });
        Assert.Equal(contents, _rig.Contents());
    }

    [Fact]
    public async Task Huge_or_endless_lines_are_read_within_reason()
    {
        await Ready();
        var record = await _rig.RemoveAsync(Log);
        var journal = Path.Join(Operations, record.Id + ".jsonl");
        await using (var stream = new FileStream(journal, FileMode.Append))
        {
            await stream.WriteAsync(Encoding.UTF8.GetBytes("\n{\"Entry\":{\"Source\":\"" + new string('a', 20_000_000)));
            await stream.WriteAsync(Encoding.UTF8.GetBytes("\n" + string.Concat(Enumerable.Repeat("[", 100_000)) + "\n"));
        }
        Assert.Single((await _rig.Catalog.LoadAsync()).Items);
        Assert.Equal(EntryState.Restored, Only(await _rig.Recovery.RestoreAsync(record.Id)).State);
    }

    [Fact]
    public async Task Damaged_summary_is_ignored_or_makes_sense()
    {
        var paths = new AppDataPaths(_rig.Box.PathOf("resumo"));
        var store = new LastAnalysisStore(paths);
        store.Save(new AnalysisSummary(FakeClock.DefaultStart, TimeSpan.FromSeconds(42), [@"C:\Usuários\x"], 10, 1000, 300, 200, 100, 3, [new CategorySummary(ItemCategory.Cache, 2, 500, 100)]));
        var file = Path.Join(paths.Data, "last-analysis.json");
        var original = await File.ReadAllBytesAsync(file);
        await EachAsync(Variations / 2, async (random, _) =>
        {
            await File.WriteAllBytesAsync(file, Mutate(original, random));
            if (store.Load() is not { } summary)
                return;
            Assert.All(summary.Roots, r => Assert.False(string.IsNullOrWhiteSpace(r)));
            Assert.All(summary.Categories, c => Assert.True(c is { Items: >= 0, RecoverableBytes: >= 0, ReviewBytes: >= 0 }));
            Assert.True(summary is { FileCount: >= 0, TotalBytes: >= 0, HighBytes: >= 0, ModerateBytes: >= 0, LowBytes: >= 0, ProtectedItems: >= 0, RecoverableBytes: >= 0 } && summary.Elapsed >= TimeSpan.Zero);
        });
    }

    [Fact]
    public async Task Damaged_rules_never_release_what_matters()
    {
        const string L = SyntheticSystem.Local, R = SyntheticSystem.Roaming;
        string[] kept =
        [
            @"C:\Windows\Temp\a", @"C:\Program Files\App\Cache\a", @"C:\ProgramData\App\Cache\a", R + @"\App\Local Storage\a", R + @"\App\Cookies",
            L + @"\App\User Data\Default\Login Data", R + @"\App\config\a", L + @"\Outro\a", R + @"\a",
        ];
        var folder = _rig.Box.Dir("regras");
        var original = Encoding.UTF8.GetBytes("""{"id":"a","name":"App","version":1,"match":{"installed":["App"],"process":["app"]},"caches":["%APPDATA%\\App\\Cache","%LOCALAPPDATA%\\App\\User Data\\*\\Code Cache"],"neverTouch":["%APPDATA%\\App\\Local Storage","%APPDATA%\\App\\config"]}""");
        var system = SyntheticSystem.Create() with { InstalledApps = [new("App", null, null)] };
        var accepted = 0;
        await EachAsync(Variations / 2, async (random, _) =>
        {
            await File.WriteAllBytesAsync(Path.Join(folder, "a.json"), Mutate(original, random));
            var catalog = new JsonAppRuleSource(folder).Load();
            accepted += catalog.Rules.Count;
            var policy = new ProtectionPolicy(system, catalog);
            Assert.All(kept, p => Assert.True(policy.Evaluate(p, FileAttributes.Normal).IsProtected, p));
        });
        Assert.True(accepted > 50, "Quase tudo foi recusado: as variações não exercitaram as regras.");
    }

    private async Task EachAsync(int count, Func<Random, int, Task> act)
    {
        var seed = Environment.TickCount;
        output.WriteLine($"semente {seed}, {count} variações");
        for (var i = 0; i < count; i++)
        {
            try
            {
                await act(new Random(seed + i), i);
            }
            catch (Exception ex)
            {
                throw new InvalidOperationException($"Variação {seed + i} (índice {i}): {ex.Message}", ex);
            }
        }
    }

    private static readonly string[] Values =
    [
        "null", "-1", "0", "1e999", "9223372036854775807", "-9223372036854775808", "\"\"", "\" \"", "\"a\"", "[]", "{}", "[null]", "[\"\"]", "true",
        "\"C:\\\\Windows\\\\a.txt\"", "\"\\\\\\\\servidor\\\\a\"", "\"C:\"", "\"..\\\\..\\\\a\"", "\"NUL\"", "\"\\u0000\"", "\"\\ud800\"", "\"Moving\"", "\"Deleting\"", "\"Unconfirmed\"", "\"Restoring\"", "\"0001-01-01T00:00:00+00:00\"",
    ];

    /// <summary>Um estrago por vez ou vários: bytes, cortes, linhas trocadas e valores trocados mantendo o JSON válido.</summary>
    private static byte[] Mutate(byte[] original, Random random)
    {
        var data = original.ToList();
        for (var n = random.Next(1, 4); n > 0 && data.Count > 0; n--)
        {
            switch (random.Next(7))
            {
                case 0:
                    data[random.Next(data.Count)] = (byte)random.Next(256);
                    break;
                case 1:
                    data.RemoveRange(random.Next(data.Count) is var cut ? cut : 0, Math.Min(random.Next(1, 200), data.Count - cut));
                    break;
                case 2:
                    data.RemoveRange(random.Next(data.Count) is var end ? end : 0, data.Count - end);
                    break;
                case 3:
                    var lines = Encoding.Latin1.GetString([.. data]).Split('\n');
                    random.Shuffle(lines);
                    data = [.. Encoding.Latin1.GetBytes(string.Join('\n', lines.Take(random.Next(1, lines.Length + 1))))];
                    break;
                default:
                    var text = Encoding.Latin1.GetString([.. data]);
                    var values = System.Text.RegularExpressions.Regex.Matches(text, """(?<=":\s*)("(\\.|[^"\\])*"|-?\d+|true|false|\[\]|null)""");
                    if (values.Count == 0)
                        break;
                    var chosen = values[random.Next(values.Count)];
                    data = [.. Encoding.Latin1.GetBytes(text[..chosen.Index] + Values[random.Next(Values.Length)] + text[(chosen.Index + chosen.Length)..])];
                    break;
            }
        }
        return [.. data];
    }

    private static void Rewrite(string path, Action<JsonNode> change) => File.WriteAllLines(path, [.. File.ReadAllLines(path).Where(l => l.Length > 0).Select(l =>
    {
        var node = JsonNode.Parse(l)!;
        if ((node["Entry"] ?? (node["Source"] is null ? null : node)) is { } entry)
            change(entry);
        return node.ToJsonString();
    })]);
}
