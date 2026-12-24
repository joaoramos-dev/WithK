using System.ComponentModel;
using System.Diagnostics;
using System.Text.Json;
using WithK.Application.Abstractions;
using WithK.Domain.Files;
using WithK.Domain.Protection;
using WithK.Infrastructure.Windows;

namespace WithK.Infrastructure.SystemContext;

/// <summary>
/// Monta a foto do sistema a partir do registro, da lista de processos e das pastas conhecidas.
/// Só lê, sem elevação; o que não pôde ser lido fica registrado em <see cref="SystemSnapshot.Gaps"/>.
/// </summary>
public sealed class SystemContextProvider(IAppDataPaths appData, IClock clock) : ISystemContextProvider
{
    /// <summary>Itens que o Windows mantém na raiz de cada unidade.</summary>
    private static readonly string[] VolumeSystemItems =
    [
        "System Volume Information", "$Recycle.Bin", "Recovery", "PerfLogs", "Boot", "EFI", "$WinREAgent", "Config.Msi",
        "Windows", "Windows.old", "Program Files", "Program Files (x86)", "WindowsApps",
        "pagefile.sys", "hiberfil.sys", "swapfile.sys", "bootmgr", "BOOTNXT",
    ];

    public SystemSnapshot Capture(CancellationToken cancellationToken = default)
    {
        var gaps = new List<string>();
        var folders = ReadFolders();
        cancellationToken.ThrowIfCancellationRequested();
        var apps = RegistryReaders.InstalledApps(folders.Windows, gaps);
        var packages = ReadPackages(folders, gaps);
        var appsComplete = gaps.Count == 0;
        var services = RegistryReaders.ServiceExecutables(folders.Windows, gaps);
        cancellationToken.ThrowIfCancellationRequested();
        var processes = ReadProcesses(gaps, cancellationToken);
        var syncRoots = RegistryReaders.SyncRoots(gaps);
        syncRoots.AddRange(OtherSyncRoots(folders, gaps));

        return new SystemSnapshot
        {
            Folders = folders,
            ProtectedAreas = ReadProtectedAreas(folders, gaps),
            // O registro pode apontar por nome curto (8.3) ou junction; o scanner só vê o caminho real. Guarda os dois.
            InstalledApps = [.. apps.SelectMany(a => WithRealPath(a.Directory).Select(d => a with { Directory = d })).Distinct()],
            Packages = packages,
            InstalledAppsComplete = appsComplete,
            Processes = processes,
            ServiceExecutables = [.. services.SelectMany(s => WithRealPath(s)).OfType<string>().Distinct(StringComparer.OrdinalIgnoreCase)],
            SyncRoots = [.. syncRoots.SelectMany(r => WithRealPath(r.Path).OfType<string>().Select(p => r with { Path = p })).Distinct()],
            Gaps = gaps,
            CapturedUtc = clock.UtcNow,
        };
    }

    private static KnownFolders ReadFolders()
    {
        var temp = Path.TrimEndingDirectorySeparator(Path.GetTempPath());
        return new KnownFolders
        {
            UserProfile = Special(Environment.SpecialFolder.UserProfile),
            LocalAppData = Special(Environment.SpecialFolder.LocalApplicationData),
            RoamingAppData = Special(Environment.SpecialFolder.ApplicationData),
            LocalLow = NativeSystem.KnownFolder(NativeSystem.LocalLow),
            Temp = NativeSystem.FinalPath(temp) ?? temp, // TEMP costuma vir em nome curto (8.3)
            Windows = Special(Environment.SpecialFolder.Windows),
            ProgramData = Special(Environment.SpecialFolder.CommonApplicationData),
            ProgramFiles = [.. new[] { Special(Environment.SpecialFolder.ProgramFiles), Special(Environment.SpecialFolder.ProgramFilesX86) }
                .OfType<string>().Distinct(StringComparer.OrdinalIgnoreCase)],
            Documents = Special(Environment.SpecialFolder.MyDocuments),
            Pictures = Special(Environment.SpecialFolder.MyPictures),
            Desktop = Special(Environment.SpecialFolder.DesktopDirectory),
            Videos = Special(Environment.SpecialFolder.MyVideos),
            Music = Special(Environment.SpecialFolder.MyMusic),
            Downloads = NativeSystem.KnownFolder(NativeSystem.Downloads),
        };
    }

    private List<ProtectedArea> ReadProtectedAreas(KnownFolders folders, List<string> gaps)
    {
        var areas = new List<ProtectedArea> { new(appData.Root, "Dados do próprio WithK.") };
        try
        {
            // Só monta caminhos a partir das letras de unidade: nenhuma unidade é acessada.
            foreach (var drive in Environment.GetLogicalDrives())
            {
                areas.AddRange(VolumeSystemItems.Select(item => new ProtectedArea(Path.Join(drive, item), "Área do Windows ou de programas.")));
                areas.Add(new ProtectedArea(Path.Join(drive, ".withk"), "Quarentena do WithK."));
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            gaps.Add($"Unidades: {ex.Message}");
        }

        areas.AddRange(RegistryReaders.OtherProfiles(folders.UserProfile, gaps).Select(p => new ProtectedArea(p, "Perfil de outro usuário ou do sistema.")));

        // AppData ou pastas de sistema redirecionadas por junction: o destino real também fica protegido por inteiro.
        foreach (var folder in folders.AppDataRoots().Concat(folders.ProgramFiles).Append(folders.ProgramData).OfType<string>())
        {
            if (NativeSystem.FinalPath(folder) is { } real && !string.Equals(real, folder, StringComparison.OrdinalIgnoreCase))
                areas.Add(new ProtectedArea(real, "Destino de uma pasta de sistema redirecionada."));
        }
        return areas;
    }

    private static List<AppPackage> ReadPackages(KnownFolders folders, List<string> gaps)
    {
        if (folders.LocalAppData is null)
            return [];
        var root = Path.Join(folders.LocalAppData, "Packages");
        try
        {
            return Directory.Exists(root)
                ? [.. Directory.EnumerateDirectories(root).Select(d => new AppPackage(Path.GetFileName(d), d))]
                : [];
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            gaps.Add($"Pacotes da Store: {ex.Message}");
            return [];
        }
    }

    private static List<RunningProcess> ReadProcesses(List<string> gaps, CancellationToken ct)
    {
        var result = new HashSet<RunningProcess>();
        var hidden = 0;
        foreach (var process in Process.GetProcesses())
        {
            using (process)
            {
                ct.ThrowIfCancellationRequested();
                if (process.Id is 0 or 4) // Idle e System não têm executável
                    continue;
                try
                {
                    var path = NativeSystem.ProcessImagePath(process.Id);
                    if (path is null)
                        hidden++;
                    var arguments = NativeSystem.ProcessArguments(process.Id);
                    var (scripts, data) = ProcessArguments.Parse(arguments ?? []);
                    var found = new RunningProcess(process.ProcessName, path) { ArgumentsRead = arguments is not null, Scripts = scripts };
                    if (data is not null && ThrowawayProfiles.IsBrowser(found.Name))
                        found = found with { OpenedBy = ReadOpener(process) };
                    // TEMP costuma vir em nome curto (8.3); o scanner só vê o caminho real. Guarda os dois.
                    result.UnionWith(WithRealPath(data).Select(d => found with { DataDirectory = d }));
                }
                catch (Exception ex) when (ex is InvalidOperationException or Win32Exception)
                {
                    // O processo terminou durante a leitura.
                }
            }
        }
        if (hidden > 0)
            gaps.Add($"{hidden} processo(s) sem caminho de executável legível.");
        return [.. result];
    }

    /// <summary>
    /// Quem abriu o navegador. O Windows reaproveita números de processo, então só vale quem começou antes dele: um
    /// processo que recebeu o número depois não pode ser a origem.
    /// </summary>
    internal static string? ReadOpener(Process process)
    {
        try
        {
            if (NativeSystem.ParentProcessId(process.Id) is not (> 4 and var id))
                return null;
            var started = process.StartTime;
            using var parent = Process.GetProcessById(id);
            // As partes do próprio navegador informam a mesma pasta: a origem é a do processo principal.
            if (parent.StartTime > started || ThrowawayProfiles.IsBrowser(parent.ProcessName))
                return null;
            var name = NativeSystem.ProcessArguments(id) is { } arguments && ProcessArguments.Package(arguments) is { } package ? package : parent.ProcessName;
            // De novo, depois de ler: o número pode ter mudado de dono no meio.
            using var still = Process.GetProcessById(id);
            return still.StartTime > started ? null : name;
        }
        catch (Exception ex) when (ex is InvalidOperationException or Win32Exception or ArgumentException or NotSupportedException)
        {
            // Um dos dois terminou durante a leitura, ou o Windows negou o acesso.
            return null;
        }
    }

    /// <summary>Provedores fora da Cloud Files API: Dropbox (info.json) e pastas usuais do Google Drive e iCloud.</summary>
    private static List<SyncRoot> OtherSyncRoots(KnownFolders folders, List<string> gaps)
    {
        var roots = new List<SyncRoot>();
        foreach (var name in new[] { "OneDrive", "OneDriveConsumer", "OneDriveCommercial" })
        {
            if (CommandPath.Directory(Environment.GetEnvironmentVariable(name)) is { } path)
                roots.Add(new SyncRoot("OneDrive", path));
        }

        foreach (var appDataRoot in new[] { folders.LocalAppData, folders.RoamingAppData }.OfType<string>())
        {
            var file = Path.Join(appDataRoot, "Dropbox", "info.json");
            try
            {
                if (File.Exists(file))
                    roots.AddRange(ParseDropbox(File.ReadAllText(file)));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
            {
                gaps.Add($"Dropbox: {ex.Message}");
            }
        }

        if (folders.UserProfile is { } profile)
        {
            foreach (var (provider, name) in new[] { ("Google Drive", "Google Drive"), ("Google Drive", "My Drive"), ("iCloud", "iCloudDrive"), ("iCloud", "iCloudPhotos") })
                roots.Add(new SyncRoot(provider, Path.Join(profile, name)));
        }
        return roots;
    }

    internal static IReadOnlyList<SyncRoot> ParseDropbox(string json)
    {
        using var doc = JsonDocument.Parse(json);
        if (doc.RootElement.ValueKind != JsonValueKind.Object)
            return [];
        var roots = new List<SyncRoot>();
        foreach (var account in doc.RootElement.EnumerateObject())
        {
            if (account.Value.ValueKind == JsonValueKind.Object
                && account.Value.TryGetProperty("path", out var path) && path.ValueKind == JsonValueKind.String
                && CommandPath.Directory(path.GetString()) is { } dir)
                roots.Add(new SyncRoot("Dropbox", dir));
        }
        return roots;
    }

    private static IEnumerable<string?> WithRealPath(string? path)
    {
        yield return path;
        if (path is not null && NativeSystem.FinalPath(path) is { } real
            && PathSafety.Problem(real) is null && !string.Equals(real, path, StringComparison.OrdinalIgnoreCase))
            yield return real;
    }

    private static string? Special(Environment.SpecialFolder folder) =>
        Environment.GetFolderPath(folder, Environment.SpecialFolderOption.DoNotVerify) is { Length: > 0 } path ? path : null;
}
