namespace WithK.Domain.Risk;

/// <summary>
/// Quanto as evidências sustentam a remoção (spec §3.3). Não é garantia de segurança e não tem percentual.
/// Item bloqueado não recebe confiança.
/// </summary>
public enum Confidence
{
    Low,
    Moderate,
    High,
}

public enum RiskLevel
{
    Low,
    Medium,
    High,

    /// <summary>Protegido ou em uso: nunca selecionável.</summary>
    Blocked,
}

/// <summary>O que pode quebrar, ou não pôde ser verificado, se o item sair.</summary>
public sealed record RiskFactor(string Code, RiskLevel Level, string Text);

public static class RiskCodes
{
    public const string Protected = "protected";
    public const string InUse = "in-use";
    public const string AppRunning = "app-running";
    public const string InProject = "in-project";
    public const string UserData = "user-data";
    public const string RecentActivity = "recent-activity";
    public const string RecentAccess = "recent-access";
    public const string UsageUnverified = "usage-unverified";
}
