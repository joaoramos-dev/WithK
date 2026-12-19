using System.Diagnostics;
using Microsoft.Win32;

namespace WithK.Core;

/// <summary>Aplicação instalada, lida das chaves de desinstalação do registro.</summary>
public sealed record InstalledApp(string DisplayName, string? Publisher, string? InstallLocation);

/// <summary>
/// Fotografia do estado do sistema usada pela proteção e pela classificação:
/// diretórios protegidos, aplicações instaladas, processos e serviços ativos.
/// Coletada uma vez por varredura; todos os campos podem ser injetados em testes.
/// </summary>
public sealed class SystemContext
{
    public IReadOnlyList<string> ProtectedRoots { get; init; } = Array.Empty<string>();
    public IReadOnlyList<InstalledApp> InstalledApps { get; init; } = Array.Empty<InstalledApp>();

    /// <summary>Diretórios de executáveis de processos em execução.</summary>
    public IReadOnlyList<string> RunningProcessDirs { get; init; } = Array.Empty<string>();

    /// <summary>Nomes (sem extensão) de processos em execução, em minúsculas.</summary>
    public IReadOnlySet<string> RunningProcessNames { get; init; } = new HashSet<string>();

    /// <summary>Diretórios dos binários de serviços registrados.</summary>
    public IReadOnlyList<string> ServiceDirs { get; init; } = Array.Empty<string>();

    /// <summary>Pastas temporárias do usuário (%TEMP%, %LOCALAPPDATA%\Temp).</summary>
    public IReadOnlyList<string> UserTempDirs { get; init; } = Array.Empty<string>();

    public string? LocalAppData { get; init; }
    public string? RoamingAppData { get; init; }
    public string? DownloadsDir { get; init; }

    /// <summary>
    /// Falso quando o NTFS não atualiza a data de último acesso (NtfsDisableLastAccessUpdate).
    /// Nesse caso o último acesso é ignorado como indicador.
    /// </summary>
    public bool LastAccessReliable { get; init; }

    public static SystemContext Capture()
    {
        var installed = ReadInstalledApps();
        var (procDirs, procNames) = ReadRunningProcesses();
        var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        var roaming = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        var profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);

        var temps = new List<string> { Path.GetTempPath() };
        if (!string.IsNullOrEmpty(local))
            temps.Add(Path.Combine(local, "Temp"));

        var roots = BuildProtectedRoots(installed);
        if (!string.IsNullOrEmpty(local))
        {
            // Instalações por usuário (ex.: VS Code, Discord) e componentes do Windows/UWP.
            roots.Add(PathUtil.Normalize(Path.Combine(local, "Programs")));
            roots.Add(PathUtil.Normalize(Path.Combine(local, "Microsoft", "WindowsApps")));
        }

        return new SystemContext
        {
            ProtectedRoots = roots,
            InstalledApps = installed,
            RunningProcessDirs = procDirs,
            RunningProcessNames = procNames,
            ServiceDirs = ReadServiceDirs(),
            UserTempDirs = temps.Select(PathUtil.Normalize).Distinct(StringComparer.OrdinalIgnoreCase).ToList(),
            LocalAppData = NullIfEmpty(local),
            RoamingAppData = NullIfEmpty(roaming),
            DownloadsDir = string.IsNullOrEmpty(profile) ? null : Path.Combine(profile, "Downloads"),
            LastAccessReliable = ReadLastAccessReliable(),
        };
    }

    private static string? NullIfEmpty(string s) => string.IsNullOrEmpty(s) ? null : s;

    /// <summary>Spec §4.1: sistema, programas, ProgramData, boot, recuperação, drivers e apps instalados.</summary>
    internal static List<string> BuildProtectedRoots(IEnumerable<InstalledApp> installed)
    {
        var roots = new List<string>();
        void Add(string? p)
        {
            if (!string.IsNullOrWhiteSpace(p))
                roots.Add(p);
        }

        Add(Environment.GetFolderPath(Environment.SpecialFolder.Windows));
        Add(Environment.GetFolderPath(Environment.SpecialFolder.System));
        Add(Environment.GetFolderPath(Environment.SpecialFolder.SystemX86));
        Add(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles));
        Add(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86));
        Add(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData)); // ProgramData
        Add(Environment.GetFolderPath(Environment.SpecialFolder.CommonStartup));
        Add(Environment.GetFolderPath(Environment.SpecialFolder.Startup));
        Add(Environment.GetEnvironmentVariable("ProgramW6432"));
        Add(Environment.GetEnvironmentVariable("CommonProgramFiles"));
        Add(Environment.GetEnvironmentVariable("CommonProgramFiles(x86)"));

        // Raízes de todas as unidades fixas: boot, recuperação, arquivos de paginação etc.
        foreach (var drive in SafeFixedDrives())
        {
            foreach (var name in new[]
                     {
                         "Boot", "Recovery", "EFI", "$Recycle.Bin", "System Volume Information",
                         "$WinREAgent", "$Windows.~BT", "$Windows.~WS", "Windows.old", "Config.Msi",
                         "Documents and Settings", "PerfLogs", "OneDriveTemp",
                         "bootmgr", "BOOTNXT", "pagefile.sys", "hiberfil.sys", "swapfile.sys", "DumpStack.log",
                         "DumpStack.log.tmp",
                     })
                Add(Path.Combine(drive, name));
        }

        foreach (var app in installed)
        {
            // Ignora InstallLocation vazio ou que seja a raiz de uma unidade (erro comum de instaladores).
            if (!string.IsNullOrWhiteSpace(app.InstallLocation))
            {
                var loc = app.InstallLocation.Trim().Trim('"');
                if (Path.IsPathFullyQualified(loc) && Path.GetPathRoot(loc)?.TrimEnd('\\') != loc.TrimEnd('\\'))
                    Add(loc);
            }
        }

        return roots.Select(PathUtil.Normalize).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
    }

    private static IEnumerable<string> SafeFixedDrives()
    {
        DriveInfo[] drives;
        try { drives = DriveInfo.GetDrives(); }
        catch { yield break; }
        foreach (var d in drives)
        {
            bool ok;
            try { ok = d.DriveType == DriveType.Fixed && d.IsReady; }
            catch { ok = false; }
            if (ok)
                yield return d.RootDirectory.FullName;
        }
    }

    private static List<InstalledApp> ReadInstalledApps()
    {
        var list = new List<InstalledApp>();
        const string key = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall";
        foreach (var hive in new[] { RegistryHive.LocalMachine, RegistryHive.CurrentUser })
        foreach (var view in new[] { RegistryView.Registry64, RegistryView.Registry32 })
        {
            try
            {
                using var root = RegistryKey.OpenBaseKey(hive, view);
                using var uninstall = root.OpenSubKey(key);
                if (uninstall is null)
                    continue;
                foreach (var sub in uninstall.GetSubKeyNames())
                {
                    try
                    {
                        using var k = uninstall.OpenSubKey(sub);
                        var name = k?.GetValue("DisplayName") as string;
                        if (string.IsNullOrWhiteSpace(name))
                            continue;
                        var loc = k!.GetValue("InstallLocation") as string;
                        if (string.IsNullOrWhiteSpace(loc))
                        {
                            // DisplayIcon / UninstallString costumam apontar para o diretório do app.
                            loc = DirFromCommand(k.GetValue("DisplayIcon") as string)
                                  ?? DirFromCommand(k.GetValue("UninstallString") as string);
                            if (loc != null && IsGenericInstallerDir(loc))
                                loc = null;
                        }
                        list.Add(new InstalledApp(name.Trim(), (k.GetValue("Publisher") as string)?.Trim(), loc));
                    }
                    catch { /* chave ilegível: ignora */ }
                }
            }
            catch { /* hive/visão indisponível */ }
        }
        return list;
    }

    private static bool IsGenericInstallerDir(string dir)
    {
        var win = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
        return PathUtil.IsUnder(PathUtil.Normalize(dir), PathUtil.Normalize(win))
               || dir.Contains("Package Cache", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Extrai o diretório de um caminho de comando como "\"C:\x\app.exe\",0" ou "C:\x\uninst.exe /S".</summary>
    internal static string? DirFromCommand(string? cmd)
    {
        if (string.IsNullOrWhiteSpace(cmd))
            return null;
        cmd = cmd.Trim();
        string exe;
        if (cmd.StartsWith('"'))
        {
            int end = cmd.IndexOf('"', 1);
            if (end < 0) return null;
            exe = cmd[1..end];
        }
        else
        {
            int idx = cmd.IndexOf(".exe", StringComparison.OrdinalIgnoreCase);
            exe = idx >= 0 ? cmd[..(idx + 4)] : cmd.Split(',')[0];
        }
        exe = Environment.ExpandEnvironmentVariables(exe);
        if (!Path.IsPathFullyQualified(exe))
            return null;
        return Path.GetDirectoryName(exe);
    }

    private static (List<string> dirs, HashSet<string> names) ReadRunningProcesses()
    {
        var dirs = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var p in Process.GetProcesses())
        {
            using (p)
            {
                try { names.Add(p.ProcessName.ToLowerInvariant()); } catch { }
                try
                {
                    var file = p.MainModule?.FileName;
                    var dir = file is null ? null : Path.GetDirectoryName(file);
                    if (dir != null)
                        dirs.Add(PathUtil.Normalize(dir));
                }
                catch { /* acesso negado a processos protegidos/elevados */ }
            }
        }
        return (dirs.ToList(), names);
    }

    private static List<string> ReadServiceDirs()
    {
        var dirs = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        try
        {
            using var services = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Services");
            if (services is null) return new();
            foreach (var name in services.GetSubKeyNames())
            {
                try
                {
                    using var k = services.OpenSubKey(name);
                    var dir = DirFromCommand(k?.GetValue("ImagePath") as string);
                    if (dir != null)
                        dirs.Add(PathUtil.Normalize(dir));
                }
                catch { }
            }
        }
        catch { }
        return dirs.ToList();
    }

    private static bool ReadLastAccessReliable()
    {
        try
        {
            using var k = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Control\FileSystem");
            var v = k?.GetValue("NtfsDisableLastAccessUpdate");
            if (v is int i)
                return (i & 1) == 0; // bit 0 = desabilitado
        }
        catch { }
        return false; // na dúvida, não confiar
    }
}
