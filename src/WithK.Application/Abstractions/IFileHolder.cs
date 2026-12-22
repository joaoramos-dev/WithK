using WithK.Domain.Cleanup;
using WithK.Domain.Files;
using WithK.Domain.Fingerprinting;

namespace WithK.Application.Abstractions;

public enum HoldMode
{
    /// <summary>Para mover: falha se qualquer programa tem o arquivo aberto, e ninguém o abre enquanto durar.</summary>
    Move,

    /// <summary>Para garantir que uma cópia fique: outros podem ler, mas ninguém escreve, move ou apaga enquanto durar.</summary>
    Keep,
}

/// <summary>O arquivo aberto, ou o motivo da recusa.</summary>
public readonly record struct HoldResult(IHeldFile? File, RemovalRefusal? Refusal)
{
    public static HoldResult Ok(IHeldFile file) => new(file, null);

    public static HoldResult Fail(RemovalRefusal refusal) => new(null, refusal);
}

/// <summary>Abre um arquivo sem seguir links e sem trazer dados da nuvem, e o mantém preso.</summary>
public interface IFileHolder
{
    HoldResult Hold(string path, HoldMode mode);
}

/// <summary>
/// Um arquivo preso. Tudo aqui é lido e feito pelo próprio arquivo aberto, e não pelo caminho: trocar o caminho no
/// meio da operação não muda qual arquivo é validado nem qual é movido.
/// </summary>
public interface IHeldFile : IDisposable
{
    /// <summary>Caminho real, sem links no meio.</summary>
    string FinalPath { get; }

    FileStamp Stamp { get; }

    FileIdentity Identity { get; }

    FileAttributes Attributes { get; }

    /// <exception cref="IOException">Falha de leitura.</exception>
    ContentHash ComputeHash(IProgress<long>? bytesRead = null, CancellationToken cancellationToken = default);

    /// <summary>
    /// Renomeia no mesmo volume, sem copiar e sem substituir. Só aceita ir para a quarentena ou voltar dela.
    /// Null se o arquivo está em <paramref name="destination"/>.
    /// </summary>
    RemovalRefusal? MoveTo(string destination);

    /// <summary>
    /// Apaga de vez, mesmo que seja somente leitura. Só aceita arquivos da quarentena. O nome some quando o arquivo é solto.
    /// Null se o Windows aceitou.
    /// </summary>
    RemovalRefusal? Delete();
}
