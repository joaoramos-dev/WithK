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
    [InlineData("ferramenta", @"C:\n\_npx\1\node_modules\ferramenta\dist\index.js")]
    [InlineData("ferramenta", "--inspect", "C:/p/node_modules/outra/node_modules/ferramenta/cli.mjs", @"C:\x\node_modules\depois\a.js")]
    [InlineData("@time/ferramenta", @"C:\p\node_modules\@time\ferramenta\cli.js")]
    [InlineData(null, @"C:\Users\u\projeto secreto\servidor.js")]
    [InlineData("ferramenta", @"C:\n\_npx\1\node_modules\.bin\\..\ferramenta\dist\index.js")]
    [InlineData(null, @"C:\p\node_modules\.bin\ferramenta\a.js")]
    [InlineData(null, @"C:\p\node_modules\solto.js")]
    [InlineData(null, @"C:\p\node_modules\nome com espaço\a.js")]
    [InlineData(null, "--senha=segredo")]
    [InlineData(null)]
    public void Finds_the_package_that_a_script_belongs_to(string? expected, params string[] arguments) =>
        Assert.Equal(expected, ProcessArguments.Package(["node.exe", .. arguments]));

    [Fact]
    public void Origin_is_the_real_parent_and_unknown_after_it_ends()
    {
        // cmd (origem) abre outro cmd, que fica no lugar do navegador.
        var start = new System.Diagnostics.ProcessStartInfo("cmd.exe", "/d /k cmd /d /k") { RedirectStandardInput = true, RedirectStandardOutput = true, CreateNoWindow = true };
        using var parent = System.Diagnostics.Process.Start(start)!;
        System.Diagnostics.Process? child = null;
        try
        {
            Assert.True(SpinWait.SpinUntil(() => (child = ChildOf(parent.Id)) is not null, 10_000));
            Assert.Equal("cmd", SystemContextProvider.ReadOpener(child!));
            Assert.Equal(Environment.ProcessId, NativeSystem.ParentProcessId(parent.Id));
            parent.Kill(); // só a origem
            parent.WaitForExit(10_000);
            Assert.Null(SystemContextProvider.ReadOpener(child!));
        }
        finally
        {
            foreach (var p in new[] { child, parent }.OfType<System.Diagnostics.Process>().Where(p => !p.HasExited))
                p.Kill();
            child?.Dispose();
        }
        Assert.Null(NativeSystem.ParentProcessId(-1));

        static System.Diagnostics.Process? ChildOf(int id) =>
            System.Diagnostics.Process.GetProcessesByName("cmd").FirstOrDefault(p => NativeSystem.ParentProcessId(p.Id) == id);
    }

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
