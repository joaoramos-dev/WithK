using System.Globalization;
using System.Text.RegularExpressions;
using WithK.Domain.Files;
using WithK.Domain.Risk;

namespace WithK.Domain.Classification;

/// <summary>Categoria, evidências e a confiança máxima que a categoria permite, antes de considerar o risco.</summary>
public sealed record Classification(
    ItemCategory Category,
    IReadOnlyList<ItemCategory> Secondary,
    IReadOnlyList<Evidence> Evidence,
    Confidence Maximum);

/// <summary>
/// Diz o que o item é, a partir dos fatos. Função pura e determinística. Cada categoria exige evidências de
/// pelo menos duas famílias: idade, extensão ou tamanho sozinhos resultam sempre em "Outros".
/// </summary>
public static partial class ClassificationEngine
{
    /// <summary>Exigências de cada categoria, na ordem de prioridade.</summary>
    private static readonly (ItemCategory Category, Confidence Maximum, Func<ItemFacts, HashSet<string>, bool> Applies)[] Rules =
    [
        (ItemCategory.AbandonedFolder, Confidence.Low, (f, e) => f.Kind == ItemKind.Folder && Has(e, EvidenceCodes.Old, EvidenceCodes.NoOwner)),
        (ItemCategory.Temporary, Confidence.High, (f, e) => f.IsTemporaryArea && e.Contains(EvidenceCodes.CatalogRule) && IsIdle(e)),
        (ItemCategory.Cache, Confidence.High, (f, e) => !f.IsTemporaryArea && !f.IsDiagnostics && Has(e, EvidenceCodes.CatalogRule, EvidenceCodes.AppRecognized)),
        (ItemCategory.Orphan, Confidence.Moderate, (f, e) => !f.IsDiagnostics && Has(e, EvidenceCodes.CatalogRule, EvidenceCodes.AppNotFound)),
        (ItemCategory.Residue, Confidence.Moderate, (f, e) => e.Contains(EvidenceCodes.Kind)
            && (f.IsDiagnostics || e.Contains(EvidenceCodes.Downloads) || IsIdle(e))),
        (ItemCategory.Duplicate, Confidence.Moderate, (_, e) => Has(e, EvidenceCodes.SameContent, EvidenceCodes.OwnSpace)),
        (ItemCategory.Old, Confidence.Low, (_, e) => Has(e, EvidenceCodes.Old, EvidenceCodes.FolderOld)),
        (ItemCategory.Large, Confidence.Low, (_, e) => e.Contains(EvidenceCodes.Large)
            && (e.Contains(EvidenceCodes.Downloads) || e.Contains(EvidenceCodes.Old))),
    ];

    public static Classification Classify(ItemFacts facts, ClassificationThresholds thresholds, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(facts);
        ArgumentNullException.ThrowIfNull(thresholds);
        var evidence = Collect(facts, thresholds, now);
        var codes = evidence.Select(e => e.Code).ToHashSet(StringComparer.Ordinal);
        var matches = Rules.Where(r => r.Applies(facts, codes)).ToList();
        if (matches.Count == 0)
            return new Classification(ItemCategory.Other, [], evidence, Confidence.Low);

        var (category, maximum, _) = matches[0];
        // Conteúdo igual não diz qual cópia é a excedente: sem um sinal de cópia, a confiança é baixa.
        if (category == ItemCategory.Duplicate
            && (facts.IsReferenceCopy || !(codes.Contains(EvidenceCodes.CopyName) || codes.Contains(EvidenceCodes.Downloads))))
            maximum = Confidence.Low;
        if (facts.IsReviewFirst && maximum > Confidence.Moderate)
            maximum = Confidence.Moderate;
        return new Classification(category, [.. matches.Skip(1).Select(m => m.Category)], evidence, maximum);
    }

    /// <summary>Nomes que o Windows, navegadores e programas dão a cópias: "a (1).txt", "a - Cópia.txt", "Copy of a.txt".</summary>
    public static bool HasCopyName(string path) => CopyName().IsMatch(Path.GetFileNameWithoutExtension(path));

    private static bool Has(HashSet<string> codes, string a, string b) => codes.Contains(a) && codes.Contains(b);

    private static bool IsIdle(HashSet<string> codes) => codes.Contains(EvidenceCodes.Idle) || codes.Contains(EvidenceCodes.Old);

    private static List<Evidence> Collect(ItemFacts f, ClassificationThresholds t, DateTimeOffset now)
    {
        var list = new List<Evidence>();
        void Add(string code, EvidenceFamily family, string text) => list.Add(new Evidence(code, family, text));

        if (f.IsFromCatalog)
        {
            Add(EvidenceCodes.CatalogRule, EvidenceFamily.Rule, f.IsTemporaryArea
                ? "Está na pasta de arquivos temporários do usuário."
                : f.IsDiagnostics ? $"Está em uma pasta de registros de falhas de {f.Verdict.OwnerApp}."
                : $"Está em uma pasta de cache conhecida de {f.Verdict.OwnerApp}.");
            if (f.IsOrphanCache)
                Add(EvidenceCodes.AppNotFound, EvidenceFamily.Association, $"{f.Verdict.OwnerApp} não foi encontrado neste sistema.");
            else if (f.IsDiagnostics)
                Add(EvidenceCodes.AppRecognized, EvidenceFamily.Association, $"{f.Verdict.OwnerApp} foi reconhecido e não depende destes registros para funcionar.");
            else if (!f.IsTemporaryArea)
                Add(EvidenceCodes.AppRecognized, EvidenceFamily.Association, $"{f.Verdict.OwnerApp} foi reconhecido e recria este conteúdo quando precisa.");
        }

        if (f.IsThrowawayProfile)
            Add(EvidenceCodes.Throwaway, EvidenceFamily.Name, "Perfil descartável de navegador, criado por uma ferramenta de automação.");

        var age = now - f.ActivityUtc; // negativo se a data for futura ou inválida
        var idle = f.IsThrowawayProfile ? t.RecentThrowaway : f.IsTemporaryArea ? t.RecentTemporary : t.Recent;
        if (age >= t.Old)
            Add(EvidenceCodes.Old, EvidenceFamily.Activity, $"Sem criação ou modificação há {age.TotalDays:0} dias.");
        else if (age >= idle)
            Add(EvidenceCodes.Idle, EvidenceFamily.Activity, idle.TotalDays <= 1 ? "Sem atividade há mais de 1 dia." : $"Sem atividade há mais de {idle.TotalDays:0} dias.");
        if (f.FolderActivityUtc is { } folder && now - folder >= t.Old)
            Add(EvidenceCodes.FolderOld, EvidenceFamily.Surroundings, $"Os outros arquivos da pasta também não mudam há mais de {t.Old.TotalDays:0} dias.");

        if (f.FileKind != FileKind.Other)
            Add(EvidenceCodes.Kind, EvidenceFamily.Name, KindText(f.FileKind));
        if (f.Kind == ItemKind.File && HasCopyName(f.Path))
            Add(EvidenceCodes.CopyName, EvidenceFamily.Name, "O nome indica uma cópia.");
        if (f.InDownloads)
            Add(EvidenceCodes.Downloads, EvidenceFamily.Location, "Está em Downloads.");
        if (f.SizeBytes >= t.LargeBytes)
            Add(EvidenceCodes.Large, EvidenceFamily.Size, $"Ocupa {SizeText(f.SizeBytes)}.");
        if (f.IsDuplicate)
        {
            Add(EvidenceCodes.SameContent, EvidenceFamily.Content, "Conteúdo idêntico ao de outro arquivo (SHA-256).");
            Add(EvidenceCodes.OwnSpace, EvidenceFamily.PhysicalIdentity, "Ocupa espaço próprio no disco: não é um hardlink da outra cópia.");
        }
        if (f.Kind == ItemKind.Folder && !f.InProject && !f.IsFromCatalog)
            Add(EvidenceCodes.NoOwner, EvidenceFamily.Association, "Não pertence a uma aplicação ou projeto conhecido.");
        return list;
    }

    private static string SizeText(long bytes) => bytes >= 1L << 30
        ? (bytes / (double)(1L << 30)).ToString("0.#", CultureInfo.GetCultureInfo("pt-BR")) + " GB"
        : (bytes >> 20) + " MB";

    private static string KindText(FileKind kind) => kind switch
    {
        FileKind.Installer => "Instalador ou imagem de instalação.",
        FileKind.Log => "Arquivo de log.",
        FileKind.Dump => "Despejo de memória de uma falha.",
        _ => "Arquivo parcial ou temporário, pela extensão.",
    };

    [GeneratedRegex(@"( \(\d{1,3}\)$)|( ?- (Cópia|Copia|Copy)( \(\d{1,3}\))?$)|(^(Cópia de|Copia de|Copy of) )", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex CopyName();
}
