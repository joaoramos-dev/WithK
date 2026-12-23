using WithK.Domain.Apps;
using WithK.Domain.Protection;
using WithK.Infrastructure.SystemContext;
using WithK.Infrastructure.Windows;
using WithK.TestKit;

namespace WithK.Infrastructure.Tests.SystemContext;

public class SystemContextProviderTests
{
    private const string Win = @"C:\Windows";

    [Fact]
    public void Captures_the_real_system_without_elevation()
    {
        var paths = new AppDataPaths(@"C:\WithK-teste");
        var s = new SystemContextProvider(paths, new FakeClock()).Capture();

        Assert.Equal(Environment.GetFolderPath(Environment.SpecialFolder.Windows), s.Folders.Windows);
        Assert.Contains(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), s.Folders.ProgramFiles);
        Assert.NotNull(s.Folders.LocalLow);
        Assert.NotNull(s.Folders.Downloads);
        Assert.NotEmpty(s.InstalledApps);
        Assert.NotEmpty(s.ServiceExecutables);
        Assert.Contains(s.Processes, p => string.Equals(p.ExecutablePath, Environment.ProcessPath, StringComparison.OrdinalIgnoreCase));
        Assert.Contains(s.ProtectedAreas, a => a.Path == paths.Root);

        var policy = new ProtectionPolicy(s, AppRuleCatalog.Empty);
        Assert.True(policy.Evaluate(Path.Join(s.Folders.Windows, "a.txt"), FileAttributes.Normal).IsProtected);
        Assert.True(policy.Evaluate(Path.Join(paths.Root, "a.txt"), FileAttributes.Normal).IsProtected);
        Assert.True(policy.Evaluate(@"C:\.withk\quarantine\a.txt", FileAttributes.Normal).IsProtected);
    }

    [Fact]
    public void Reads_the_arguments_of_a_real_process_and_keeps_only_what_matters()
    {
        using var s = new SandboxBuilder();
        var folder = s.Dir("perfil com espaço");
        var start = new System.Diagnostics.ProcessStartInfo("cmd.exe") { RedirectStandardInput = true, RedirectStandardOutput = true, CreateNoWindow = true };
        foreach (var a in new[] { "/k", "rem", "--user-data-dir=" + folder, "--senha=segredo", @"C:\x\npm-cli.js" })
            start.ArgumentList.Add(a);
        using var process = System.Diagnostics.Process.Start(start)!;
        try
        {
            var arguments = NativeSystem.ProcessArguments(process.Id);
            Assert.NotNull(arguments);
            Assert.Contains("--user-data-dir=" + folder, arguments);

            var found = Assert.Single(new SystemContextProvider(new AppDataPaths(@"C:\WithK-teste"), new FakeClock()).Capture().Processes,
                p => string.Equals(p.DataDirectory, folder, StringComparison.OrdinalIgnoreCase));
            Assert.True(found.ArgumentsRead);
            Assert.Equal(["npm-cli.js"], found.Scripts);
            Assert.DoesNotContain("segredo", found.ToString(), StringComparison.Ordinal);
        }
        finally
        {
            process.StandardInput.Close(); // o cmd termina sozinho
            process.WaitForExit(10_000);
        }
    }

    [Theory]
    [InlineData(@"C:\p\a", "--user-data-dir=C:/p/a/")]
    [InlineData(@"C:\p\a", "--user-data-dir", @"C:\p\a")]
    [InlineData(@"C:\p\a", "-profile", @"C:\p\a")]
    [InlineData(null, "--user-data-dir=relativo")]
    [InlineData(null, "--user-data-dir")]
    [InlineData(null, "--user-data-dir=")]
    [InlineData(null, @"C:\p\a")]
    public void Finds_the_profile_folder_in_the_arguments(string? expected, params string[] arguments) =>
        Assert.Equal(expected, ProcessArguments.Parse(["navegador.exe", .. arguments]).DataDirectory);

    [Theory]
    [InlineData(@"""C:\Apps\Meu App\un.exe"" /S", @"C:\Apps\Meu App\un.exe")]
    [InlineData(@"C:\Apps\Meu App\un.exe /S", @"C:\Apps\Meu App\un.exe")]
    [InlineData(@"C:\Apps\app.exe,0", @"C:\Apps\app.exe")]
    [InlineData(@"C:\Apps\nome.exemplo\app.exe -k", @"C:\Apps\nome.exemplo\app.exe")]
    [InlineData(@"\SystemRoot\System32\drivers\x.sys", @"C:\Windows\System32\drivers\x.sys")]
    [InlineData(@"system32\drivers\x.sys", @"C:\Windows\system32\drivers\x.sys")]
    [InlineData(@"\??\C:\Drv\x.sys", @"C:\Drv\x.sys")]
    [InlineData("MsiExec.exe /X{GUID}", null)]
    [InlineData(@"%NAO_EXISTE_WITHK%\x.exe", null)]
    [InlineData(@"C:\a\..\b\x.exe", null)]
    [InlineData("  ", null)]
    [InlineData(null, null)]
    public void Extracts_file_from_registry_command(string? raw, string? expected) => Assert.Equal(expected, CommandPath.File(raw, Win));

    [Theory]
    [InlineData(@"""C:\Apps\X\""", @"C:\Apps\X")]
    [InlineData("C:/Apps/X/", @"C:\Apps\X")]
    [InlineData("Apps", null)]
    public void Normalizes_declared_directory(string raw, string? expected) => Assert.Equal(expected, CommandPath.Directory(raw));

    [Fact]
    public void Parses_dropbox_accounts()
    {
        var roots = SystemContextProvider.ParseDropbox("""{"personal":{"path":"C:\\Users\\u\\Dropbox","host":1},"business":{"path":"D:\\Empresa"},"x":3}""");
        Assert.Equal([@"C:\Users\u\Dropbox", @"D:\Empresa"], roots.Select(r => r.Path));
    }

    [Fact]
    public void Install_location_behind_a_junction_resolves_to_the_real_folder()
    {
        using var s = new SandboxBuilder();
        var real = s.Dir("real");
        var link = s.Junction("atalho", real);
        Assert.Equal(real, NativeSystem.FinalPath(link), ignoreCase: true);
        Assert.Null(NativeSystem.FinalPath(s.PathOf("nao-existe")));
    }
}
