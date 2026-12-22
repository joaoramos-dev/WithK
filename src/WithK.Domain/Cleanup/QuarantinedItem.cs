namespace WithK.Domain.Cleanup;

/// <summary>Um item guardado na quarentena: o que o usuário marcou de uma vez, com um ou milhares de arquivos.</summary>
/// <param name="Path">De onde o item saiu.</param>
/// <param name="Entries">Só os arquivos que ainda estão na quarentena.</param>
public sealed record QuarantinedItem(string OperationId, DateTimeOffset MovedUtc, string Path, IReadOnlyList<OperationEntry> Entries)
{
    /// <summary>Verdadeiro se o item é uma pasta, e os arquivos saíram de dentro dela.</summary>
    public bool IsFolder { get; } = !Entries.Any(e => string.Equals(e.Source, Path, StringComparison.OrdinalIgnoreCase));

    /// <summary>Vários caminhos de um item que não é pasta são o mesmo arquivo: contam uma vez.</summary>
    public long Bytes => IsFolder ? Entries.Sum(e => e.Stamp.Length) : Entries.Max(e => e.Stamp.Length);
}

/// <summary>O que existe na quarentena agora, conferido no disco.</summary>
/// <param name="Operations">Da mais recente para a mais antiga, inclusive as que não têm mais nada guardado.</param>
/// <param name="UnknownFiles">Arquivos sem registro nem manifesto: contam no total, mas o WithK não mexe neles.</param>
/// <param name="MissingFiles">Constam como guardados, mas não estão mais lá.</param>
/// <param name="Unavailable">Unidades que não puderam ser conferidas agora.</param>
public sealed record QuarantineContents(
    IReadOnlyList<QuarantinedItem> Items, IReadOnlyList<OperationRecord> Operations,
    int UnknownFiles, long UnknownBytes, int MissingFiles, IReadOnlyList<string> Unavailable)
{
    public static QuarantineContents Empty { get; } = new([], [], 0, 0, 0, []);

    public long Bytes { get; } = Items.Sum(i => i.Bytes) + UnknownBytes;
}
