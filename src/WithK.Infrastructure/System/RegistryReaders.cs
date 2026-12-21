using System.Security;
using Microsoft.Win32;
using WithK.Domain.Protection;

namespace WithK.Infrastructure.SystemContext;

/// <summary>Leituras do registro para a foto do sistema. Chaves são sempre abertas sem permissão de escrita.</summary>
internal static class RegistryReaders
{
    private const string Uninstall = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall";
    private const string Services = @"SYSTEM\CurrentControlSet\Services";
    private const string ProfileList = @"SOFTWARE\Microsoft\Windows NT\CurrentVersion\ProfileList";
    private const string SyncRootManager = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Explorer\SyncRootManager";
    private const string OneDriveAccounts = @"Software\Microsoft\OneDrive\Accounts";

    internal static List<InstalledApp> InstalledApps(string? windows, List<string> gaps)
    {
        var apps = new HashSet<InstalledApp>();
        foreach (var hive in new[] { RegistryHive.LocalMachine, RegistryHive.CurrentUser })
        {
            foreach (var view in new[] { RegistryView.Registry64, RegistryView.Registry32 })
            {
                ForEachSubKey(hive, view, Uninstall, gaps, (_, key) =>
                {
                    if (Text(key, "DisplayName") is { } name)
                        apps.Add(new InstalledApp(name.Trim(), Text(key, "Publisher"), AppDirectory(key, windows)));
                });
            }
        }
        return [.. apps];
    }

    internal static List<string> ServiceExecutables(string? windows, List<string> gaps)
    {
        var paths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        ForEachSubKey(RegistryHive.LocalMachine, RegistryView.Registry64, Services, gaps, (_, key) =>
        {
            if (CommandPath.File(Text(key, "ImagePath"), windows) is { } path)
                paths.Add(path);
        });
        return [.. paths];
    }

    /// <summary>Perfis de outros usuários da máquina: nunca tocados, mesmo que a análise rode com acesso a eles.</summary>
    internal static List<string> OtherProfiles(string? currentProfile, List<string> gaps)
    {
        var profiles = new List<string>();
        ForEachSubKey(RegistryHive.LocalMachine, RegistryView.Registry64, ProfileList, gaps, (_, key) =>
        {
            if (CommandPath.Directory(Text(key, "ProfileImagePath")) is { } path
                && !string.Equals(path, currentProfile, StringComparison.OrdinalIgnoreCase))
                profiles.Add(path);
        });
        return profiles;
    }

    /// <summary>Raízes registradas na Cloud Files API (qualquer provedor) e contas do OneDrive do usuário.</summary>
    internal static List<SyncRoot> SyncRoots(List<string> gaps)
    {
        var roots = new List<SyncRoot>();
        ForEachSubKey(RegistryHive.LocalMachine, RegistryView.Registry64, SyncRootManager, gaps, (name, key) =>
        {
            using var users = key.OpenSubKey("UserSyncRoots");
            foreach (var value in users?.GetValueNames() ?? [])
            {
                if (CommandPath.Directory(Text(users!, value)) is { } path)
                    roots.Add(new SyncRoot(name.Split('!')[0], path));
            }
        });
        ForEachSubKey(RegistryHive.CurrentUser, RegistryView.Default, OneDriveAccounts, gaps, (_, key) =>
        {
            if (CommandPath.Directory(Text(key, "UserFolder")) is { } path)
                roots.Add(new SyncRoot("OneDrive", path));
        });
        return roots;
    }

    private static string? AppDirectory(RegistryKey key, string? windows)
    {
        if (CommandPath.Directory(Text(key, "InstallLocation")) is { } declared)
            return declared;
        foreach (var value in new[] { "DisplayIcon", "UninstallString" })
        {
            if (CommandPath.File(Text(key, value), windows) is { } file
                && Path.GetDirectoryName(file) is { } dir
                && !dir.Contains("Package Cache", StringComparison.OrdinalIgnoreCase)
                && (windows is null || !Domain.Files.PathScope.IsSameOrUnder(dir, windows)))
                return dir;
        }
        return null;
    }

    private static void ForEachSubKey(RegistryHive hive, RegistryView view, string path, List<string> gaps, Action<string, RegistryKey> read)
    {
        try
        {
            using var root = RegistryKey.OpenBaseKey(hive, view);
            using var parent = root.OpenSubKey(path, writable: false);
            foreach (var name in parent?.GetSubKeyNames() ?? [])
            {
                try
                {
                    using var key = parent!.OpenSubKey(name, writable: false);
                    if (key is not null)
                        read(name, key);
                }
                catch (Exception ex) when (IsReadFailure(ex))
                {
                    gaps.Add($"Registro {hive}\\{path}\\{name}: {ex.Message}");
                }
            }
        }
        catch (Exception ex) when (IsReadFailure(ex))
        {
            gaps.Add($"Registro {hive}\\{path}: {ex.Message}");
        }
    }

    private static string? Text(RegistryKey key, string name) => key.GetValue(name) as string is { } s && !string.IsNullOrWhiteSpace(s) ? s : null;

    private static bool IsReadFailure(Exception ex) => ex is SecurityException or UnauthorizedAccessException or IOException;
}
