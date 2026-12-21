using WithK.Domain.Classification;
using WithK.Infrastructure.Windows;
using WithK.TestKit;

namespace WithK.Infrastructure.Tests.Windows;

public class FileUsageProbeTests
{
    private readonly FileUsageProbe _probe = new();

    [Theory]
    [InlineData(FileShare.None)]
    [InlineData(FileShare.ReadWrite | FileShare.Delete)]
    public void Detects_an_open_file_in_any_sharing_mode(FileShare share)
    {
        using var s = new SandboxBuilder();
        var path = s.File("a.bin");
        Assert.Equal(FileUsage.Free, _probe.Check(path));
        using (new FileStream(path, FileMode.Open, FileAccess.Read, share))
            Assert.Equal(FileUsage.InUse, _probe.Check(path));
        Assert.Equal(FileUsage.Free, _probe.Check(path));
    }

    [Fact]
    public void What_cannot_be_checked_is_never_free()
    {
        using var s = new SandboxBuilder();
        Assert.Equal(FileUsage.Unknown, _probe.Check(s.PathOf("nao-existe")));
        Assert.Equal(FileUsage.Unknown, _probe.Check(s.Dir("pasta")));
    }

    [Fact]
    public async Task Check_does_not_get_in_the_way_or_change_anything()
    {
        using var s = new SandboxBuilder();
        var path = s.File("a.bin");
        var before = s.Snapshot();
        using var stop = new CancellationTokenSource();
        var checking = Task.Run(() => { while (!stop.IsCancellationRequested) _probe.Check(path); });
        for (var i = 0; i < 200; i++)
        {
            // Abertura exclusiva falharia se a consulta segurasse o arquivo.
            using var exclusive = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.None);
        }
        await stop.CancelAsync();
        await checking;
        Assert.Equal(before, s.Snapshot());
        File.Delete(path);
    }
}
