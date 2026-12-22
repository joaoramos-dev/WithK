using WithK.Domain.Fingerprinting;
using WithK.Domain.Risk;

namespace WithK.Domain.Classification;

/// <summary>Item classificado, com tudo o que levou ao resultado.</summary>
public sealed record ClassifiedItem(
    ItemFacts Facts,
    Classification Classification,
    IReadOnlyList<RiskFactor> Risks)
{
    /// <summary>Espaço estimado se o item sair. Zero se bloqueado, informativo ou se remover não libera espaço.</summary>
    public long RecoverableBytes { get; init; }

    /// <summary>
    /// Espaço que este item libera se sair sozinho. Difere de <see cref="RecoverableBytes"/> só na cópia de
    /// referência de um grupo de duplicados, que vale zero nos totais mas ocupa espaço como as outras.
    /// </summary>
    public long OwnBytes { get; init; }

    public long FileCount { get; init; } = 1;

    /// <summary>Arquivos protegidos dentro de um item composto. Eles nunca entram em <see cref="RecoverableBytes"/>.</summary>
    public long ProtectedFileCount { get; init; }

    /// <summary>Identidade física, quando a análise precisou lê-la (duplicados e hardlinks).</summary>
    public FileIdentity? Identity { get; init; }

    /// <summary>SHA-256 do grupo de duplicados.</summary>
    public string? DuplicateGroup { get; init; }

    /// <summary>Outros caminhos dos mesmos dados (hardlinks).</summary>
    public IReadOnlyList<string> OtherPaths { get; init; } = [];

    public string Path => Facts.Path;

    public ItemCategory Category => Classification.Category;

    public RiskLevel Risk => RiskEngine.Level(Risks);

    /// <summary>Null quando bloqueado.</summary>
    public Confidence? Confidence => RiskEngine.Limit(Classification.Maximum, Risk);

    /// <summary>Pode ser marcado pelo usuário. Não significa que a remoção é recomendada.</summary>
    public bool IsSelectable => Confidence is not null && Facts.Kind != ItemKind.Folder;

    public static ClassifiedItem Create(ItemFacts facts, ClassificationThresholds thresholds, DateTimeOffset now)
    {
        var classification = ClassificationEngine.Classify(facts, thresholds, now);
        return new ClassifiedItem(facts, classification, RiskEngine.Factors(facts, classification.Category, thresholds, now));
    }
}
