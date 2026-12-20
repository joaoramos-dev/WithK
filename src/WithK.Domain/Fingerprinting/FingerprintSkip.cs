using WithK.Domain.Files;

namespace WithK.Domain.Fingerprinting;

public enum SkipReason
{
    /// <summary>Outro programa mantém o arquivo aberto sem compartilhar leitura.</summary>
    InUse,
    AccessDenied,
    NotFound,

    /// <summary>Tamanho ou data de escrita mudaram entre a varredura e a leitura, ou durante a leitura.</summary>
    ChangedDuringRead,

    /// <summary>Virou placeholder de nuvem: não é lido para não disparar download.</summary>
    CloudPlaceholder,

    /// <summary>Virou link ou outro reparse point depois da varredura.</summary>
    ReparsePoint,
    IoError,
}

/// <summary>Arquivo retirado da verificação de duplicatas, com o motivo.</summary>
public sealed record FingerprintSkip(FileEntry Entry, SkipReason Reason, string? Detail = null);
