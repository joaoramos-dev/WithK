namespace WithK.Domain.Protection;

/// <summary>
/// Listas da spec §4.3 ("nunca excluir"): tipos de arquivo e nomes que indicam dados persistentes.
/// Usadas pela política (proteção) e pelo validador do catálogo (padrões de cache não podem contê-las).
/// </summary>
public static class SensitiveNames
{
    /// <summary>Binários e componentes carregáveis.</summary>
    public static readonly IReadOnlySet<string> BinaryExtensions = Set(
        ".exe", ".dll", ".sys", ".drv", ".ocx", ".cpl", ".scr", ".msc", ".mui", ".efi", ".winmd",
        ".node", ".pyd", ".so", ".com", ".ax", ".tlb", ".manifest");

    /// <summary>Bancos de dados locais e dados de aplicações.</summary>
    public static readonly IReadOnlySet<string> DataExtensions = Set(
        ".db", ".db-wal", ".db-shm", ".db-journal", ".sqlite", ".sqlite3", ".sqlite-wal", ".sqlite-shm",
        ".mdb", ".accdb", ".ldb", ".edb", ".pst", ".ost", ".dat");

    /// <summary>Credenciais, chaves e certificados.</summary>
    public static readonly IReadOnlySet<string> CredentialExtensions = Set(
        ".kdbx", ".kdb", ".pfx", ".p12", ".key", ".pem", ".cer", ".crt", ".ppk", ".gpg", ".asc",
        ".wallet", ".keystore", ".jks", ".ovpn");

    /// <summary>Configurações e preferências (protegidas em qualquer lugar, decisão da Fase 05).</summary>
    public static readonly IReadOnlySet<string> ConfigExtensions = Set(
        ".ini", ".config", ".cfg", ".conf", ".json", ".xml", ".yaml", ".yml", ".toml", ".reg", ".plist",
        ".lnk", ".url");

    /// <summary>Nomes de pasta ou arquivo que, dentro de AppData, indicam dados persistentes (spec §4.3).</summary>
    public static readonly IReadOnlySet<string> PersistentNames = Set(
        "Preferences", "Secure Preferences", "Settings", "Local State",
        "Extensions", "Extension State", "Extension Rules", "Plugins",
        "Sessions", "Session Storage", "Cookies", "Login Data", "Web Data", "History", "Bookmarks",
        "Local Storage", "IndexedDB", "databases", "Service Worker", "Sync Data", "Sync Extension Settings",
        "Projects", "Backups", "Saves", "Credentials", "Vault", "Wallets");

    public static string? Category(string extension) =>
        BinaryExtensions.Contains(extension) ? "binário ou componente de aplicação"
        : DataExtensions.Contains(extension) ? "banco de dados ou dado de aplicação"
        : CredentialExtensions.Contains(extension) ? "credencial, chave ou certificado"
        : ConfigExtensions.Contains(extension) ? "configuração ou atalho"
        : null;

    private static HashSet<string> Set(params string[] items) => new(items, StringComparer.OrdinalIgnoreCase);
}
