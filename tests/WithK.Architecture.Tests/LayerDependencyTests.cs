using System.Reflection;
using WithK.Application;
using WithK.Domain;

namespace WithK.Architecture.Tests;

/// <summary>Garante a direção das dependências da Clean Architecture (docs/fase-01-arquitetura.md §4).</summary>
public class LayerDependencyTests
{
    private static readonly string[] UiAssemblies = ["PresentationFramework", "PresentationCore", "WindowsBase", "System.Xaml"];

    private static HashSet<string> ReferencesOf(Assembly assembly) =>
        assembly.GetReferencedAssemblies().Select(a => a.Name!).ToHashSet(StringComparer.OrdinalIgnoreCase);

    [Fact]
    public void Domain_depends_on_no_other_layer_nor_ui()
    {
        var refs = ReferencesOf(DomainAssembly.Reference);
        Assert.DoesNotContain("WithK.Application", refs);
        Assert.DoesNotContain("WithK.Infrastructure", refs);
        Assert.DoesNotContain("WithK", refs);
        foreach (var ui in UiAssemblies)
            Assert.DoesNotContain(ui, refs);
    }

    [Fact]
    public void Domain_does_not_use_registry_logging_or_windows_apis()
    {
        var refs = ReferencesOf(DomainAssembly.Reference);
        Assert.DoesNotContain("Microsoft.Win32.Registry", refs);
        Assert.DoesNotContain("Microsoft.Win32.Primitives", refs);
        Assert.DoesNotContain("Microsoft.Extensions.Logging.Abstractions", refs);
    }

    [Fact]
    public void Application_depends_only_on_domain()
    {
        var refs = ReferencesOf(ApplicationAssembly.Reference);
        Assert.DoesNotContain("WithK.Infrastructure", refs);
        Assert.DoesNotContain("WithK", refs);
        foreach (var ui in UiAssemblies)
            Assert.DoesNotContain(ui, refs);
        Assert.DoesNotContain("Microsoft.Win32.Registry", refs);
    }

    [Fact]
    public void Domain_and_application_target_portable_net()
    {
        foreach (var asm in new[] { DomainAssembly.Reference, ApplicationAssembly.Reference })
        {
            // net10.0 puro: sem atributo de plataforma "-windows".
            Assert.Null(asm.GetCustomAttribute<System.Runtime.Versioning.TargetPlatformAttribute>());
        }
    }

    [Fact]
    public void Discovery_ports_expose_only_read_operations()
    {
        // Etapas 1–6 são somente leitura por construção (docs/fase-01-arquitetura.md §4).
        Assert.Equal(["ScanAsync"], typeof(WithK.Application.Abstractions.IFileSystemScanner).GetMethods().Select(m => m.Name));
        Assert.Equal(["Describe"], typeof(WithK.Application.Abstractions.IVolumeInfoProvider).GetMethods().Select(m => m.Name));
        Assert.Equal(["Read"], typeof(WithK.Application.Abstractions.IFileIdentityReader).GetMethods().Select(m => m.Name));
        Assert.Equal(["HashAsync"], typeof(WithK.Application.Abstractions.IContentHasher).GetMethods().Select(m => m.Name));
        Assert.Equal(["Capture"], typeof(WithK.Application.Abstractions.ISystemContextProvider).GetMethods().Select(m => m.Name));
        Assert.Equal(["Load"], typeof(WithK.Application.Abstractions.IAppRuleSource).GetMethods().Select(m => m.Name));
        Assert.Equal(["Check"], typeof(WithK.Application.Abstractions.IFileUsageProbe).GetMethods().Select(m => m.Name));
        Assert.Equal(["FixedDrives"], typeof(WithK.Application.Abstractions.IDriveSpaceProvider).GetMethods().Select(m => m.Name));
        Assert.Equal(["RevealAsync"], typeof(WithK.Application.Abstractions.IFileRevealer).GetMethods().Select(m => m.Name));
    }

    [Fact]
    public void Assistant_depends_only_on_application()
    {
        var refs = ReferencesOf(typeof(WithK.Assistant.CredentialStore).Assembly);
        Assert.DoesNotContain("WithK.Infrastructure", refs);
        Assert.DoesNotContain("WithK", refs);
        foreach (var ui in UiAssemblies)
            Assert.DoesNotContain(ui, refs);
        Assert.DoesNotContain("Anthropic", ReferencesOf(ApplicationAssembly.Reference));
    }

    [Fact]
    public void Infrastructure_does_not_depend_on_ui()
    {
        var refs = ReferencesOf(typeof(WithK.Infrastructure.SystemClock).Assembly);
        Assert.DoesNotContain("WithK", refs);
        foreach (var ui in UiAssemblies)
            Assert.DoesNotContain(ui, refs);
    }
}
