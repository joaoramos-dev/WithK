using System.Diagnostics;
using WithK.Infrastructure.Tests.Cleanup;

namespace WithK.Infrastructure.Tests.Analysis;

/// <summary>O mesmo com os componentes que abrem arquivos de verdade: análise, remoção e devolução, vinte vezes.</summary>
public sealed class EnduranceTests(Xunit.Abstractions.ITestOutputHelper output)
{
    [Fact]
    [Trait("Category", "Timing")]
    public async Task Twenty_cycles_leave_no_open_handles()
    {
        using var rig = new RemovalRig();
        for (var i = 0; i < 300; i++)
            rig.File($@"p{i % 20}\velho{i}.log", 60_000 + i);
        for (var i = 0; i < 10; i++)
        {
            rig.File($@"pares\{i}.log", 1_200_000 + i, 500);
            rig.File($@"pares\{i} (1).log", 1_200_000 + i, 450);
        }
        var used = new List<(double Memory, int Handles)>();
        for (var i = 0; i < 20; i++)
        {
            rig.Clock.Advance(TimeSpan.FromMinutes(1));
            await rig.AnalyzeAsync();
            var items = rig.Report.Items.Where(x => x.Confidence is not null && !x.Facts.IsReferenceCopy).Take(12).ToArray();
            await rig.ExecuteAsync(await rig.PlanAsync(rig.Report, items));
            await rig.Recovery.RestoreItemsAsync((await rig.Catalog.LoadAsync()).Items);
            GC.Collect();
            GC.WaitForPendingFinalizers();
            using var process = Process.GetCurrentProcess();
            used.Add((GC.GetTotalMemory(forceFullCollection: true) / 1048576.0, process.HandleCount));
        }
        output.WriteLine("TEMPO memória (MB) e recursos: " + string.Join("; ", used.Select(u => $"{u.Memory:0.0}/{u.Handles}")));
        Assert.True(used[^1].Memory <= used[4].Memory * 1.1 + 2, $"{used[4].Memory:0.0} MB na 5ª, {used[^1].Memory:0.0} MB na 20ª");
        Assert.True(used[^1].Handles <= used[4].Handles * 1.1 + 20, $"{used[4].Handles} recursos na 5ª, {used[^1].Handles} na 20ª");
    }
}
