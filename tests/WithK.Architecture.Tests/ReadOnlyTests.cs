using System.Buffers.Binary;
using System.Reflection;
using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;
using System.Reflection.PortableExecutable;
using WithK.Application;
using WithK.Domain;

namespace WithK.Architecture.Tests;

/// <summary>
/// Nenhum código apaga ou move arquivos, exceto o que cuida dos dados do próprio WithK. Lê o código compilado: uma
/// chamada nova reprova aqui, mesmo que nenhum outro teste a execute.
/// </summary>
public class ReadOnlyTests
{
    private static readonly string[] Types = ["File", "FileInfo", "Directory", "DirectoryInfo", "FileSystemInfo", "FileSystem"];
    private static readonly string[] Methods = ["Delete", "DeleteFile", "DeleteDirectory", "Move", "MoveTo", "MoveFile", "MoveDirectory", "Replace"];
    private static readonly string[] Native = ["Delete", "Move", "Remove", "Replace", "SHFileOperation", "SetFileInformation", "NtSetInformation"];

    [Fact]
    public void Only_the_apps_own_data_is_ever_moved_or_deleted()
    {
        Assert.Empty(Calls(DomainAssembly.Reference));
        Assert.Empty(Calls(ApplicationAssembly.Reference));
        Assert.Empty(Calls(typeof(WithK.App.CompositionRoot).Assembly));
        Assert.Equal(["FileLoggerProvider: Delete", "LastAnalysisStore: Move"], Calls(typeof(WithK.Infrastructure.SystemClock).Assembly));
    }

    private static List<string> Calls(Assembly assembly)
    {
        using var file = File.OpenRead(assembly.Location);
        using var pe = new PEReader(file);
        var md = pe.GetMetadataReader();
        var forbidden = md.MemberReferences
            .Where(h => Methods.Contains(md.GetString(md.GetMemberReference(h).Name)) && TypeName(md, md.GetMemberReference(h).Parent) is { } t && Types.Contains(t))
            .ToDictionary(h => MetadataTokens.GetToken(h), h => md.GetString(md.GetMemberReference(h).Name));

        var found = new SortedSet<string>(StringComparer.Ordinal);
        foreach (var method in md.MethodDefinitions.Select(md.GetMethodDefinition))
        {
            var import = method.GetImport();
            if (!import.Name.IsNil && md.GetString(import.Name) is var native && Native.Any(n => native.StartsWith(n, StringComparison.OrdinalIgnoreCase)))
                found.Add($"{Owner(md, method)}: {native}");
            if (method.RelativeVirtualAddress == 0)
                continue;
            var il = pe.GetMethodBody(method.RelativeVirtualAddress).GetILBytes() ?? [];
            for (var i = 0; i + 5 <= il.Length; i++)
            {
                // call, callvirt, ou ldftn (0xFE 0x06), usado quando o método é passado como delegate.
                if ((il[i] is 0x28 or 0x6F || (il[i] == 0x06 && i > 0 && il[i - 1] == 0xFE))
                    && forbidden.TryGetValue(BinaryPrimitives.ReadInt32LittleEndian(il.AsSpan(i + 1)), out var name))
                    found.Add($"{Owner(md, method)}: {name}");
            }
        }
        return [.. found];
    }

    private static string? TypeName(MetadataReader md, EntityHandle parent) =>
        parent.Kind == HandleKind.TypeReference ? md.GetString(md.GetTypeReference((TypeReferenceHandle)parent).Name) : null;

    /// <summary>Tipo mais externo: métodos assíncronos e lambdas viram tipos aninhados.</summary>
    private static string Owner(MetadataReader md, MethodDefinition method)
    {
        var type = md.GetTypeDefinition(method.GetDeclaringType());
        while (!type.GetDeclaringType().IsNil)
            type = md.GetTypeDefinition(type.GetDeclaringType());
        return md.GetString(type.Name);
    }
}
