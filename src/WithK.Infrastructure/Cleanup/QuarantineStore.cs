using System.Security.AccessControl;
using System.Security.Principal;
using WithK.Application.Abstractions;
using WithK.Domain.Cleanup;
using WithK.Domain.Files;
using WithK.Infrastructure.Windows;

namespace WithK.Infrastructure.Cleanup;

/// <summary>
/// Quarentena em <c>&lt;unidade&gt;\.withk\quarantine\&lt;usuário&gt;\&lt;operação&gt;</c>. As pastas nascem com acesso só para o
/// usuário, o sistema e administradores. Se já existirem de outro jeito (link, outro dono, acesso aberto), não são usadas.
/// </summary>
public sealed class QuarantineStore : IQuarantineStore
{
    internal const string Extension = ".withk";
    private const string Manifest = "manifest.jsonl";
    private readonly Func<string, string> _locate;

    public QuarantineStore()
        : this(root => root)
    {
    }

    /// <summary>Permite criar a quarentena em outra pasta do mesmo volume (testes).</summary>
    internal QuarantineStore(Func<string, string> locate) => _locate = locate;

    public RemovalRefusal? Check(string volumeRoot)
    {
        try
        {
            foreach (var directory in Levels(volumeRoot))
            {
                if (!Directory.Exists(directory))
                    return File.Exists(directory) ? RemovalRefusal.QuarantineUnsafe : null;
                if (!IsSafe(directory))
                    return RemovalRefusal.QuarantineUnsafe;
            }
            return null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return RemovalRefusal.QuarantineUnsafe;
        }
    }

    public IQuarantineFolder Create(string volumeRoot, string operationId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(operationId);
        var last = "";
        foreach (var directory in Levels(volumeRoot).Append(Path.Join(Levels(volumeRoot)[^1], operationId)))
        {
            last = directory;
            if (!Directory.Exists(directory))
                new DirectoryInfo(directory).Create(PrivateAccess());
            // Confere também a recém-criada: outro processo pode ter criado a pasta primeiro.
            if (!IsSafe(directory))
                throw new UnauthorizedAccessException($"A pasta de quarentena não é segura: {directory}");
        }
        var top = new DirectoryInfo(Levels(volumeRoot)[0]);
        if ((top.Attributes & FileAttributes.Hidden) == 0)
            top.Attributes |= FileAttributes.Hidden;
        return new Folder(last);
    }

    public bool PrepareReturn(string directory)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(directory);
        try
        {
            // Sobe até o que já existe: criar pastas através de um link as poria em outro lugar.
            var existing = directory;
            while (!Directory.Exists(existing))
            {
                if (Path.GetDirectoryName(existing) is not { } parent)
                    return false;
                existing = parent;
            }
            if (!IsReal(existing))
                return false;
            Directory.CreateDirectory(directory);
            return IsReal(directory);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    public IReadOnlyList<QuarantinedFolder>? List(string volumeRoot)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(volumeRoot);
        try
        {
            if (!Directory.Exists(volumeRoot) || Check(volumeRoot) is not null)
                return null;
            var own = new DirectoryInfo(Levels(volumeRoot)[^1]);
            return !own.Exists ? [] : [.. own.EnumerateDirectories()
                .Where(d => IsOperationId(d.Name) && (d.Attributes & FileAttributes.ReparsePoint) == 0)
                .Select(d => new QuarantinedFolder(d.Name, d.EnumerateFiles().Where(f => !IsManifest(f.Name)).ToDictionary(f => f.FullName, f => f.Length, StringComparer.OrdinalIgnoreCase)))];
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    public IReadOnlyList<OperationEntry> ReadManifest(string volumeRoot, string operationId)
    {
        try
        {
            return [.. DurableLines.Read<OperationEntry>(Path.Join(FolderOf(volumeRoot, operationId), Manifest)).Where(e => e.IsSound)];
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return [];
        }
    }

    public bool IsOwn(string path, string operationId) =>
        PathSafety.Problem(path) is null && path.EndsWith(Extension, StringComparison.OrdinalIgnoreCase) && Path.GetPathRoot(path) is { Length: > 0 } root
        && string.Equals(Path.GetDirectoryName(path), FolderOf(root, operationId), StringComparison.OrdinalIgnoreCase);

    public bool IsReachable(string path) => Path.GetDirectoryName(path) is { } directory && Directory.Exists(directory);

    public void RemoveIfEmpty(string volumeRoot, string operationId)
    {
        try
        {
            var directory = FolderOf(volumeRoot, operationId);
            if (!Directory.Exists(directory) || !IsSafe(directory) || Directory.EnumerateFileSystemEntries(directory).Any(e => !IsManifest(Path.GetFileName(e))))
                return;
            File.Delete(Path.Join(directory, Manifest));
            // Sem recursão: se algo apareceu na pasta neste instante, o Windows recusa.
            Directory.Delete(directory, recursive: false);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Uma pasta vazia a mais não atrapalha.
        }
    }

    private string FolderOf(string volumeRoot, string operationId) => IsOperationId(operationId)
        ? Path.Join(Levels(volumeRoot)[^1], operationId)
        : throw new ArgumentException("Identificador de operação inválido.", nameof(operationId));

    private static bool IsOperationId(string name) => name.Length > 0 && name.All(c => char.IsAsciiLetterOrDigit(c) || c == '-');

    private static bool IsManifest(string name) => string.Equals(name, Manifest, StringComparison.OrdinalIgnoreCase);

    private string[] Levels(string volumeRoot)
    {
        var top = Path.Join(_locate(volumeRoot), QuarantineArea.TopFolder);
        var quarantine = Path.Join(top, QuarantineArea.Folder);
        return [top, quarantine, Path.Join(quarantine, CurrentUser().Value)];
    }

    private static bool IsReal(string directory) => string.Equals(
        NativeFile.DirectoryFinalPath(directory), Path.TrimEndingDirectorySeparator(directory) is var d && d.EndsWith(':') ? d + "\\" : d, StringComparison.OrdinalIgnoreCase);

    private static bool IsSafe(string directory)
    {
        if (!IsReal(directory))
            return false;
        var trusted = Trusted();
        var security = new DirectoryInfo(directory).GetAccessControl(AccessControlSections.Owner | AccessControlSections.Access);
        return trusted.Contains(security.GetOwner(typeof(SecurityIdentifier)))
            && security.GetAccessRules(includeExplicit: true, includeInherited: true, typeof(SecurityIdentifier))
                .Cast<FileSystemAccessRule>()
                .Where(r => r.AccessControlType == AccessControlType.Allow)
                .All(r => trusted.Contains(r.IdentityReference));
    }

    private static DirectorySecurity PrivateAccess()
    {
        var security = new DirectorySecurity();
        security.SetAccessRuleProtection(isProtected: true, preserveInheritance: false);
        foreach (var identity in Trusted())
            security.AddAccessRule(new FileSystemAccessRule(identity, FileSystemRights.FullControl, InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit, PropagationFlags.None, AccessControlType.Allow));
        return security;
    }

    private static IdentityReference[] Trusted() =>
    [
        CurrentUser(),
        new SecurityIdentifier(WellKnownSidType.LocalSystemSid, null),
        new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid, null),
    ];

    private static SecurityIdentifier CurrentUser()
    {
        using var identity = WindowsIdentity.GetCurrent();
        return identity.User ?? throw new UnauthorizedAccessException("Usuário atual não identificado.");
    }

    private sealed class Folder(string directory) : IQuarantineFolder
    {
        private readonly DurableLines _manifest = new(Path.Join(directory, Manifest));

        // Sem a extensão original: nada ali é executado, indexado ou aberto por engano.
        public string PathFor(int number) => Path.Join(directory, number.ToString("D6", System.Globalization.CultureInfo.InvariantCulture) + Extension);

        public void Record(OperationEntry entry) => _manifest.Write(entry);

        public void Dispose() => _manifest.Dispose();
    }
}
