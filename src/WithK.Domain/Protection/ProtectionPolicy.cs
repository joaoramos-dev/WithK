using WithK.Domain.Apps;
using WithK.Domain.Cleanup;
using WithK.Domain.Files;

namespace WithK.Domain.Protection;

/// <summary>
/// Decide se um arquivo é protegido ou elegível, com o motivo. Princípio: na dúvida, proteger.
/// As regras de proteção são avaliadas em ordem e a primeira que dispara vence; uma regra de cache do catálogo
/// só libera um caminho se nenhuma delas disparar. Sem regra verificável, AppData fica protegido.
/// </summary>
public sealed class ProtectionPolicy
{
    private readonly SystemSnapshot _system;
    private readonly KnownFolders _folders;
    private readonly List<ProtectedArea> _areas;
    private readonly List<(string Directory, string App)> _appDirectories;
    private readonly List<(string Directory, string Label)> _runningDirectories;
    private readonly HashSet<string> _runningExecutables;
    private readonly List<AppRule> _recognized;
    private readonly List<AppRule> _orphans;
    private readonly IReadOnlyList<AppRule> _allRules;
    private readonly List<string> _dataDirectories;

    public ProtectionPolicy(SystemSnapshot system, AppRuleCatalog catalog)
    {
        ArgumentNullException.ThrowIfNull(system);
        ArgumentNullException.ThrowIfNull(catalog);
        _system = system;
        // A regra de temporários libera tudo dentro de TEMP: se a variável apontar para uma pasta comum, é ignorada.
        _folders = IsTemporaryFolder(system.Folders.Temp) ? system.Folders : system.Folders with { Temp = null };

        _areas = [.. system.ProtectedAreas];
        if (_folders.Windows is { } windows)
            _areas.Add(new ProtectedArea(windows, "Pasta do Windows."));
        _areas.AddRange(_folders.ProgramFiles.Select(p => new ProtectedArea(p, "Pasta de programas instalados.")));
        if (_folders.ProgramData is { } programData)
            _areas.Add(new ProtectedArea(programData, "Dados compartilhados de aplicações (ProgramData)."));

        _appDirectories = system.InstalledApps
            .Where(a => a.Directory is not null && IsUsableDirectory(a.Directory) && !IsBroad(a.Directory))
            .Select(a => (a.Directory!, a.DisplayName))
            .ToList();

        // Pasta de processo ou serviço ampla demais (ex.: Downloads): protege só o executável, não a pasta toda.
        _runningDirectories = [];
        _runningExecutables = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var executables = system.Processes.Where(p => p.ExecutablePath is not null).Select(p => (p.ExecutablePath!, $"processo em execução ({p.Name})"))
            .Concat(system.ServiceExecutables.Select(s => (s, "serviço do Windows")));
        foreach (var (exe, label) in executables)
        {
            if (!IsUsableDirectory(exe))
                continue;
            var dir = Path.GetDirectoryName(exe);
            if (dir is null || IsBroad(dir))
                _runningExecutables.Add(exe);
            else
                _runningDirectories.Add((dir, label));
        }

        _dataDirectories = [.. system.Processes.Select(p => p.DataDirectory).OfType<string>().Distinct(StringComparer.OrdinalIgnoreCase)];
        BrowserFoldersKnown = !system.Processes.Any(p => !p.ArgumentsRead && ThrowawayProfiles.IsBrowser(p.Name));
        _allRules = catalog.Rules;
        _recognized = catalog.Rules.Where(r => r.IsRecognized(system)).ToList();
        _orphans = system.InstalledAppsComplete ? catalog.Rules.Except(_recognized).ToList() : [];
    }

    /// <summary>Pastas usadas nas decisões (TEMP fica null se não parecer uma pasta temporária dedicada).</summary>
    public KnownFolders Folders => _folders;

    /// <summary>Regras do catálogo cujas aplicações foram reconhecidas neste sistema.</summary>
    public IReadOnlyList<AppRule> RecognizedRules => _recognized;

    /// <summary>
    /// Regras cujas aplicações não foram encontradas. Vazio se a lista de aplicações não foi lida por completo.
    /// Seus caches são liberados com confiança limitada: um app portátil não aparece como instalado.
    /// </summary>
    public IReadOnlyList<AppRule> OrphanRules => _orphans;

    /// <summary>Verdadeiro se a regra é a do próprio Windows para %TEMP%, e não a de uma aplicação.</summary>
    public bool IsTemporaryRule(string ruleId) => FindRule(ruleId) is { Match.Os: true };

    public AppRule? FindRule(string ruleId) => _allRules.FirstOrDefault(r => string.Equals(r.Id, ruleId, StringComparison.OrdinalIgnoreCase));

    /// <summary>Falso se há um navegador aberto cuja pasta de perfil não pôde ser lida: ele pode estar usando qualquer uma.</summary>
    public bool BrowserFoldersKnown { get; }

    /// <summary>Um programa aberto declara usar a pasta, algo dentro dela ou uma pasta que a contém.</summary>
    public bool IsUsedByProcess(string path) =>
        _dataDirectories.Any(d => PathScope.IsSameOrUnder(path, d) || PathScope.IsSameOrUnder(d, path));

    /// <summary>Quem abriu o programa que usa exatamente esta pasta, ou null se não foi confirmado. Só para informar.</summary>
    public string? OpenerOf(string path) =>
        _system.Processes.FirstOrDefault(p => p.OpenedBy is not null && string.Equals(p.DataDirectory, path, StringComparison.OrdinalIgnoreCase))?.OpenedBy;

    /// <summary>Verdadeiro se existe área protegida, aplicação, processo ou pasta sincronizada em qualquer nível dentro da pasta.</summary>
    public bool ContainsProtectedArea(string directory) =>
        _areas.Select(a => a.Path)
            .Concat(_appDirectories.Select(a => a.Directory))
            .Concat(_runningDirectories.Select(r => r.Directory))
            .Concat(_runningExecutables)
            .Concat(_system.SyncRoots.Select(r => r.Path))
            .Concat(_folders.AppDataRoots())
            .Any(p => PathScope.IsSameOrUnder(p, directory));

    public ProtectionVerdict Evaluate(FileEntry entry) => Evaluate(entry.FullPath, entry.Attributes);

    public ProtectionVerdict Evaluate(string path, FileAttributes attributes)
    {
        ArgumentNullException.ThrowIfNull(path);

        if (PathSafety.Problem(path) is { } problem)
            return ProtectionVerdict.Protect(ProtectionRules.PathSafety, $"Caminho não verificável: {problem}");

        if (CloudPlaceholderPolicy.IsPlaceholder(attributes))
            return ProtectionVerdict.Protect(ProtectionRules.SyncFolder, "Arquivo de sincronização em nuvem (placeholder).");

        if (QuarantineArea.Contains(path))
            return ProtectionVerdict.Protect(ProtectionRules.Quarantine, "Arquivo guardado na quarentena do WithK.");

        foreach (var area in _areas)
        {
            if (PathScope.IsSameOrUnder(path, area.Path))
                return ProtectionVerdict.Protect(ProtectionRules.SystemArea, area.Reason);
        }

        if ((attributes & FileAttributes.System) != 0)
            return ProtectionVerdict.Protect(ProtectionRules.SystemFile, "Arquivo marcado como de sistema.");

        foreach (var root in _system.SyncRoots)
        {
            if (PathScope.IsSameOrUnder(path, root.Path))
                return ProtectionVerdict.Protect(ProtectionRules.SyncFolder, $"Pasta sincronizada pelo {root.Provider}.");
        }

        foreach (var (dir, app) in _appDirectories)
        {
            if (PathScope.IsSameOrUnder(path, dir))
                return ProtectionVerdict.Protect(ProtectionRules.InstalledApp, $"Pasta de instalação de {app}.", app);
        }

        if (_runningExecutables.Contains(path))
            return ProtectionVerdict.Protect(ProtectionRules.RunningApp, "Executável em uso.");
        foreach (var (dir, label) in _runningDirectories)
        {
            if (PathScope.IsSameOrUnder(path, dir))
                return ProtectionVerdict.Protect(ProtectionRules.RunningApp, $"Pasta de {label}.");
        }

        if (SensitiveNames.Category(Path.GetExtension(path)) is { } category)
            return ProtectionVerdict.Protect(ProtectionRules.SensitiveType, $"Tipo protegido: {category}.");

        foreach (var rule in _allRules)
        {
            if (rule.NeverTouch.Any(p => p.Contains(path, _folders)))
                return ProtectionVerdict.Protect(ProtectionRules.AppNeverTouch, $"Dados de {rule.Name} que nunca são tocados.", rule.Name);
        }

        var appDataRoot = _folders.AppDataRoots().FirstOrDefault(r => PathScope.IsSameOrUnder(path, r));
        if (appDataRoot is not null)
        {
            var persistent = path[Path.TrimEndingDirectorySeparator(appDataRoot).Length..]
                .Split('\\', StringSplitOptions.RemoveEmptyEntries)
                .FirstOrDefault(s => SensitiveNames.PersistentNames.Contains(s));
            if (persistent is not null)
                return ProtectionVerdict.Protect(ProtectionRules.PersistentAppData, $"Dado persistente de aplicação (\"{persistent}\").");
        }

        foreach (var rule in _recognized)
        {
            if (rule.Caches.Any(p => p.Contains(path, _folders)))
                return ProtectionVerdict.Allow(ProtectionRules.VerifiedCache, $"Cache de {rule.Name}, por regra verificada.", rule.Name) with { CatalogRuleId = rule.Id };
        }

        foreach (var rule in _orphans)
        {
            if (rule.Caches.Any(p => p.Contains(path, _folders)))
                return ProtectionVerdict.Allow(ProtectionRules.OrphanCache, $"Cache de {rule.Name}, aplicação não encontrada neste sistema.", rule.Name) with { CatalogRuleId = rule.Id };
        }

        if (appDataRoot is not null)
            return ProtectionVerdict.Protect(ProtectionRules.AppDataDefault, "Dados de aplicação sem regra verificável.");

        if (_folders.UserDataFolders().Any(f => PathScope.IsSameOrUnder(path, f)))
            return ProtectionVerdict.Allow(ProtectionRules.UserDocuments, "Dado pessoal do usuário.") with { IsUserData = true };

        return ProtectionVerdict.Allow(ProtectionRules.Default, "Fora de áreas protegidas.");
    }

    /// <summary>
    /// Pastas amplas demais para representar uma única aplicação: raiz de unidade, perfil, AppData, pastas pessoais,
    /// Program Files etc. Um InstallLocation assim (registro malformado) é ignorado em vez de proteger ou liberar tudo.
    /// </summary>
    public bool IsBroad(string directory)
    {
        ArgumentNullException.ThrowIfNull(directory);
        var d = Path.TrimEndingDirectorySeparator(directory);
        if (Path.GetPathRoot(d) is { } root && string.Equals(Path.TrimEndingDirectorySeparator(root), d, StringComparison.OrdinalIgnoreCase))
            return true;
        var broad = new[]
        {
            _folders.UserProfile, _folders.UserProfile is null ? null : Path.GetDirectoryName(_folders.UserProfile),
            _folders.Temp, _folders.Windows, _folders.ProgramData,
            _folders.LocalAppData is null ? null : Path.Join(_folders.LocalAppData, "Programs"),
            _folders.LocalAppData is null ? null : Path.Join(_folders.LocalAppData, "Packages"),
        }
            .Concat(_folders.AppDataRoots())
            .Concat(_folders.UserDataFolders())
            .Concat(_folders.ProgramFiles)
            .OfType<string>();
        return broad.Any(b => string.Equals(Path.TrimEndingDirectorySeparator(b), d, StringComparison.OrdinalIgnoreCase));
    }

    private static bool IsTemporaryFolder(string? path) =>
        path is not null && PathSafety.Problem(path) is null
        && Path.GetFileName(Path.TrimEndingDirectorySeparator(path)) is { } name
        && (name.Equals("Temp", StringComparison.OrdinalIgnoreCase) || name.Equals("Tmp", StringComparison.OrdinalIgnoreCase));

    private static bool IsUsableDirectory(string path) => PathSafety.Problem(path) is null;
}
