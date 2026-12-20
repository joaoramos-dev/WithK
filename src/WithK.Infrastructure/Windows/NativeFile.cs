using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;
using WithK.Domain.Files;
using WithK.Domain.Fingerprinting;

namespace WithK.Infrastructure.Windows;

/// <summary>
/// Abertura de arquivos e consultas pelo handle (Win32). Toda abertura usa FILE_FLAG_OPEN_REPARSE_POINT
/// (não segue links), FILE_FLAG_OPEN_NO_RECALL (nunca traz dados da nuvem) e compartilhamento total
/// (não bloqueia outros programas).
/// </summary>
internal static partial class NativeFile
{
    internal const uint FileReadAttributes = 0x0080;
    internal const uint FileWriteAttributes = 0x0100;
    internal const uint GenericRead = 0x8000_0000;

    internal const int ErrorFileNotFound = 2;
    internal const int ErrorPathNotFound = 3;
    internal const int ErrorAccessDenied = 5;
    internal const int ErrorSharingViolation = 32;
    internal const int ErrorLockViolation = 33;

    private const uint ShareAll = 0x1 | 0x2 | 0x4; // READ | WRITE | DELETE
    private const uint OpenExisting = 3;
    private const uint FlagOpenReparsePoint = 0x0020_0000;
    private const uint FlagOpenNoRecall = 0x0010_0000;
    private const uint FlagSequentialScan = 0x0800_0000;

    private enum InfoClass
    {
        FileBasicInfo = 0,
        FileStandardInfo = 1,
        FileAttributeTagInfo = 9,
        FileIdInfo = 18,
    }

    /// <summary>Abre o arquivo ou devolve null com o código de erro Win32.</summary>
    internal static SafeFileHandle? Open(string path, uint access, bool sequential, out int error)
    {
        var flags = FlagOpenReparsePoint | FlagOpenNoRecall | (sequential ? FlagSequentialScan : 0);
        var handle = CreateFile(ToWin32Path(path), access, ShareAll, IntPtr.Zero, OpenExisting, flags, IntPtr.Zero);
        if (!handle.IsInvalid)
        {
            error = 0;
            return handle;
        }
        error = Marshal.GetLastPInvokeError();
        handle.Dispose();
        return null;
    }

    /// <summary>Atributos atuais pelo handle; detecta itens que viraram link ou placeholder depois da varredura.</summary>
    internal static SkipReason? CheckReadable(SafeFileHandle handle)
    {
        if (!GetFileInformationByHandleEx(handle, InfoClass.FileAttributeTagInfo, out FileAttributeTag tag, (uint)Marshal.SizeOf<FileAttributeTag>()))
            return SkipReason.IoError;
        var attributes = (FileAttributes)tag.FileAttributes;
        if (CloudPlaceholderPolicy.IsPlaceholder(attributes))
            return SkipReason.CloudPlaceholder;
        if ((attributes & FileAttributes.ReparsePoint) != 0)
            return SkipReason.ReparsePoint;
        if ((attributes & FileAttributes.Directory) != 0)
            return SkipReason.IoError;
        return null;
    }

    internal static FileIdentity? ReadIdentity(SafeFileHandle handle)
    {
        if (!GetFileInformationByHandleEx(handle, InfoClass.FileIdInfo, out FileIdInformation id, (uint)Marshal.SizeOf<FileIdInformation>())
            || !GetFileInformationByHandleEx(handle, InfoClass.FileStandardInfo, out FileStandard standard, (uint)Marshal.SizeOf<FileStandard>())
            || !GetFileInformationByHandleEx(handle, InfoClass.FileBasicInfo, out FileBasic basic, (uint)Marshal.SizeOf<FileBasic>()))
            return null;

        return new FileIdentity(
            id.VolumeSerialNumber,
            new UInt128(id.IdHigh, id.IdLow),
            standard.NumberOfLinks,
            standard.EndOfFile,
            new DateTimeOffset(DateTime.FromFileTimeUtc(basic.LastWriteTime)));
    }

    /// <summary>
    /// SetFileTime com 0xFFFFFFFF no último acesso: as leituras deste handle deixam de atualizar essa data.
    /// Nenhuma data é alterada. Exige o direito FILE_WRITE_ATTRIBUTES no handle.
    /// </summary>
    internal static bool SuspendLastAccessUpdate(SafeFileHandle handle)
    {
        var keep = -1L;
        return SetFileTime(handle, IntPtr.Zero, ref keep, IntPtr.Zero);
    }

    internal static SkipReason Classify(int error) => error switch
    {
        ErrorFileNotFound or ErrorPathNotFound => SkipReason.NotFound,
        ErrorAccessDenied => SkipReason.AccessDenied,
        ErrorSharingViolation or ErrorLockViolation => SkipReason.InUse,
        _ => SkipReason.IoError,
    };

    internal static string Describe(int error) => Marshal.GetPInvokeErrorMessage(error);

    private static string ToWin32Path(string path)
    {
        if (path.Length < 248 || path.StartsWith(@"\\?\", StringComparison.Ordinal))
            return path;
        return path.StartsWith(@"\\", StringComparison.Ordinal) ? @"\\?\UNC\" + path[2..] : @"\\?\" + path;
    }

    [LibraryImport("kernel32.dll", EntryPoint = "CreateFileW", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
    private static partial SafeFileHandle CreateFile(string fileName, uint access, uint share, IntPtr security, uint disposition, uint flags, IntPtr template);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetFileInformationByHandleEx(SafeFileHandle handle, InfoClass infoClass, out FileAttributeTag info, uint size);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetFileInformationByHandleEx(SafeFileHandle handle, InfoClass infoClass, out FileIdInformation info, uint size);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetFileInformationByHandleEx(SafeFileHandle handle, InfoClass infoClass, out FileStandard info, uint size);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetFileInformationByHandleEx(SafeFileHandle handle, InfoClass infoClass, out FileBasic info, uint size);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool SetFileTime(SafeFileHandle handle, IntPtr creation, ref long lastAccess, IntPtr lastWrite);

    [StructLayout(LayoutKind.Sequential)]
    private struct FileAttributeTag
    {
        public uint FileAttributes;
        public uint ReparseTag;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct FileIdInformation
    {
        public ulong VolumeSerialNumber;
        public ulong IdLow;
        public ulong IdHigh;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct FileStandard
    {
        public long AllocationSize;
        public long EndOfFile;
        public uint NumberOfLinks;
        public byte DeletePending;
        public byte Directory;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct FileBasic
    {
        public long CreationTime;
        public long LastAccessTime;
        public long LastWriteTime;
        public long ChangeTime;
        public uint FileAttributes;
    }
}
