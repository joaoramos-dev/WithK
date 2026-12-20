using WithK.Domain.Fingerprinting;

namespace WithK.Application.Abstractions;

/// <summary>Resultado de uma leitura: o valor ou o motivo da falha.</summary>
public readonly record struct IdentityResult(FileIdentity? Identity, SkipReason? Failure, string? Detail = null)
{
    public static IdentityResult Ok(FileIdentity identity) => new(identity, null);

    public static IdentityResult Fail(SkipReason reason, string? detail = null) => new(null, reason, detail);
}

/// <summary>Lê a identidade física (volume, file ID, links) abrindo o arquivo só para atributos, sem acessar dados.</summary>
public interface IFileIdentityReader
{
    IdentityResult Read(string path);
}
