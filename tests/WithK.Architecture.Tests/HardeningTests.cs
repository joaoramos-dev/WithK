using System.Reflection;
using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;
using System.Reflection.PortableExecutable;
using System.Runtime.InteropServices;
using WithK.Application;
using WithK.Domain;

namespace WithK.Architecture.Tests;

/// <summary>Garantias que valem para o programa inteiro, lidas do código compilado.</summary>
public class HardeningTests
{
    private static readonly Assembly Assistant = typeof(WithK.Assistant.CredentialStore).Assembly;

    private static readonly Assembly[] All = [DomainAssembly.Reference, ApplicationAssembly.Reference, typeof(WithK.Infrastructure.SystemClock).Assembly, typeof(WithK.App.CompositionRoot).Assembly, Assistant];

    /// <summary>Tipos usados por um assembly, com o namespace.</summary>
    private static List<string> TypesUsedBy(Assembly assembly)
    {
        using var pe = new PEReader(File.OpenRead(assembly.Location));
        var md = pe.GetMetadataReader();
        return [.. md.TypeReferences.Select(md.GetTypeReference).Select(t => $"{md.GetString(t.Namespace)}.{md.GetString(t.Name)}")];
    }

    [Fact]
    public void Only_the_optional_assistant_uses_the_network_and_nothing_starts_other_programs()
    {
        foreach (var assembly in All)
        {
            Assert.DoesNotContain(TypesUsedBy(assembly), t => t.StartsWith("System.Runtime.Remoting", StringComparison.Ordinal)
                || t is "System.Diagnostics.ProcessStartInfo" or "System.Windows.Controls.WebBrowser" or "System.Windows.Navigation.NavigationWindow");
            if (assembly == Assistant)
                continue;
            Assert.DoesNotContain(TypesUsedBy(assembly), t => t.StartsWith("System.Net.", StringComparison.Ordinal));
            Assert.DoesNotContain(assembly.GetReferencedAssemblies(), a => a.Name!.StartsWith("System.Net", StringComparison.Ordinal) || a.Name == "Anthropic");
        }
    }

    /// <summary>Quem fala com a IA não alcança itens, seleção, aprovação, quarentena, remoção nem arquivos.</summary>
    [Fact]
    public void Assistant_only_knows_its_own_contract()
    {
        var types = TypesUsedBy(Assistant);
        Assert.Contains("WithK.Application.Assistant.AssistantQuestion", types);
        Assert.All(types.Where(t => t.StartsWith("WithK.", StringComparison.Ordinal)), t => Assert.StartsWith("WithK.Application.Assistant.", t, StringComparison.Ordinal));
        Assert.DoesNotContain(types, t => t is "System.IO.File" or "System.IO.FileInfo" or "System.IO.Directory" or "System.IO.DirectoryInfo" or "System.IO.FileStream");
    }

    [Fact]
    public void Windows_libraries_come_only_from_system32()
    {
        foreach (var assembly in All)
        {
            using var pe = new PEReader(File.OpenRead(assembly.Location));
            if (pe.GetMetadataReader().GetTableRowCount(System.Reflection.Metadata.Ecma335.TableIndex.ImplMap) == 0)
                continue;
            Assert.Equal(DllImportSearchPath.System32, assembly.GetCustomAttribute<DefaultDllImportSearchPathsAttribute>()?.Paths);
        }
    }

    [Fact]
    public void Cache_rules_are_inside_the_program()
    {
        var infrastructure = typeof(WithK.Infrastructure.SystemClock).Assembly;
        Assert.Contains(infrastructure.GetManifestResourceNames(), n => n.StartsWith("rules/apps/", StringComparison.Ordinal));
        // Ninguém fora dos testes consegue apontar para outra pasta de regras.
        Assert.Single(typeof(WithK.Infrastructure.Apps.JsonAppRuleSource).GetConstructors());
    }
}
