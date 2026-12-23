using WithK.Domain.Classification;

namespace WithK.Domain.Risk;

/// <summary>
/// Fatores de risco de um item. O nível é o do pior fator: nenhum fator compensa outro, então acrescentar um
/// nunca reduz o risco nem aumenta a confiança.
/// </summary>
public static class RiskEngine
{
    public static IReadOnlyList<RiskFactor> Factors(ItemFacts facts, ItemCategory category, ClassificationThresholds thresholds, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(facts);
        ArgumentNullException.ThrowIfNull(thresholds);
        var factors = new List<RiskFactor>();

        if (facts.Verdict.IsProtected)
            factors.Add(new RiskFactor(RiskCodes.Protected, RiskLevel.Blocked, facts.Verdict.Reason));
        if (facts.Usage == FileUsage.InUse)
            factors.Add(new RiskFactor(RiskCodes.InUse, RiskLevel.Blocked, "Aberto por um programa agora."));
        if (facts.OwnerRunning)
            factors.Add(new RiskFactor(RiskCodes.AppRunning, RiskLevel.High, facts.FolderInUse ? "Um programa aberto está usando esta pasta." : $"{facts.Verdict.OwnerApp ?? "A aplicação"} está em execução."));
        // Um cache do catálogo tem caminho exato: um marcador de projeto em uma pasta acima não diz nada sobre ele.
        if (facts.InProject && !facts.IsFromCatalog)
            factors.Add(new RiskFactor(RiskCodes.InProject, RiskLevel.High, "Dentro de um projeto; pode ser uma dependência dele."));
        if (facts.Verdict.IsUserData)
        {
            var tolerated = facts.InDownloads && category is (ItemCategory.Residue or ItemCategory.Duplicate);
            factors.Add(new RiskFactor(RiskCodes.UserData, tolerated ? RiskLevel.Medium : RiskLevel.High, "Está em uma pasta de dados pessoais."));
        }

        var recent = facts.IsTemporaryArea ? thresholds.RecentTemporary : thresholds.Recent;
        // Cache em uso normal é sempre recente: exige revisão, mas não impede.
        // Um perfil descartável parado, que nenhum programa aberto usa, também: a idade sozinha não mostra uso.
        var recentLevel = (facts.IsFromCatalog && !facts.IsTemporaryArea)
            || (facts is { IsThrowawayProfile: true, FolderInUse: false } && now - facts.ActivityUtc >= thresholds.RecentThrowaway)
            ? RiskLevel.Medium : RiskLevel.High;
        if (now - facts.ActivityUtc < recent)
            factors.Add(new RiskFactor(RiskCodes.RecentActivity, recentLevel, $"Criado ou modificado há menos de {recent.TotalDays:0} dias."));
        else if (facts.LastAccessUtc is { } access && now - access < recent)
            factors.Add(new RiskFactor(RiskCodes.RecentAccess, RiskLevel.Medium, $"Lido há menos de {recent.TotalDays:0} dias."));

        // No cache de uma aplicação, o processo dela responde pela pasta toda.
        if (facts.Usage == FileUsage.Unknown || (facts.Usage == FileUsage.NotChecked && facts.Kind != ItemKind.CacheFolder))
            factors.Add(new RiskFactor(RiskCodes.UsageUnverified, RiskLevel.Medium, "Não foi possível confirmar se está em uso."));

        return factors;
    }

    public static RiskLevel Level(IEnumerable<RiskFactor> factors) =>
        factors.Select(f => f.Level).DefaultIfEmpty(RiskLevel.Low).Max();

    /// <summary>O menor entre o máximo da categoria e o que o risco permite. Null se bloqueado.</summary>
    public static Confidence? Limit(Confidence categoryMaximum, RiskLevel risk) => risk switch
    {
        RiskLevel.Low => categoryMaximum,
        RiskLevel.Medium => Min(categoryMaximum, Confidence.Moderate),
        RiskLevel.High => Confidence.Low,
        _ => null,
    };

    private static Confidence Min(Confidence a, Confidence b) => a < b ? a : b;
}
