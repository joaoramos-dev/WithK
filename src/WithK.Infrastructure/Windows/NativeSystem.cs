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
    private const int ProcessBasicInformation = 0;
    private const int ProcessCommandLineInformation = 60;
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

    /// <summary>Argumentos de um processo, com o programa em primeiro lugar, ou null se o Windows negar o acesso.</summary>
    internal static unsafe string[]? ProcessArguments(int processId)
    {
        using var handle = OpenProcess(ProcessQueryLimitedInformation, false, processId);
        if (handle.IsInvalid)
            return null;
        _ = NtQueryInformationProcess(handle, ProcessCommandLineInformation, null, 0, out var size);
        if (size is < 16 or > 1024 * 1024)
            return null;
        // Aponta para dentro do próprio bloco: precisa ficar fixo enquanto é lido.
        var buffer = GC.AllocateUninitializedArray<byte>(size, pinned: true);
        fixed (byte* start = buffer)
        {
            if (NtQueryInformationProcess(handle, ProcessCommandLineInformation, start, size, out _) != 0)
                return null;
            // UNICODE_STRING: tamanho em bytes (2), capacidade (2), alinhamento (4) e o endereço do texto (8).
            var length = *(ushort*)start;
            var text = *(char**)(start + 8);
            if (length == 0 || (byte*)text < start || (byte*)text + length > start + size)
                return null;
            var arguments = CommandLineToArgv(new string(text, 0, length / 2), out var count);
            if (arguments == IntPtr.Zero)
                return null;
            try
            {
                return [.. Enumerable.Range(0, count).Select(i => Marshal.PtrToStringUni(Marshal.ReadIntPtr(arguments, i * IntPtr.Size)) ?? "")];
            }
            finally
            {
                LocalFree(arguments);
            }
        }
    }

    /// <summary>
    /// Processo que criou este, ou null se o Windows negar o acesso. O número pode já ser de outro programa: quem usa
    /// precisa conferir se ele começou antes.
    /// </summary>
    internal static unsafe int? ParentProcessId(int processId)
    {
        using var handle = OpenProcess(ProcessQueryLimitedInformation, false, processId);
        if (handle.IsInvalid)
            return null;
        // PROCESS_BASIC_INFORMATION: seis campos do tamanho de um ponteiro; o último é o processo de origem.
        var information = stackalloc nint[6];
        return NtQueryInformationProcess(handle, ProcessBasicInformation, (byte*)information, 6 * sizeof(nint), out _) == 0 ? (int)information[5] : null;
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

    [LibraryImport("ntdll.dll")]
    private static unsafe partial int NtQueryInformationProcess(SafeProcessHandle process, int kind, byte* buffer, int size, out int needed);

    [LibraryImport("shell32.dll", EntryPoint = "CommandLineToArgvW", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
    private static partial IntPtr CommandLineToArgv(string commandLine, out int count);

    [LibraryImport("kernel32.dll")]
    private static partial IntPtr LocalFree(IntPtr memory);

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
