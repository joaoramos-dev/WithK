using WithK.Core;

namespace WithK.Core.Tests;

public class ProtectionTests
{
    [Fact]
    public void Path_inside_protected_root_is_protected()
    {
        using var s = new Sandbox();
        var file = s.File(@"FakeWindows\System32\kernel.dll");
        var p = new ProtectionService(s.Context());
        Assert.NotNull(p.GetProtectionReason(file));
    }

    [Theory]
    [InlineData(@"FAKEWINDOWS\a.txt")]
    [InlineData(@"FakeWindows\.\a.txt")]
    [InlineData(@"Data\..\FakeWindows\a.txt")]
    public void Textual_variants_are_protected(string relative)
    {
        using var s = new Sandbox();
        s.File(@"FakeWindows\a.txt");
        var p = new ProtectionService(s.Context());
        Assert.NotNull(p.GetProtectionReason(Path.Combine(s.Root, relative)));
        Assert.NotNull(p.GetProtectionReason(Path.Combine(s.Root, relative).Replace('\\', '/')));
    }

    [Fact]
    public void Junction_into_protected_root_is_protected()
    {
        using var s = new Sandbox();
        s.File(@"FakeWindows\core.sys");
        var link = s.Junction(@"Data\innocent", s.Protected);
        var p = new ProtectionService(s.Context());
        Assert.NotNull(p.GetProtectionReason(Path.Combine(link, "core.sys")));
        Assert.True(p.IsInsideProtectedArea(link));
    }

    [Fact]
    public void Ancestor_of_protected_root_cannot_be_removed_but_can_be_scanned()
    {
        using var s = new Sandbox();
        var p = new ProtectionService(s.Context());
        Assert.NotNull(p.GetProtectionReason(s.Root));
        Assert.False(p.IsInsideProtectedArea(s.Root));
    }

    [Fact]
    public void Prefix_without_directory_boundary_is_not_protected()
    {
        using var s = new Sandbox();
        var file = s.File(@"FakeWindowsBackup\x.txt");
        var p = new ProtectionService(s.Context());
        Assert.Null(p.GetProtectionReason(file));
    }

    [Fact]
    public void Running_process_directory_is_protected()
    {
        using var s = new Sandbox();
        var appDir = Path.Combine(s.Data, "MyApp");
        var file = s.File(@"Data\MyApp\cache.bin");
        var ctx = new SystemContext
        {
            ProtectedRoots = new[] { s.Protected },
            RunningProcessDirs = new[] { appDir },
        };
        Assert.NotNull(new ProtectionService(ctx).GetProtectionReason(file));
    }

    [Fact]
    public void Drive_root_is_protected()
    {
        var p = new ProtectionService(new SystemContext());
        Assert.NotNull(p.GetProtectionReason(@"C:\"));
    }

    [Theory]
    [InlineData("\"C:\\Program Files\\App\\app.exe\",0", @"C:\Program Files\App")]
    [InlineData(@"C:\Apps\Tool\uninst.exe /S", @"C:\Apps\Tool")]
    [InlineData("", null)]
    public void DirFromCommand_parses_registry_values(string cmd, string? expected)
    {
        Assert.Equal(expected, SystemContext.DirFromCommand(cmd));
    }
}
