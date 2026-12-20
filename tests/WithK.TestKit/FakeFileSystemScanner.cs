using System.Runtime.CompilerServices;
using WithK.Application.Abstractions;
using WithK.Domain.Files;

namespace WithK.TestKit;

/// <summary>Scanner falso que devolve eventos prontos, para testar etapas sem tocar no disco.</summary>
public sealed class FakeFileSystemScanner(IEnumerable<ScanEvent> events) : IFileSystemScanner
{
    /// <summary>Chamado antes de cada evento (ex.: cancelar no meio).</summary>
    public Action<int>? BeforeEvent { get; init; }

    public async IAsyncEnumerable<ScanEvent> ScanAsync(ScanRequest request, [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        var i = 0;
        foreach (var ev in events)
        {
            BeforeEvent?.Invoke(i++);
            cancellationToken.ThrowIfCancellationRequested();
            yield return ev;
        }
        await Task.CompletedTask;
    }

    public static FileFound File(string directory, string name, long length, FileAttributes attributes = FileAttributes.Normal) =>
        new(new FileEntry(directory, name, length, FakeClock.DefaultStart, FakeClock.DefaultStart, FakeClock.DefaultStart, attributes));
}
