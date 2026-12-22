using WithK.Domain.Classification;
using WithK.Domain.Files;
using WithK.Domain.Fingerprinting;
using WithK.Domain.Risk;

namespace WithK.Domain.Cleanup;

/// <summary>Um arquivo validado, com tudo o que precisa continuar igual até o momento de mover.</summary>
public sealed record PlannedFile(string Path, FileStamp Stamp, FileIdentity Identity);

/// <summary>Arquivo de uma pasta que fica onde está.</summary>
public sealed record KeptFile(string Path, RemovalRefusal Reason);

/// <param name="Files">Arquivos que serão movidos, um a um. A pasta em si nunca é movida.</param>
/// <param name="Kept">Arquivos da mesma pasta que ficam, com o motivo.</param>
/// <param name="Copies">Cópias idênticas que ficam. Uma delas é conferida por SHA-256 antes de mover.</param>
public sealed record PlannedItem(ClassifiedItem Item, IReadOnlyList<PlannedFile> Files, IReadOnlyList<KeptFile> Kept, IReadOnlyList<PlannedFile> Copies)
{
    /// <summary>Hardlinks são os mesmos dados: contam uma vez.</summary>
    public long Bytes { get; } = Files.DistinctBy(f => f.Identity.PhysicalKey).Sum(f => f.Stamp.Length);

    public bool IsFolder => Item.Facts.Kind != ItemKind.File;
}

public sealed record RefusedItem(ClassifiedItem Item, RemovalRefusal Reason);

/// <summary>
/// Resultado da última validação: exatamente o que sairia, e o que não. Imutável. Não autoriza nada:
/// para isso é preciso uma <see cref="RemovalApproval"/>.
/// </summary>
public sealed class RemovalPlan
{
    public static readonly TimeSpan Validity = TimeSpan.FromMinutes(10);

    public RemovalPlan(string operationId, AnalysisScope scope, IEnumerable<PlannedItem> items, IEnumerable<RefusedItem> refused, DateTimeOffset createdUtc)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(operationId);
        ArgumentNullException.ThrowIfNull(scope);
        OperationId = operationId;
        Scope = scope;
        Items = items.ToList().AsReadOnly();
        Refused = refused.ToList().AsReadOnly();
        CreatedUtc = createdUtc;
    }

    public string OperationId { get; }

    public AnalysisScope Scope { get; }

    public IReadOnlyList<PlannedItem> Items { get; }

    public IReadOnlyList<RefusedItem> Refused { get; }

    public DateTimeOffset CreatedUtc { get; }

    public DateTimeOffset ExpiresUtc => CreatedUtc + Validity;

    public int FileCount => Items.Sum(i => i.Files.Count);

    public long Bytes => Items.Sum(i => i.Bytes);

    /// <summary>Exige uma confirmação separada.</summary>
    public bool HasLowConfidence => Items.Any(i => i.Item.Confidence is null or Confidence.Low);

    public bool IsValidAt(DateTimeOffset now) => now >= CreatedUtc && now < ExpiresUtc;
}
