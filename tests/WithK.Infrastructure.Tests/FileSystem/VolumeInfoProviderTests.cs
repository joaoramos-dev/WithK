using WithK.Application.Abstractions;
using WithK.Infrastructure.FileSystem;
using WithK.Infrastructure.Windows;
using WithK.TestKit;

namespace WithK.Infrastructure.Tests.FileSystem;

public class VolumeInfoProviderTests
{
    /// <summary>Na dúvida, o disco é tratado como mais lento: nunca lança e nunca responde "sim" sem confirmação.</summary>
    [Theory]
    [InlineData("")]
    [InlineData(@"\\servidor\pasta")]
    [InlineData("relativo")]
    [InlineData(@"?:\")]
    public void Unknown_disks_are_not_solid_state(string root) => Assert.False(NativeFile.IsSolidState(root));

    [Fact]
    public void Disk_type_is_read_without_elevation_and_matches_the_volume_description()
    {
        var root = Path.GetPathRoot(Environment.SystemDirectory)!;
        Assert.Equal(NativeFile.IsSolidState(root), new VolumeInfoProvider().Describe(root).IsSolidState);
    }

    [Theory]
    [InlineData(0, LastAccessTracking.Enabled)]
    [InlineData(1, LastAccessTracking.Disabled)]
    [InlineData(unchecked((int)0x80000000), LastAccessTracking.Enabled)]
    [InlineData(unchecked((int)0x80000001), LastAccessTracking.Disabled)]
    [InlineData(unchecked((int)0x80000002), LastAccessTracking.Enabled)]
    [InlineData(unchecked((int)0x80000003), LastAccessTracking.Disabled)]
    public void Interprets_ntfs_last_access_policy(int value, LastAccessTracking expected)
    {
        Assert.Equal(expected, VolumeInfoProvider.Interpret(value));
    }

    [Fact]
    public void Missing_or_unexpected_value_is_unknown()
    {
        Assert.Equal(LastAccessTracking.Unknown, VolumeInfoProvider.Interpret(null));
        Assert.Equal(LastAccessTracking.Unknown, VolumeInfoProvider.Interpret("1"));
    }

    [Fact]
    public void Describes_the_sandbox_volume()
    {
        using var s = new SandboxBuilder();
        var info = new VolumeInfoProvider().Describe(s.Root);
        Assert.Equal(Path.GetPathRoot(s.Root), info.RootPath, ignoreCase: true);
        Assert.NotEqual(VolumeKind.Unknown, info.Kind);
        Assert.False(string.IsNullOrEmpty(info.FileSystem));
    }

    [Fact]
    public void Unc_paths_are_network()
    {
        var info = new VolumeInfoProvider().Describe(@"\\servidor\compartilhamento\pasta");
        Assert.Equal(VolumeKind.Network, info.Kind);
    }
}
