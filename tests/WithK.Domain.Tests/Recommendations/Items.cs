using WithK.Domain.Classification;
using WithK.Domain.Files;
using WithK.Domain.Protection;
using WithK.Domain.Risk;

namespace WithK.Domain.Tests.Recommendations;

/// <summary>Itens montados diretamente, para combinar situações que uma análise raramente produz juntas.</summary>
internal static class Items
{
    public static readonly DateTimeOffset Now = new(2026, 6, 1, 12, 0, 0, TimeSpan.Zero);

    public static RiskFactor Risk(string code, RiskLevel level) => new(code, level, $"Risco {code}.");

    public static ClassifiedItem Make(
        ItemCategory category, Confidence maximum = Confidence.High, ItemKind kind = ItemKind.File, string path = @"C:\x\a.bin",
        string? group = null, bool catalog = false, long bytes = 1000, bool isProtected = false, bool processesKnown = true,
        FileKind fileKind = FileKind.Other, params RiskFactor[] risks)
    {
        var verdict = isProtected ? ProtectionVerdict.Protect(ProtectionRules.SystemArea, "Área do Windows.")
            : ProtectionVerdict.Allow(catalog ? ProtectionRules.VerifiedCache : ProtectionRules.Default, "", "App") with { CatalogRuleId = catalog ? "app" : null };
        if (isProtected)
            risks = [.. risks, new RiskFactor(RiskCodes.Protected, RiskLevel.Blocked, verdict.Reason)];
        var facts = new ItemFacts
        {
            Path = path, Kind = kind, Verdict = verdict, SizeBytes = bytes, ActivityUtc = Now, FileKind = fileKind,
            OwnerProcessesKnown = processesKnown, OwnerRunning = risks.Any(r => r.Code == RiskCodes.AppRunning),
        };
        var item = new ClassifiedItem(facts, new Domain.Classification.Classification(category, [], [], maximum), risks) { DuplicateGroup = group };
        var own = item.Confidence is null ? 0 : bytes;
        return item with { OwnBytes = own, RecoverableBytes = own };
    }
}
