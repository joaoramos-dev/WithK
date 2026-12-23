using System.Diagnostics;
using WithK.App.Services;

namespace WithK.App.Tests;

public class SingleInstanceTests
{
    private readonly string _name = "WithK.Teste." + Guid.NewGuid().ToString("N");

    /// <summary>A trava pertence a um thread: cada janela simulada tem o seu.</summary>
    private static Task<T> OnOwnThread<T>(Func<T> work)
    {
        var done = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
        var thread = new Thread(() =>
        {
            try
            {
                done.SetResult(work());
            }
            catch (Exception ex)
            {
                done.SetException(ex);
            }
        })
        { IsBackground = true };
        thread.SetApartmentState(ApartmentState.STA); // como o thread da interface
        thread.Start();
        return done.Task;
    }

    private Task<InstanceResult> TryOpen() => OnOwnThread(() =>
    {
        using var instance = new SingleInstance(_name);
        return instance.Result;
    });

    /// <summary>Uma janela que atende até <paramref name="close"/>.</summary>
    private (Task Open, Task<bool> Closed) Window(ManualResetEventSlim close, Action show)
    {
        var open = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var closed = OnOwnThread(() =>
        {
            using var instance = new SingleInstance(_name);
            if (instance.Result != InstanceResult.First)
                throw new InvalidOperationException($"{instance.Result}");
            instance.Listen(show);
            open.SetResult();
            return close.Wait(TimeSpan.FromSeconds(30));
        });
        return (open.Task, closed);
    }

    [Fact]
    public async Task Second_opening_shows_the_first_window()
    {
        using var close = new ManualResetEventSlim();
        var shown = 0;
        var (open, closed) = Window(close, () => Interlocked.Increment(ref shown));
        await open;

        var watch = Stopwatch.StartNew();
        Assert.Equal(InstanceResult.AlreadyOpen, await TryOpen());
        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(1), $"{watch.Elapsed}");
        Assert.Equal(1, shown);

        Assert.Equal(InstanceResult.AlreadyOpen, await TryOpen());
        Assert.Equal(2, shown);

        close.Set();
        Assert.True(await closed);
    }

    [Fact]
    public async Task Ten_at_once_open_only_one()
    {
        using var close = new ManualResetEventSlim();
        using var start = new ManualResetEventSlim();
        var shown = 0;
        var all = Enumerable.Range(0, 10).Select(_ => OnOwnThread(() =>
        {
            start.Wait();
            using var instance = new SingleInstance(_name);
            if (instance.Result == InstanceResult.First)
            {
                instance.Listen(() => Interlocked.Increment(ref shown));
                close.Wait(TimeSpan.FromSeconds(30));
            }
            return instance.Result;
        })).ToList();
        start.Set();

        while (all.Count(t => t.IsCompleted) < 9)
            await Task.WhenAny(all.Where(t => !t.IsCompleted)).WaitAsync(TimeSpan.FromSeconds(20));
        Assert.Equal(1, all.Count(t => !t.IsCompleted));
        close.Set();
        var results = await Task.WhenAll(all);
        Assert.Equal(1, results.Count(r => r == InstanceResult.First));
        Assert.True(shown >= 1);
    }

    [Fact]
    public async Task Opening_while_the_other_closes_takes_its_place()
    {
        using var close = new ManualResetEventSlim();
        var closing = OnOwnThread(() =>
        {
            // Já não atende, mas ainda não terminou.
            using var instance = new SingleInstance(_name);
            close.Wait(TimeSpan.FromSeconds(30));
            return instance.Result;
        });
        await Task.Delay(200);
        var next = TryOpen();
        await Task.Delay(200);
        Assert.False(next.IsCompleted);
        close.Set();

        Assert.Equal(InstanceResult.First, await closing);
        Assert.Equal(InstanceResult.First, await next);
    }

    [Fact]
    public async Task Forced_end_does_not_block_the_next_opening()
    {
        // O thread termina sem liberar a trava, como um programa encerrado à força.
        var left = await OnOwnThread(() => new SingleInstance(_name));
        Assert.Equal(InstanceResult.First, left.Result);
        Assert.Equal(InstanceResult.First, await TryOpen());
        GC.KeepAlive(left);
    }

    [Fact]
    public async Task After_closing_it_opens_again()
    {
        Assert.Equal(InstanceResult.First, await TryOpen());
        Assert.Equal(InstanceResult.First, await TryOpen());
    }
}
