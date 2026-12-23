namespace WithK.Domain.Classification;

/// <summary>Limites usados nas evidências e nos riscos. Nenhum deles basta sozinho para classificar um item.</summary>
public sealed record ClassificationThresholds
{
    public static ClassificationThresholds Default { get; } = new();

    /// <summary>Atividade mais nova que isto é recente e aumenta o risco.</summary>
    public TimeSpan Recent { get; init; } = TimeSpan.FromDays(30);

    /// <summary>O mesmo, para temporários.</summary>
    public TimeSpan RecentTemporary { get; init; } = TimeSpan.FromDays(7);

    /// <summary>O mesmo, para perfis descartáveis que nenhum programa aberto usa.</summary>
    public TimeSpan RecentThrowaway { get; init; } = TimeSpan.FromDays(1);

    /// <summary>Sem atividade há mais que isto: antigo.</summary>
    public TimeSpan Old { get; init; } = TimeSpan.FromDays(365);

    public long LargeBytes { get; init; } = 500L * 1024 * 1024;

    /// <summary>Pastas abandonadas menores que isto não são listadas (pouco espaço, muito ruído).</summary>
    public long AbandonedFolderMinBytes { get; init; } = 10L * 1024 * 1024;
}
