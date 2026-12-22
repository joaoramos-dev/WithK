using WithK.Domain.Fingerprinting;

namespace WithK.Domain.Cleanup;

/// <summary>Se, apagado o arquivo da quarentena, o conteúdo ainda existe em outro lugar.</summary>
public enum CopyCheck
{
    /// <summary>Não saiu como duplicado: quem o marcou já sabia que era o único.</summary>
    NotDuplicate,

    /// <summary>Uma cópia idêntica foi lida agora, por inteiro.</summary>
    Confirmed,

    /// <summary>Nenhuma das cópias que ficaram existe mais com o mesmo conteúdo.</summary>
    Missing,

    /// <summary>Operação antiga: o registro não diz se havia cópias.</summary>
    Unknown,
}

/// <summary>Um arquivo da quarentena já conferido, com tudo o que precisa continuar igual até ser apagado.</summary>
public sealed record PurgeFile(OperationEntry Entry, FileIdentity Identity);

/// <param name="Kept">Arquivos do item que não podem ser apagados agora, com o motivo.</param>
/// <param name="Keeper">A cópia confirmada. É conferida de novo antes de apagar.</param>
public sealed record PurgeItem(QuarantinedItem Item, IReadOnlyList<PurgeFile> Files, IReadOnlyList<OperationEntry> Kept, CopyCheck Copy, PlannedFile? Keeper)
{
    public long Bytes { get; } = Files.DistinctBy(f => f.Identity.PhysicalKey).Sum(f => f.Entry.Stamp.Length);

    /// <summary>Pode ser a última cópia: exige uma confirmação separada.</summary>
    public bool MayBeLast => Copy is CopyCheck.Missing or CopyCheck.Unknown;

    /// <summary>Os mesmos dados têm outro caminho fora da quarentena: apagar não libera espaço.</summary>
    public bool HasOtherLinks => Files.Any(f => f.Identity.LinkCount > Files.Count(o => o.Identity.PhysicalKey == f.Identity.PhysicalKey));
}

/// <summary>Exatamente o que seria apagado de vez, e o que não. Não autoriza nada: para isso é preciso uma <see cref="PurgeApproval"/>.</summary>
public sealed class PurgePlan
{
    public PurgePlan(IEnumerable<PurgeItem> items, IEnumerable<OperationEntry> refused, DateTimeOffset createdUtc)
    {
        Items = items.ToList().AsReadOnly();
        Refused = refused.ToList().AsReadOnly();
        CreatedUtc = createdUtc;
    }

    public IReadOnlyList<PurgeItem> Items { get; }

    /// <summary>Arquivos de itens dos quais nada pode ser apagado agora, com o motivo.</summary>
    public IReadOnlyList<OperationEntry> Refused { get; }

    public DateTimeOffset CreatedUtc { get; }

    public int FileCount => Items.Sum(i => i.Files.Count);

    public long Bytes => Items.Sum(i => i.Bytes);

    public bool HasLastCopies => Items.Any(i => i.MayBeLast);

    public bool IsValidAt(DateTimeOffset now) => now >= CreatedUtc && now < CreatedUtc + RemovalPlan.Validity;
}

/// <summary>
/// Confirmação do usuário para apagar de vez exatamente o que um plano contém. Vale uma vez e só enquanto o plano vale.
/// Só a tela de revisão pode criá-la: um teste de arquitetura reprova qualquer outro chamador de <see cref="Grant"/>.
/// </summary>
public sealed class PurgeApproval
{
    private int _used;

    private PurgeApproval(PurgePlan plan) => Plan = plan;

    public PurgePlan Plan { get; }

    /// <summary>Null se o plano venceu, está vazio, ou falta alguma das confirmações.</summary>
    public static PurgeApproval? Grant(PurgePlan plan, bool permanentAccepted, bool lastCopiesAccepted, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(plan);
        return plan.IsValidAt(now) && plan.Items.Count > 0 && permanentAccepted && (lastCopiesAccepted || !plan.HasLastCopies)
            ? new PurgeApproval(plan)
            : null;
    }

    /// <summary>Gasta a confirmação. Falso se já foi usada ou venceu.</summary>
    public bool TryUse(DateTimeOffset now) => Interlocked.Exchange(ref _used, 1) == 0 && Plan.IsValidAt(now);
}
