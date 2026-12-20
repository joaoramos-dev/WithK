using WithK.Application.Abstractions;
using WithK.Domain.Fingerprinting;
using WithK.Infrastructure.Windows;

namespace WithK.Infrastructure.Fingerprinting;

/// <summary>Lê volume, file ID e contagem de links com um handle só de atributos: não acessa o conteúdo.</summary>
public sealed class FileIdentityReader : IFileIdentityReader
{
    public IdentityResult Read(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        using var handle = NativeFile.Open(path, NativeFile.FileReadAttributes, sequential: false, out var error);
        if (handle is null)
            return IdentityResult.Fail(NativeFile.Classify(error), NativeFile.Describe(error));

        if (NativeFile.CheckReadable(handle) is { } reason)
            return IdentityResult.Fail(reason);

        return NativeFile.ReadIdentity(handle) is { } identity
            ? IdentityResult.Ok(identity)
            : IdentityResult.Fail(SkipReason.IoError, "Não foi possível ler a identidade do arquivo.");
    }
}
