using System.Reflection;
using System.Xml.Linq;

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

    /// <summary>
    /// Com outro tipo de pacote, o Windows desvia o que é gravado em AppData, e a remoção e a devolução falham. A prova
    /// completa, em uma máquina descartável, é <c>tools\test-store.ps1</c>.
    /// </summary>
    [Fact]
    public void Store_package_does_not_redirect_what_the_program_writes()
    {
        XNamespace uap10 = "http://schemas.microsoft.com/appx/manifest/uap/windows10/10";
        var manifest = XDocument.Load(Path.Join(AppContext.BaseDirectory, "AppxManifest.xml"));
        var app = Assert.Single(manifest.Descendants(), e => e.Name.LocalName == "Application");
        Assert.Equal("win32App", app.Attribute(uap10 + "RuntimeBehavior")?.Value);
        Assert.Equal("mediumIL", app.Attribute(uap10 + "TrustLevel")?.Value);
        // Em versões anteriores, win32App exige uma permissão restrita, e a prova não foi feita.
        Assert.True(Version.Parse(manifest.Descendants().Single(e => e.Name.LocalName == "TargetDeviceFamily").Attribute("MinVersion")!.Value) >= new Version(10, 0, 26100, 0));
        Assert.Equal("runFullTrust", Assert.Single(manifest.Descendants().Single(e => e.Name.LocalName == "Capabilities").Elements()).Attribute("Name")?.Value);
    }
}
