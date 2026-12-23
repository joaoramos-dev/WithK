using WithK.Domain.Files;

namespace WithK.Domain.Cleanup;

public enum EntryState
{
    /// <summary>Intenção gravada, resultado desconhecido. Só permanece assim depois de uma interrupção.</summary>
    Moving,

    Moved,
    NotMoved,

    /// <summary>Intenção de devolver ao local de origem.</summary>
    Restoring,

    Restored,

    /// <summary>Depois de uma interrupção, o arquivo não foi achado nem na origem nem na quarentena (ex.: unidade desconectada).</summary>
    Unconfirmed,

    /// <summary>Intenção de apagar de vez da quarentena.</summary>
    Deleting,

    /// <summary>Apagado de vez. Não há como voltar.</summary>
    Deleted,
}

public enum OperationStatus
{
    Running,
    Completed,
    Cancelled,

    /// <summary>Parou por uma falha que impedia continuar com segurança.</summary>
    Stopped,

    /// <summary>O WithK foi encerrado no meio. O estado foi conferido na abertura seguinte.</summary>
    Interrupted,
}

/// <summary>Um arquivo de uma operação: de onde saiu, onde está e o que aconteceu.</summary>
/// <param name="Item">Caminho do item da lista a que o arquivo pertence.</param>
/// <param name="Quarantine">Null se a operação nem chegou a tentar mover.</param>
/// <param name="Sha256">Calculado com o arquivo aberto, logo antes de mover.</param>
/// <param name="Copies">Cópias idênticas que ficaram. Vazio se não era um duplicado; null em registros antigos, que não diziam.</param>
/// <param name="RestoredTo">Onde foi devolvido, se com outro nome.</param>
public sealed record OperationEntry(
    int Number,
    string Item,
    string Source,
    string? Quarantine,
    string? Sha256,
    FileStamp Stamp,
    EntryState State,
    RemovalRefusal? Reason = null,
    IReadOnlyList<string>? Copies = null,
    string? RestoredTo = null)
{
    /// <summary>
    /// Falso se o registro lido do disco está danificado a ponto de não servir. A entrada é ignorada e o arquivo dela, se
    /// existir, aparece como desconhecido. Uma origem estranha não invalida a entrada: é recusada na hora de devolver.
    /// </summary>
    public bool IsSound => Item is not null && Source is not null && Stamp.Length is >= 0 and < MaxLength
        && (Quarantine is null || PathSafety.Problem(Quarantine) is null);

    /// <summary>Bem acima do maior arquivo do NTFS; impede que um número absurdo estoure as somas.</summary>
    private const long MaxLength = 1L << 53;

    /// <summary>Pode haver um arquivo na quarentena para devolver.</summary>
    public bool CanRestore => Quarantine is not null && State is (EntryState.Moved or EntryState.Unconfirmed);
}

/// <summary>Registro completo de uma operação, como gravado no disco.</summary>
public sealed record OperationRecord(string Id, DateTimeOffset StartedUtc, OperationStatus Status, IReadOnlyList<OperationEntry> Entries)
{
    public bool NeedsReconciliation => Status == OperationStatus.Running || Entries.Any(e => e.State is EntryState.Moving or EntryState.Restoring or EntryState.Deleting);

    public bool CanRestore => Entries.Any(e => e.CanRestore);

    /// <summary>Troca a entrada de mesmo número, ou acrescenta.</summary>
    public static IReadOnlyList<OperationEntry> Latest(IEnumerable<OperationEntry> changes) =>
        [.. changes.GroupBy(e => e.Number).Select(g => g.Last()).OrderBy(e => e.Number)];
}
