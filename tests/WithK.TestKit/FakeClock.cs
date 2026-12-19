using WithK.Application.Abstractions;

namespace WithK.TestKit;

/// <summary>Relógio controlável para testes determinísticos.</summary>
public sealed class FakeClock(DateTimeOffset start) : IClock
{
    public static readonly DateTimeOffset DefaultStart = new(2026, 6, 1, 12, 0, 0, TimeSpan.Zero);

    public FakeClock()
        : this(DefaultStart)
    {
    }

    public DateTimeOffset UtcNow { get; private set; } = start;

    public void Advance(TimeSpan by) => UtcNow += by;

    public void Set(DateTimeOffset value) => UtcNow = value;
}
