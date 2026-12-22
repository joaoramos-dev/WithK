using System.Diagnostics;

namespace WithK.App.Services;

/// <summary>
/// Entrega avisos no thread que o criou, no máximo um a cada 80 ms: milhares de arquivos pequenos por segundo
/// encheriam a fila da interface. O aviso final não é garantido; quem usa mostra o resultado ao terminar.
/// </summary>
internal sealed class ThrottledProgress<T>(Action<T> handler) : IProgress<T>
{
    private static readonly long Interval = Stopwatch.Frequency * 80 / 1000;
    private readonly SynchronizationContext _context = SynchronizationContext.Current ?? new SynchronizationContext();
    private long _next;

    public void Report(T value)
    {
        var now = Stopwatch.GetTimestamp();
        var next = Interlocked.Read(ref _next);
        if (now < next || Interlocked.CompareExchange(ref _next, now + Interval, next) != next)
            return;
        _context.Post(_ => handler(value), null);
    }
}
