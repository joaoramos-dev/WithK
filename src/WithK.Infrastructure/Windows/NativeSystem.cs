using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace WithK.Infrastructure.Windows;

/// <summary>Consultas somente leitura ao Windows usadas para montar a foto do sistema.</summary>
internal static partial class NativeSystem
{
    internal static readonly Guid Downloads = new("374DE290-123F-4565-9164-39C4925E467B");
    internal static readonly Guid LocalLow = new("A520A1A4-1780-4FF6-BD18-167343C5AF16");

    private const uint ProcessQueryLimitedInformation = 0x1000;
    private const uint FileReadAttributes = 0x0080;
    private const uint ShareAll = 0x7;
    private const uint OpenExisting = 3;
    private const uint FlagsBackupNoRecall = 0x0200_0000 | 0x0010_0000;
    private const int MaxPathChars = 32_768;

    /// <summary>Pasta conhecida do usuário atual, ou null. Não cria a pasta.</summary>
    internal static string? KnownFolder(Guid id)
    {
        var hr = SHGetKnownFolderPath(in id, 0x4000 /* KF_FLAG_DONT_VERIFY */, IntPtr.Zero, out var buffer);
        try
        {
            return hr == 0 ? Marshal.PtrToStringUni(buffer) : null;
        }
        finally
        {
            Marshal.FreeCoTaskMem(buffer);
        }
    }

    /// <summary>Caminho do executável de um processo, ou null se o Windows negar o acesso.</summary>
    internal static string? ProcessImagePath(int processId)
    {
        using var handle = OpenProcess(ProcessQueryLimitedInformation, false, processId);
        if (handle.IsInvalid)
            return null;
        var buffer = new char[MaxPathChars];
        var size = (uint)buffer.Length;
        return QueryFullProcessImageName(handle, 0, buffer, ref size) ? new string(buffer, 0, (int)size) : null;
    }

    /// <summary>
    /// Caminho real de um arquivo ou pasta: expande nomes curtos (8.3) e resolve junctions. Null se não abrir.
    /// Pede só os atributos e nunca aciona download. Caminhos de rede não são abertos (poderiam travar a análise).
    /// </summary>
    internal static string? FinalPath(string path)
    {
        if (path.StartsWith(@"\\", StringComparison.Ordinal))
            return null;
        using var handle = CreateFile(path, FileReadAttributes, ShareAll, IntPtr.Zero, OpenExisting, FlagsBackupNoRecall, IntPtr.Zero);
        if (handle.IsInvalid)
            return null;
        var buffer = new char[MaxPathChars];
        var length = GetFinalPathNameByHandle(handle, buffer, (uint)buffer.Length, 0);
        if (length == 0 || length >= buffer.Length)
            return null;
        var result = new string(buffer, 0, (int)length);
        if (result.StartsWith(@"\\?\UNC\", StringComparison.Ordinal))
            return @"\\" + result[8..];
        return result.StartsWith(@"\\?\", StringComparison.Ordinal) ? result[4..] : result;
    }

    [LibraryImport("shell32.dll")]
    private static partial int SHGetKnownFolderPath(in Guid id, uint flags, IntPtr token, out IntPtr path);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    private static partial SafeProcessHandle OpenProcess(uint access, [MarshalAs(UnmanagedType.Bool)] bool inherit, int processId);

    [LibraryImport("kernel32.dll", EntryPoint = "QueryFullProcessImageNameW", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool QueryFullProcessImageName(SafeProcessHandle process, uint flags, [Out] char[] name, ref uint size);

    [LibraryImport("kernel32.dll", EntryPoint = "CreateFileW", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
    private static partial SafeFileHandle CreateFile(string fileName, uint access, uint share, IntPtr security, uint disposition, uint flags, IntPtr template);

    [LibraryImport("kernel32.dll", EntryPoint = "GetFinalPathNameByHandleW", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
    private static partial uint GetFinalPathNameByHandle(SafeFileHandle handle, [Out] char[] path, uint size, uint flags);
}
