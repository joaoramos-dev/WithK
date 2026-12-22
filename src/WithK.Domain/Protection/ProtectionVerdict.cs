namespace WithK.Domain.Protection;

public enum ProtectionLevel
{
    /// <summary>Pode seguir para classificação e recomendação (Fases 06+). Não significa "pode apagar".</summary>
    Eligible,

    /// <summary>Nunca selecionável. O motivo é mostrado ao usuário.</summary>
    Protected,
}

/// <summary>Decisão explicável: qual regra decidiu e por quê.</summary>
public sealed record ProtectionVerdict(ProtectionLevel Level, string RuleId, string Reason)
{
    /// <summary>Aplicação dona do caminho, quando reconhecida.</summary>
    public string? OwnerApp { get; init; }

    /// <summary>Dado pessoal do usuário (Documentos, Imagens…): risco alto, nunca sugerido automaticamente.</summary>
    public bool IsUserData { get; init; }

    /// <summary>Regra do catálogo que liberou o caminho (cache verificado ou de aplicação não encontrada).</summary>
    public string? CatalogRuleId { get; init; }

    public bool IsProtected => Level == ProtectionLevel.Protected;

    public static ProtectionVerdict Protect(string ruleId, string reason, string? ownerApp = null) =>
        new(ProtectionLevel.Protected, ruleId, reason) { OwnerApp = ownerApp };

    public static ProtectionVerdict Allow(string ruleId, string reason, string? ownerApp = null) =>
        new(ProtectionLevel.Eligible, ruleId, reason) { OwnerApp = ownerApp };
}

/// <summary>Identificadores estáveis das regras, usados em logs, testes e (Fase 10) no histórico.</summary>
public static class ProtectionRules
{
    public const string PathSafety = "path-safety";
    public const string Quarantine = "quarantine";
    public const string SystemArea = "system-area";
    public const string SystemFile = "system-file";
    public const string SyncFolder = "sync-folder";
    public const string InstalledApp = "installed-app";
    public const string RunningApp = "running-app";
    public const string SensitiveType = "sensitive-type";
    public const string AppNeverTouch = "app-never-touch";
    public const string PersistentAppData = "persistent-appdata";
    public const string VerifiedCache = "verified-cache";
    public const string OrphanCache = "orphan-cache";
    public const string AppDataDefault = "appdata-default";
    public const string UserDocuments = "user-documents";
    public const string Default = "default";
}
