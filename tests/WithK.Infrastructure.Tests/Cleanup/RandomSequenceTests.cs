using WithK.Domain.Cleanup;
using WithK.TestKit;

namespace WithK.Infrastructure.Tests.Cleanup;

/// <summary>
/// Sequências sorteadas de remover, devolver, apagar, quebrar no meio e mexer nos arquivos por fora. Depois de cada
/// passo, o que existia continua existindo, menos o que o registro diz ter apagado.
/// </summary>
public sealed class RandomSequenceTests(Xunit.Abstractions.ITestOutputHelper output)
{
    private static readonly bool Heavy = Environment.GetEnvironmentVariable("WITHK_PERF") == "1";
    private static readonly int Sequences = Heavy ? 1000 : 60;

    /// <summary>Quase todo o tempo é espera do disco. Nas rodadas comuns, outras partes rodam ao mesmo tempo.</summary>
    private static readonly int AtOnce = Heavy ? 10 : 3;

    [Fact]
    public async Task Nothing_is_lost_in_any_order_of_operations()
    {
        var seed = Environment.TickCount;
        output.WriteLine($"semente {seed}, {Sequences} sequências");
        await Parallel.ForEachAsync(Enumerable.Range(0, Sequences), new ParallelOptions { MaxDegreeOfParallelism = AtOnce }, async (i, _) =>
        {
            var steps = new List<string>();
            try
            {
                await RunAsync(new Random(seed + i), steps);
            }
            catch (Exception ex)
            {
                throw new InvalidOperationException($"Semente {seed + i}: {string.Join(" > ", steps)}\n{ex.Message}", ex);
            }
        });
    }

    private static async Task RunAsync(Random random, List<string> steps)
    {
        using var rig = new RemovalRig { SkipUsage = true };
        var created = 0;
        for (var i = 0; i < 5; i++)
            Create(rig, random, ref created);
        await rig.AnalyzeAsync();

        for (var step = random.Next(4, 9); step > 0; step--)
        {
            rig.Clock.Advance(TimeSpan.FromMinutes(1));
            var before = rig.Contents();
            var erased = Erased(rig);
            // Em um passo de cada três, o programa "cai" em um ponto sorteado da operação.
            var crash = random.Next(3) == 0 ? random.Next(1, 8) : 0;
            void Count()
            {
                if (crash > 0 && --crash == 0)
                    throw new CrashException();
            }
            rig.OnWrite = _ => Count();
            rig.OnMove = _ => Count();
            rig.OnDelete = _ => Count();
            rig.OnStatus = Count;
            var action = random.Next(7);
            steps.Add($"{action}{(crash > 0 ? "!" + crash : "")}");
            try
            {
                await ActAsync(rig, random, action);
            }
            catch (CrashException)
            {
                // O que ficou pela metade é conferido abaixo.
            }
            rig.OnWrite = null;
            rig.OnMove = rig.OnDelete = null;
            rig.OnStatus = null;
            await rig.Recovery.ReconcileAsync();

            var left = before.ToList();
            Assert.All(rig.Contents(), h => Assert.True(left.Remove(h), "Surgiu um conteúdo que não existia."));
            // Quem perde o registro (passo 6) não apaga nada, mas leva junto a memória do que já foi apagado.
            Assert.Equal(action == 6 ? 0 : Erased(rig) - erased, left.Count);
            var contents = await rig.Catalog.LoadAsync();
            Assert.Equal((0, 0), (contents.UnknownFiles, contents.MissingFiles));
            Assert.DoesNotContain(contents.Operations, o => o.NeedsReconciliation);

            Create(rig, random, ref created);
            await rig.AnalyzeAsync();
        }

        // No fim, tudo o que está guardado ainda pode voltar.
        var back = await rig.Recovery.RestoreItemsAsync((await rig.Catalog.LoadAsync()).Items, rename: true);
        Assert.All(back, e => Assert.Equal(EntryState.Restored, e.State));
        Assert.Empty((await rig.Catalog.LoadAsync()).Items);
    }

    private static async Task ActAsync(RemovalRig rig, Random random, int action)
    {
        var items = rig.Report.Items.Where(i => i.Confidence is not null && random.Next(2) == 0).ToArray();
        var guarded = (await rig.Catalog.LoadAsync()).Items.Where(_ => random.Next(2) == 0).ToList();
        switch (action)
        {
            case 0 or 1 or 2:
                var plan = await rig.PlanAsync(rig.Report, items);
                if (plan.FileCount == 0)
                    return;
                // Entre a revisão e a confirmação, outro programa mexe em um dos arquivos.
                if (action == 2)
                {
                    var file = plan.Items[random.Next(plan.Items.Count)].Files[0].Path;
                    var time = File.GetLastWriteTimeUtc(file);
                    File.SetLastWriteTimeUtc(file, time.AddDays(1));
                }
                await rig.ExecuteAsync(plan);
                break;
            case 3:
                await rig.Recovery.RestoreItemsAsync(guarded);
                break;
            case 4:
                await rig.Recovery.RestoreItemsAsync(guarded, rename: true);
                break;
            case 5:
                var purge = await rig.Purger.PlanAsync(guarded);
                if (purge.Items.Count > 0)
                    await rig.PurgeAsync(purge);
                break;
            default:
                // O registro se perde: o manifesto, junto dos arquivos, basta.
                foreach (var id in rig.Journal.List().Where(_ => random.Next(2) == 0 && guarded.Count > 0).Where(id => guarded.Any(g => g.OperationId == id)))
                    File.Delete(rig.Box.PathOf($@"dados\data\operations\{id}.jsonl"));
                break;
        }
    }

    private static int Erased(RemovalRig rig) => rig.Journal.List().Select(rig.Journal.Load).OfType<OperationRecord>().Sum(r => r.Entries.Count(e => e.State == EntryState.Deleted));

    private static void Create(RemovalRig rig, Random random, ref int created)
    {
        var content = new byte[60_000 + random.Next(1000)];
        random.NextBytes(content);
        var name = $"v{random.Next(6)}.log";
        if (File.Exists(rig.PathOf(name)))
            name = $"n{created}.log";
        created++;
        rig.Box.FileWithBytes(Path.Join("disco", name), content);
        if (random.Next(3) == 0)
        {
            var twin = new byte[1_100_000];
            random.NextBytes(twin);
            rig.Box.FileWithBytes($@"disco\pares\p{created}.log", twin, 500);
            rig.Box.FileWithBytes($@"disco\pares\p{created} (1).log", twin, 450);
        }
        if (random.Next(3) == 0)
            rig.Box.FileWithBytes($@"disco\Roaming\App\Cache\c{created}", content[..5000], 60);
    }
}
