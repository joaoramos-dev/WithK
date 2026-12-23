using System.Collections.Concurrent;
using System.Diagnostics;
using System.Security.Cryptography;
using WithK.Domain.Cleanup;
using WithK.TestKit;

namespace WithK.Infrastructure.Tests.Cleanup;

/// <summary>
/// Um processo de verdade move, devolve ou apaga arquivos fictícios e é encerrado à força num instante sorteado. Depois,
/// a conferência da abertura precisa contar exatamente o que há no disco.
/// </summary>
public sealed class CrashTests(Xunit.Abstractions.ITestOutputHelper output)
{
    private const int Worlds = 3;
    private static readonly string Host = Path.Combine(AppContext.BaseDirectory, "WithK.CrashHost.exe");

    /// <summary>240 com WITHK_PERF=1; 24 nas rodadas comuns.</summary>
    private static readonly int Kills = Environment.GetEnvironmentVariable("WITHK_PERF") == "1" ? 240 : 24;

    [Fact]
    public async Task Killed_operations_lose_nothing_and_leave_a_true_record()
    {
        var seed = Environment.TickCount;
        output.WriteLine($"semente {seed}");
        var outcomes = new ConcurrentBag<string>();
        await Task.WhenAll(Enumerable.Range(0, Worlds).Select(w => Task.Run(async () =>
        {
            using var world = new World(new Random(seed + w));
            for (var i = 0; i < Kills / Worlds; i++)
                outcomes.Add(await world.KillOnceAsync());
        })));
        foreach (var group in outcomes.GroupBy(o => o).OrderBy(g => g.Key))
            output.WriteLine($"{group.Key}: {group.Count()}");
        Assert.Equal(Kills, outcomes.Count);
        // Sem isto o teste passaria encerrando só antes do começo ou depois do fim.
        Assert.True(outcomes.Count(o => o.EndsWith("no meio", StringComparison.Ordinal)) >= Kills / 4, string.Join(", ", outcomes));
    }

    [Theory]
    [InlineData(@"C:\Windows")]
    [InlineData(".")]
    [InlineData("sandbox")]
    [InlineData(@"sandbox\..\sandbox\abcdef0123\..")]
    [InlineData(@"sandbox\abcdef0123")]
    public async Task Helper_refuses_any_folder_the_tests_did_not_create(string folder)
    {
        using var process = Start(Path.IsPathFullyQualified(folder) ? folder : Path.Combine(AppContext.BaseDirectory, folder), 0, "remove");
        await process.WaitForExitAsync();
        Assert.Equal(2, process.ExitCode);
    }

    private static Process Start(string root, int minutes, string action)
    {
        var info = new ProcessStartInfo(Host) { CreateNoWindow = true, UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true };
        // O programa é pequeno: sem estes limites, o .NET reservaria memória na proporção da do computador.
        info.Environment["DOTNET_GCHeapHardLimit"] = "0x8000000";
        info.Environment["DOTNET_gcConcurrent"] = "0";
        foreach (var argument in new[] { root, minutes.ToString(System.Globalization.CultureInfo.InvariantCulture), action })
            info.ArgumentList.Add(argument);
        return Process.Start(info)!;
    }

    private sealed class World : IDisposable
    {
        private readonly Random _random;
        private readonly RemovalRig _rig = new();
        private readonly Dictionary<string, (byte[] Content, int Age)> _files = [];
        private readonly Dictionary<string, double> _durations = [];
        private int _minutes;

        public World(Random random)
        {
            _random = random;
            for (var i = 0; i < 15; i++)
                Add($"velho{i}.log", 60_000 + i, 400);
            for (var i = 0; i < 12; i++)
                Add($@"Roaming\App\Cache\f{i}", 2_000 + i, 60);
            for (var i = 0; i < 3; i++)
            {
                Add($@"cópias\{i}.log", 1_500_000 + i, 500);
                _files[$@"cópias\{i} (1).log"] = _files[$@"cópias\{i}.log"] with { Age = 400 };
            }
        }

        public async Task<string> KillOnceAsync()
        {
            var action = (string[])["remove", "restore", "purge"];
            var chosen = action[_random.Next(3)];
            await PrepareAsync(chosen);
            var before = _rig.Contents();
            var deletedBefore = Entries().Count(e => e.State == EntryState.Deleted);
            var states = States();

            if (!_durations.TryGetValue(chosen, out var limit))
                limit = 300;
            bool finished;
            using (var process = await StartReadyAsync(chosen))
            {
                // Uma em cada oito vezes o sorteio inclui a preparação, antes do primeiro arquivo.
                if (_random.Next(8) > 0)
                    await process.StandardOutput.ReadLineAsync();
                var watch = Stopwatch.StartNew();
                var end = process.StandardOutput.ReadToEndAsync();
                var delay = TimeSpan.FromMilliseconds(_random.NextDouble() * limit);
                while (watch.Elapsed < delay && !end.IsCompleted)
                    Thread.SpinWait(200);
                process.Kill();
                await process.WaitForExitAsync();
                finished = (await end).Contains("fim", StringComparison.Ordinal);
                // O limite acompanha a duração real: o sorteio cobre a operação inteira, nesta ou em outra máquina.
                _durations[chosen] = finished ? Math.Max(20, watch.Elapsed.TotalMilliseconds) : limit * 1.05;
            }

            // O registro mudou e a operação não terminou: o encerramento a pegou no meio.
            var touched = States() != states;
            await _rig.Recovery.ReconcileAsync();
            await CheckAsync(before, deletedBefore, chosen);
            return $"{chosen}: {(finished ? "depois do fim" : touched ? "no meio" : "antes do começo")}";
        }

        /// <summary>Com o computador sem memória, o Windows pode não iniciar o programa. Aí nada começou, e se tenta de novo.</summary>
        private async Task<Process> StartReadyAsync(string action)
        {
            for (var attempt = 1; ; attempt++)
            {
                var process = Start(_rig.Box.Root, ++_minutes, action);
                if (await process.StandardOutput.ReadLineAsync() == "pronto")
                    return process;
                var error = await process.StandardError.ReadToEndAsync();
                process.Dispose();
                Assert.True(attempt < 10 && error.Trim() == "Out of memory.", $"{action} parou sozinho: {error}");
                await Task.Delay(1000);
            }
        }

        private async Task CheckAsync(IReadOnlyList<string> before, int deletedBefore, string action)
        {
            var entries = Entries();
            Assert.DoesNotContain(entries, e => e.State is EntryState.Moving or EntryState.Restoring or EntryState.Deleting or EntryState.Unconfirmed);
            foreach (var entry in entries.Where(e => e.State == EntryState.Moved))
                Assert.Equal(entry.Sha256, Convert.ToHexString(SHA256.HashData(await File.ReadAllBytesAsync(entry.Quarantine!))), ignoreCase: true);
            Assert.All(entries.Where(e => e.State is EntryState.Deleted or EntryState.Restored), e => Assert.False(File.Exists(e.Quarantine)));

            var contents = await _rig.Catalog.LoadAsync();
            Assert.Equal((0, 0), (contents.UnknownFiles, contents.MissingFiles));
            var deleted = entries.Count(e => e.State == EntryState.Deleted) - deletedBefore;
            Assert.True(deleted == 0 || action == "purge");
            var after = _rig.Contents();
            Assert.Equal(before.Count - deleted, after.Count);
            // Nada novo e nada alterado: o que falta é só o que o registro diz ter apagado.
            var left = before.ToList();
            Assert.All(after, h => Assert.True(left.Remove(h)));
            // Cada arquivo que não está no lugar tem um registro que diz onde está.
            var moved = entries.Where(e => e.State is EntryState.Moved or EntryState.Deleted).Select(e => e.Source).ToHashSet(StringComparer.OrdinalIgnoreCase);
            Assert.All(_files.Keys.Select(_rig.PathOf).Where(p => !File.Exists(p)), p => Assert.Contains(p, moved));
        }

        /// <summary>Remover precisa dos arquivos no lugar; devolver e apagar, deles na quarentena.</summary>
        private async Task PrepareAsync(string action)
        {
            var guarded = (await _rig.Catalog.LoadAsync()).Items;
            if (action != "remove" && guarded.Sum(i => i.Entries.Count) > 10)
                return;
            _rig.Clock.Set(FakeClock.DefaultStart.AddMinutes(++_minutes));
            Assert.All(await _rig.Recovery.RestoreItemsAsync(guarded), e => Assert.Equal(EntryState.Restored, e.State));
            foreach (var (path, file) in _files.Where(f => !File.Exists(_rig.PathOf(f.Key))))
                _rig.Box.FileWithBytes(Path.Join("disco", path), file.Content, file.Age);
            if (action == "remove")
                return;
            await _rig.AnalyzeAsync();
            var items = _rig.Report.Items.Where(i => i.Confidence is not null && !i.Facts.IsReferenceCopy).ToArray();
            var record = await _rig.ExecuteAsync(await _rig.PlanAsync(_rig.Report, items));
            Assert.True(record.Entries.Count(e => e.State == EntryState.Moved) > 25);
        }

        private List<OperationEntry> Entries() => [.. _rig.Journal.List().Select(_rig.Journal.Load).OfType<OperationRecord>().SelectMany(r => r.Entries)];

        private string States() => string.Join(' ', Entries().Select(e => e.State));

        private void Add(string path, int size, int age)
        {
            var content = new byte[size];
            _random.NextBytes(content);
            _files[path] = (content, age);
        }

        public void Dispose() => _rig.Dispose();
    }
}
