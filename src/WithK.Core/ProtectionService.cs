namespace WithK.Core;

/// <summary>
/// Camada de proteção conservadora (spec §4). Toda decisão é "na dúvida, preservar".
/// É consultada na varredura (para não descer em áreas protegidas) e de novo
/// imediatamente antes de qualquer remoção.
/// </summary>
public sealed class ProtectionService
{
    private readonly SystemContext _ctx;
    private readonly List<string> _protectedRoots;
    private readonly List<string> _activeDirs;

    /// <summary>Extensões de binários/componentes que nunca são recomendadas fora de pastas temporárias.</summary>
    public static readonly HashSet<string> BinaryExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".exe", ".dll", ".sys", ".drv", ".ocx", ".cpl", ".scr", ".msc", ".mui", ".efi",
        ".winmd", ".node", ".pyd", ".so", ".com", ".ax", ".tlb", ".manifest",
    };

    /// <summary>Arquivos de configuração/estado que podem conter dados do usuário.</summary>
    public static readonly HashSet<string> SensitiveExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".ini", ".config", ".json", ".xml", ".db", ".sqlite", ".sqlite3", ".mdb", ".accdb", ".pst", ".ost",
        ".kdbx", ".pfx", ".p12", ".key", ".pem", ".wallet", ".dat", ".reg", ".lnk", ".url",
    };

    public ProtectionService(SystemContext ctx)
    {
        _ctx = ctx;
        // Raízes canonicalizadas e também na forma textual, para cobrir caminhos equivalentes.
        _protectedRoots = ctx.ProtectedRoots
            .SelectMany(r => new[] { PathUtil.Normalize(r), PathUtil.Canonicalize(r) })
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
        _activeDirs = ctx.RunningProcessDirs.Concat(ctx.ServiceDirs)
            .SelectMany(r => new[] { PathUtil.Normalize(r), PathUtil.Canonicalize(r) })
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    public SystemContext Context => _ctx;

    /// <summary>
    /// True se o caminho está dentro de uma área protegida. Usado na varredura para
    /// não descer nessas áreas. Diferente de <see cref="GetProtectionReason"/>, não
    /// bloqueia ancestrais (varrer "C:\" é permitido; "C:\Windows" é pulado).
    /// </summary>
    public bool IsInsideProtectedArea(string path)
    {
        var normalized = PathUtil.Normalize(path);
        var canonical = PathUtil.Canonicalize(normalized);
        foreach (var candidate in new[] { normalized, canonical })
        {
            foreach (var root in _protectedRoots)
                if (PathUtil.IsUnder(candidate, root))
                    return true;
            foreach (var dir in _activeDirs)
                if (PathUtil.IsUnder(candidate, dir))
                    return true;
        }
        return false;
    }

    /// <summary>
    /// Verifica se o caminho é protegido contra remoção. Retorna o motivo, ou null se não for.
    /// Avalia o caminho textual e o canônico (após seguir links/junctions). Também protege
    /// ancestrais de áreas protegidas, para que nunca se remova uma pasta que as contenha.
    /// </summary>
    public string? GetProtectionReason(string path)
    {
        var normalized = PathUtil.Normalize(path);
        var canonical = PathUtil.Canonicalize(normalized);

        foreach (var candidate in new[] { normalized, canonical })
        {
            foreach (var root in _protectedRoots)
                if (PathUtil.IsUnder(candidate, root))
                    return $"Dentro de diretório protegido: {root}";

            // Ancestral de raiz protegida (ex.: remover "C:\" ou "C:\Program Files" inteiro).
            foreach (var root in _protectedRoots)
                if (PathUtil.IsUnder(root, candidate))
                    return $"Contém diretório protegido: {root}";

            foreach (var dir in _activeDirs)
                if (PathUtil.IsUnder(candidate, dir) || PathUtil.IsUnder(dir, candidate))
                    return $"Relacionado a processo ou serviço ativo: {dir}";
        }

        // Raiz de unidade e pastas-raiz do perfil nunca são alvo.
        if (Path.GetPathRoot(normalized)?.TrimEnd('\\').Equals(normalized.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase) == true)
            return "Raiz de unidade";
        if (IsProfileRootFolder(normalized) || IsProfileRootFolder(canonical))
            return "Pasta essencial do perfil do usuário";

        return null;
    }

    private static readonly Environment.SpecialFolder[] ProfileFolders =
    {
        Environment.SpecialFolder.UserProfile, Environment.SpecialFolder.MyDocuments,
        Environment.SpecialFolder.Desktop, Environment.SpecialFolder.MyPictures,
        Environment.SpecialFolder.MyMusic, Environment.SpecialFolder.MyVideos,
        Environment.SpecialFolder.ApplicationData, Environment.SpecialFolder.LocalApplicationData,
        Environment.SpecialFolder.Favorites, Environment.SpecialFolder.StartMenu,
    };

    private bool IsProfileRootFolder(string path)
    {
        foreach (var f in ProfileFolders)
        {
            var p = Environment.GetFolderPath(f);
            if (!string.IsNullOrEmpty(p) && PathUtil.Normalize(p).Equals(path, StringComparison.OrdinalIgnoreCase))
                return true;
        }
        foreach (var t in _ctx.UserTempDirs)
            if (t.Equals(path, StringComparison.OrdinalIgnoreCase))
                return true; // a pasta Temp em si; o conteúdo pode ser analisado
        if (_ctx.DownloadsDir != null && PathUtil.Normalize(_ctx.DownloadsDir).Equals(path, StringComparison.OrdinalIgnoreCase))
            return true;
        // ...\AppData, ...\AppData\LocalLow
        var name = Path.GetFileName(path);
        if (name.Equals("AppData", StringComparison.OrdinalIgnoreCase) || name.Equals("LocalLow", StringComparison.OrdinalIgnoreCase))
            return true;
        return false;
    }

    /// <summary>True se o diretório parece ser uma instalação de aplicação (contém executáveis).</summary>
    public static bool LooksLikeAppDirectory(string dir)
    {
        try
        {
            var opts = new EnumerationOptions { IgnoreInaccessible = true, RecurseSubdirectories = false };
            return Directory.EnumerateFiles(dir, "*.exe", opts).Any()
                   || Directory.EnumerateFiles(dir, "*.dll", opts).Take(3).Count() >= 3;
        }
        catch
        {
            return true; // não foi possível verificar: preservar
        }
    }

    /// <summary>
    /// True se o arquivo está aberto/bloqueado por outro processo.
    /// Abre só para leitura, sem compartilhamento de escrita; não modifica o arquivo.
    /// </summary>
    public static bool IsLocked(string file)
    {
        try
        {
            using var fs = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
            return false;
        }
        catch (FileNotFoundException) { return false; }
        catch (DirectoryNotFoundException) { return false; }
        catch (UnauthorizedAccessException) { return true; }
        catch (IOException) { return true; }
    }

    /// <summary>
    /// Procura a aplicação instalada que "possui" uma pasta de AppData pelo nome do segmento
    /// (ex.: AppData\Local\Discord -> "Discord"). Comparação por nome e fabricante.
    /// </summary>
    public InstalledApp? FindOwningApp(string appFolderName)
    {
        var key = Simplify(appFolderName);
        if (key.Length < 3)
            return null;
        foreach (var app in _ctx.InstalledApps)
        {
            var name = Simplify(app.DisplayName);
            var pub = app.Publisher is null ? string.Empty : Simplify(app.Publisher);
            if (name.Contains(key) || (key.Length >= 4 && name.Length >= 4 && key.Contains(name)) ||
                (pub.Length >= 4 && (pub.Contains(key) || key.Contains(pub))))
                return app;
        }
        return null;
    }

    public bool IsProcessRunning(string nameFragment)
    {
        var key = Simplify(nameFragment);
        if (key.Length < 3) return false;
        return _ctx.RunningProcessNames.Any(p => Simplify(p).Contains(key) || (p.Length >= 4 && key.Contains(Simplify(p))));
    }

    internal static string Simplify(string s) =>
        new string(s.Where(char.IsLetterOrDigit).ToArray()).ToLowerInvariant();
}
