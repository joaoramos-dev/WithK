using System.Reflection;

namespace WithK.App.Tests;

/// <summary>O que identifica o programa. O arquivo publicado é conferido por <c>tools\test-release.ps1</c>.</summary>
public class ReleaseTests
{
    private static readonly Assembly App = typeof(CompositionRoot).Assembly;

    [Fact]
    public void Every_part_has_the_same_version()
    {
        var version = App.GetName().Version;
        Assert.All(App.GetReferencedAssemblies().Where(a => a.Name!.StartsWith("WithK.", StringComparison.Ordinal)), a => Assert.Equal(version, a.Version));
        Assert.StartsWith(version!.ToString(3), App.GetCustomAttribute<AssemblyInformationalVersionAttribute>()!.InformationalVersion, StringComparison.Ordinal);
    }

    [Fact]
    public void Notices_travel_inside_the_program_and_name_every_package()
    {
        using var reader = new StreamReader(App.GetManifestResourceStream("THIRD-PARTY-NOTICES.txt")!);
        var text = reader.ReadToEnd();
        foreach (var name in new[] { ".NET Runtime", "Windows Desktop Runtime", "Microsoft.Extensions", "System.IO.Hashing", "CommunityToolkit.Mvvm", "Anthropic", "wpfgfx_cor3.dll", "D3DCompiler_47_cor3.dll" })
            Assert.Contains(name, text, StringComparison.Ordinal);
    }
}
