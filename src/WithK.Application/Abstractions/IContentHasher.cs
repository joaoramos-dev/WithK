using WithK.Domain.Fingerprinting;

namespace WithK.Application.Abstractions;

public enum HashMode
{
    /// <summary>XxHash3 dos primeiros e últimos 64 KB. Em arquivos pequenos, lê tudo e já devolve o SHA-256.</summary>
    Partial,

    /// <summary>SHA-256 do conteúdo completo.</summary>
    Full,
}

public readonly record struct HashResult(
    ulong? Partial,
    ContentHash? Full,
    SkipReason? Failure,
    string? Detail,
    long BytesRead,
    bool LastAccessPreserved)
{
    public static HashResult Fail(SkipReason reason, string? detail = null, long bytesRead = 0) =>
        new(null, null, reason, detail, bytesRead, true);
}

/// <summary>
/// Lê o conteúdo de um arquivo para calcular hashes. Somente leitura: nunca traz dados da nuvem, não segue links
/// e confere pelo handle, antes e depois, que o arquivo continua com a identidade esperada.
/// </summary>
public interface IContentHasher
{
    Task<HashResult> HashAsync(string path, FileIdentity expected, HashMode mode, CancellationToken cancellationToken = default);
}
