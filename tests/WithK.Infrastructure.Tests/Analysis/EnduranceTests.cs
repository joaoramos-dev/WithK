using System.Diagnostics;
using System.Diagnostics.Tracing;
using WithK.Infrastructure.Tests.Cleanup;

namespace WithK.Infrastructure.Tests.Analysis;

/// <summary>O mesmo com os componentes que abrem arquivos de verdade: análise, remoção e devolução, vinte vezes.</summary>
public sealed class EnduranceTests(Xunit.Abstractions.ITestOutputHelper output)
{
    [Fact]
    [Trait("Category", "Timing")]
    public async Task Twenty_cycles_leave_no_open_handles()
    {
        using var pool = new LargeBuffers();
        using var rig = new RemovalRig();
        for (var i = 0; i < 300; i++)
            rig.File($@"p{i % 20}\velho{i}.log", 60_000 + i);
        for (var i = 0; i < 10; i++)
        {
            rig.File($@"pares\{i}.log", 1_200_000 + i, 500);
            rig.File($@"pares\{i} (1).log", 1_200_000 + i, 450);
        }
        var used = new List<(double Memory, double Pool, int Handles)>();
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
            var total = GC.GetTotalMemory(forceFullCollection: true);
            Assert.Equal(0, pool.InUse);
            used.Add(((total - pool.Kept) / 1048576.0, pool.Kept / 1048576.0, process.HandleCount));
        }
        output.WriteLine("TEMPO memória, reserva (MB) e recursos: " + string.Join("; ", used.Select(u => $"{u.Memory:0.0}/{u.Pool:0.0}/{u.Handles}")));
        Assert.True(used[^1].Memory <= used[4].Memory * 1.1 + 2, $"{used[4].Memory:0.0} MB na 5ª, {used[^1].Memory:0.0} MB na 20ª");
        Assert.True(used[^1].Handles <= used[4].Handles * 1.1 + 20, $"{used[4].Handles} recursos na 5ª, {used[^1].Handles} na 20ª");
    }

    /// <summary>
    /// Áreas de leitura de 1 MB ou mais que o .NET guarda para reaproveitar (<c>ArrayPool.Shared</c>). A quantidade varia com
    /// as threads usadas e o .NET a reduz sozinho: não é memória perdida pelo WithK. As que ainda estão em uso contam à parte.
    /// </summary>
    private sealed class LargeBuffers : EventListener
    {
        private const int Large = 1 << 20;
        private long _kept;
        private int _inUse;

        public long Kept => Interlocked.Read(ref _kept);

        public int InUse => Volatile.Read(ref _inUse);

        protected override void OnEventSourceCreated(EventSource eventSource)
        {
            if (eventSource.Name == "System.Buffers.ArrayPoolEventSource")
                EnableEvents(eventSource, EventLevel.Verbose);
        }

        protected override void OnEventWritten(EventWrittenEventArgs eventData)
        {
            if (eventData.Payload is not { Count: > 1 } payload || payload[1] is not int size || size < Large)
                return;
            switch (eventData.EventName)
            {
                case "BufferAllocated": Interlocked.Add(ref _kept, size); break;
                case "BufferTrimmed" or "BufferDropped": Interlocked.Add(ref _kept, -size); break;
                case "BufferRented": Interlocked.Increment(ref _inUse); break;
                case "BufferReturned": Interlocked.Decrement(ref _inUse); break;
            }
        }
    }
}
