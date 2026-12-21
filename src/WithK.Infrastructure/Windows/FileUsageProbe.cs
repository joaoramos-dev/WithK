using WithK.Application.Abstractions;
using WithK.Domain.Classification;

namespace WithK.Infrastructure.Windows;

/// <summary>
/// Consulta os processos que mantêm o arquivo aberto por um handle que só lê atributos. O Restart Manager não é
/// usado na análise porque abrir uma sessão dele grava no registro.
/// </summary>
public sealed class FileUsageProbe : IFileUsageProbe
{
    public FileUsage Check(string path)
    {
        ArgumentNullException.ThrowIfNull(path);
        using var handle = NativeFile.Open(path, NativeFile.FileReadAttributes, sequential: false, out _);
        if (handle is null || NativeFile.CheckReadable(handle) is not null)
            return FileUsage.Unknown;
        return NativeFile.IsOpenedByAnyProcess(handle) switch
        {
            true => FileUsage.InUse,
            false => FileUsage.Free,
            null => FileUsage.Unknown,
        };
    }
}
