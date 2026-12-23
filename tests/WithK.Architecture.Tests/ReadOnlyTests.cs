using System.Buffers.Binary;
using System.Reflection;
using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;
using System.Reflection.PortableExecutable;
using WithK.Application;
using WithK.Domain;

namespace WithK.Architecture.Tests;

/// <summary>
/// Nenhum código apaga arquivos do usuário, e só um caminho os move: confirmação na tela de revisão, executor (ou
/// desfazer), arquivo preso e renomeação. Lê o código compilado: uma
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
        Assert.Empty(Calls(typeof(WithK.Assistant.CredentialStore).Assembly));
        Assert.Equal(["AssistantSettingsStore: Move", "FileLoggerProvider: Delete", "LastAnalysisStore: Move", "NativeFile: SetFileInformationByHandle", "OperationJournal: Move", "QuarantineStore: Delete"], Calls(typeof(WithK.Infrastructure.SystemClock).Assembly));
    }

    [Fact]
    public void Only_a_confirmation_on_the_review_screen_can_move_user_files()
    {
        var app = typeof(WithK.App.CompositionRoot).Assembly;
        var infrastructure = typeof(WithK.Infrastructure.SystemClock).Assembly;
        Assembly[] all = [DomainAssembly.Reference, ApplicationAssembly.Reference, infrastructure, app, typeof(WithK.Assistant.CredentialStore).Assembly];

        Assert.Equal(["RemovalViewModel"], Callers(all, "RemovalApproval", "Grant"));
        Assert.Equal(["RemovalViewModel"], Callers(all, "RemovalExecutor", "ExecuteAsync"));
        Assert.Equal(["RemovalViewModel"], Callers(all, "OperationRecovery", "RestoreAsync"));
        Assert.Equal(["OperationRecovery", "RemovalExecutor"], Callers(all, "IHeldFile", "MoveTo"));
        Assert.Equal(["FileHolder"], Callers(all, "NativeFile", "Rename"));
        Assert.Equal(["QuarantineViewModel"], Callers(all, "OperationRecovery", "RestoreItemsAsync"));
    }

    [Fact]
    public void Only_the_purge_review_can_delete_for_good()
    {
        Assembly[] all = [DomainAssembly.Reference, ApplicationAssembly.Reference, typeof(WithK.Infrastructure.SystemClock).Assembly, typeof(WithK.App.CompositionRoot).Assembly, typeof(WithK.Assistant.CredentialStore).Assembly];
        Assert.Equal(["PurgeViewModel"], Callers(all, "PurgeApproval", "Grant"));
        Assert.Equal(["PurgeViewModel"], Callers(all, "QuarantinePurger", "ExecuteAsync"));
        Assert.Equal(["QuarantinePurger"], Callers(all, "IHeldFile", "Delete"));
        Assert.Equal(["FileHolder"], Callers(all, "NativeFile", "Delete"));
        // Só o manifesto e a pasta vazia de uma operação.
        Assert.Equal(["QuarantinePurger"], Callers(all, "IQuarantineStore", "RemoveIfEmpty"));
    }

    /// <summary>Só o teste da página e a pergunta de um item falam com a IA, e só o bloco dela mostra a resposta.</summary>
    [Fact]
    public void Only_two_clicks_can_ask_the_assistant()
    {
        Assembly[] all = [DomainAssembly.Reference, ApplicationAssembly.Reference, typeof(WithK.Infrastructure.SystemClock).Assembly, typeof(WithK.App.CompositionRoot).Assembly];
        Assert.Equal(["AssistantViewModel", "QuestionViewModel"], Callers(all, "IExplanationProvider", "AskAsync"));
        Assert.Equal(["AssistantViewModel", "QuestionViewModel"], Callers(all, "AssistantOpinion", "Parse"));
        Assert.Equal(["QuestionViewModel"], Callers(all, "AssistantQuestion", "For"));
    }

    /// <summary>Tipos que chamam um método, no próprio assembly dele ou em outro.</summary>
    private static List<string> Callers(IEnumerable<Assembly> assemblies, string type, string method) => [.. assemblies.SelectMany(assembly =>
    {
        using var file = File.OpenRead(assembly.Location);
        using var pe = new PEReader(file);
        var md = pe.GetMetadataReader();
        var targets = md.MemberReferences
            .Where(h => md.GetString(md.GetMemberReference(h).Name) == method && TypeName(md, md.GetMemberReference(h).Parent) == type)
            .Select(h => MetadataTokens.GetToken(h))
            .Concat(md.MethodDefinitions
                .Where(h => md.GetString(md.GetMethodDefinition(h).Name) == method && md.GetString(md.GetTypeDefinition(md.GetMethodDefinition(h).GetDeclaringType()).Name) == type)
                .Select(h => MetadataTokens.GetToken(h)))
            .ToDictionary(t => t, _ => method);
        return Uses(pe, md, targets).Select(u => u.Owner).ToList();
    }).Distinct().Order(StringComparer.Ordinal)];

    private static List<string> Calls(Assembly assembly)
    {
        using var file = File.OpenRead(assembly.Location);
        using var pe = new PEReader(file);
        var md = pe.GetMetadataReader();
        var forbidden = md.MemberReferences
            .Where(h => Methods.Contains(md.GetString(md.GetMemberReference(h).Name)) && TypeName(md, md.GetMemberReference(h).Parent) is { } t && Types.Contains(t))
            .ToDictionary(h => MetadataTokens.GetToken(h), h => md.GetString(md.GetMemberReference(h).Name));

        var found = new SortedSet<string>(Uses(pe, md, forbidden).Select(u => $"{u.Owner}: {u.Name}"), StringComparer.Ordinal);
        foreach (var method in md.MethodDefinitions.Select(md.GetMethodDefinition))
        {
            var import = method.GetImport();
            if (!import.Name.IsNil && md.GetString(import.Name) is var native && Native.Any(n => native.StartsWith(n, StringComparison.OrdinalIgnoreCase)))
                found.Add($"{Owner(md, method)}: {native}");
        }
        return [.. found];
    }

    private static IEnumerable<(string Owner, string Name)> Uses(PEReader pe, MetadataReader md, Dictionary<int, string> targets)
    {
        foreach (var method in md.MethodDefinitions.Select(md.GetMethodDefinition))
        {
            if (method.RelativeVirtualAddress == 0)
                continue;
            var il = pe.GetMethodBody(method.RelativeVirtualAddress).GetILBytes() ?? [];
            for (var i = 0; i + 5 <= il.Length; i++)
            {
                // call, callvirt, ou ldftn (0xFE 0x06), usado quando o método é passado como delegate.
                if ((il[i] is 0x28 or 0x6F || (il[i] == 0x06 && i > 0 && il[i - 1] == 0xFE))
                    && targets.TryGetValue(BinaryPrimitives.ReadInt32LittleEndian(il.AsSpan(i + 1)), out var name))
                    yield return (Owner(md, method), name);
            }
        }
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
