using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32.SafeHandles;
using WithK.Domain.Files;
using WithK.Domain.Fingerprinting;

namespace WithK.Infrastructure.Windows;

/// <summary>
/// Abertura de arquivos e consultas pelo handle (Win32). Toda abertura usa FILE_FLAG_OPEN_REPARSE_POINT
/// (não segue links) e FILE_FLAG_OPEN_NO_RECALL (nunca traz dados da nuvem). A análise usa compartilhamento total e não
/// bloqueia outros programas; só a remoção prende arquivos (<see cref="OpenExclusive"/>), os renomeia e, na quarentena, os apaga.
/// </summary>
internal static partial class NativeFile
{
    internal const uint FileReadAttributes = 0x0080;
    internal const uint FileWriteAttributes = 0x0100;
    internal const uint GenericRead = 0x8000_0000;
    internal const uint AccessDelete = 0x0001_0000;
    internal const uint ShareRead = 0x1;
    internal const uint ShareNone = 0;

    internal const int ErrorFileNotFound = 2;
    internal const int ErrorPathNotFound = 3;
    internal const int ErrorAccessDenied = 5;
    internal const int ErrorSharingViolation = 32;
    internal const int ErrorLockViolation = 33;
    internal const int ErrorFileExists = 80;
    internal const int ErrorAlreadyExists = 183;

    private const uint ShareAll = 0x1 | 0x2 | 0x4; // READ | WRITE | DELETE
    private const uint OpenExisting = 3;
    private const uint FlagOpenReparsePoint = 0x0020_0000;
    private const uint FlagOpenNoRecall = 0x0010_0000;
    private const uint FlagSequentialScan = 0x0800_0000;
    private const uint FlagBackupSemantics = 0x0200_0000; // necessário para abrir pastas
    private const sbyte ExposePlaceholders = 2; // PHCM_EXPOSE_PLACEHOLDERS

    private enum InfoClass
    {
        FileBasicInfo = 0,
        FileStandardInfo = 1,
        FileRenameInfo = 3,
        FileAttributeTagInfo = 9,
        FileIdInfo = 18,
        FileDispositionInfoEx = 21,
    }

    private static readonly Lazy<bool> PlaceholdersVisible = new(() =>
    {
        // Devolve o modo anterior ou um valor negativo em caso de erro.
        return RtlSetProcessPlaceholderCompatibilityMode(ExposePlaceholders) >= 0
            && RtlQueryProcessPlaceholderCompatibilityMode() == ExposePlaceholders;
    });

    /// <summary>
    /// Por padrão o Windows disfarça placeholders de nuvem como arquivos comuns para processos .NET: sem tag de reparse
    /// nem atributos de recall. Sem esta chamada, um arquivo só na nuvem pareceria local e poderia ser baixado ao ser lido.
    /// Vale para o processo inteiro. Se falhar, a análise não pode começar.
    /// </summary>
    internal static void EnsurePlaceholdersVisible()
    {
        if (!PlaceholdersVisible.Value)
            throw new PlatformNotSupportedException("O Windows não permitiu identificar arquivos que estão só na nuvem; a análise não é segura.");
    }

    /// <summary>Abre o arquivo ou devolve null com o código de erro Win32.</summary>
    internal static SafeFileHandle? Open(string path, uint access, bool sequential, out int error)
    {
        EnsurePlaceholdersVisible();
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

    /// <summary>
    /// Prende um arquivo. Ao contrário de <see cref="Open"/>, só o divide no modo pedido: falha se outro programa já o
    /// abriu de forma incompatível e impede que alguém o faça enquanto o handle existir.
    /// </summary>
    internal static SafeFileHandle? OpenExclusive(string path, uint access, uint share, out int error)
    {
        EnsurePlaceholdersVisible();
        var handle = CreateFile(ToWin32Path(path), access, share, IntPtr.Zero, OpenExisting, FlagOpenReparsePoint | FlagOpenNoRecall | FlagSequentialScan, IntPtr.Zero);
        if (!handle.IsInvalid)
        {
            error = 0;
            return handle;
        }
        error = Marshal.GetLastPInvokeError();
        handle.Dispose();
        return null;
    }

    /// <summary>Caminho real do arquivo aberto, sem links no meio e sem o prefixo \\?\. Null se o volume não responder.</summary>
    internal static string? FinalPath(SafeFileHandle handle)
    {
        ArgumentNullException.ThrowIfNull(handle);
        var buffer = new char[32_768];
        var length = GetFinalPathNameByHandle(handle, buffer, (uint)buffer.Length, 0);
        if (length == 0 || length >= buffer.Length)
            return null;
        var path = new string(buffer, 0, (int)length);
        return path.StartsWith(@"\\?\UNC\", StringComparison.Ordinal) ? @"\\" + path[8..]
            : path.StartsWith(@"\\?\", StringComparison.Ordinal) ? path[4..]
            : path;
    }

    /// <summary>Caminho real de uma pasta existente, com os links resolvidos. Null se ela não puder ser aberta.</summary>
    internal static string? DirectoryFinalPath(string path)
    {
        using var handle = CreateFile(ToWin32Path(path), FileReadAttributes, ShareAll, IntPtr.Zero, OpenExisting, FlagBackupSemantics, IntPtr.Zero);
        return handle.IsInvalid ? null : FinalPath(handle);
    }

    internal static FileStamp? ReadStamp(SafeFileHandle handle) =>
        GetFileInformationByHandleEx(handle, InfoClass.FileStandardInfo, out FileStandard standard, (uint)Marshal.SizeOf<FileStandard>())
        && GetFileInformationByHandleEx(handle, InfoClass.FileBasicInfo, out FileBasic basic, (uint)Marshal.SizeOf<FileBasic>())
            ? new FileStamp(standard.EndOfFile, Utc(basic.CreationTime), Utc(basic.LastWriteTime))
            : null;

    internal static FileAttributes? ReadAttributes(SafeFileHandle handle) =>
        GetFileInformationByHandleEx(handle, InfoClass.FileBasicInfo, out FileBasic basic, (uint)Marshal.SizeOf<FileBasic>())
            ? (FileAttributes)basic.FileAttributes : null;

    /// <summary>
    /// Renomeia o arquivo aberto, no mesmo volume. Nunca substitui um existente e nunca copia. Exige DELETE no handle.
    /// Zero se deu certo; senão, o código de erro Win32.
    /// </summary>
    internal static int Rename(SafeFileHandle handle, string destination)
    {
        var name = Encoding.Unicode.GetBytes(ToWin32Path(destination));
        // FILE_RENAME_INFO: ReplaceIfExists (falso) alinhado a um ponteiro, RootDirectory (nulo), FileNameLength e FileName.
        var lengthOffset = 2 * IntPtr.Size;
        var info = new byte[lengthOffset + sizeof(uint) + name.Length + sizeof(char)];
        BitConverter.TryWriteBytes(info.AsSpan(lengthOffset), (uint)name.Length);
        name.CopyTo(info, lengthOffset + sizeof(uint));
        return SetFileInformationByHandle(handle, InfoClass.FileRenameInfo, info, (uint)info.Length) ? 0 : Marshal.GetLastPInvokeError();
    }

    /// <summary>
    /// Apaga o arquivo aberto, seja qual for o caminho que ele tenha agora. O nome some quando o handle é fechado.
    /// Exige DELETE no handle. Zero se deu certo; senão, o código de erro Win32.
    /// </summary>
    internal static int Delete(SafeFileHandle handle)
    {
        const uint Delete = 0x1, PosixSemantics = 0x2, IgnoreReadOnly = 0x10;
        var info = BitConverter.GetBytes(Delete | PosixSemantics | IgnoreReadOnly);
        return SetFileInformationByHandle(handle, InfoClass.FileDispositionInfoEx, info, (uint)info.Length) ? 0 : Marshal.GetLastPInvokeError();
    }

    private static DateTimeOffset Utc(long fileTime) => new(DateTime.FromFileTimeUtc(fileTime));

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
            Utc(basic.LastWriteTime));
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

    /// <summary>
    /// Tag de reparse de uma pasta, lida pelo handle aberto sobre o próprio ponto de reparse
    /// (OPEN_REPARSE_POINT, sem seguir o link e sem acionar o provedor de nuvem). Null se não der para abrir.
    /// </summary>
    internal static uint? ReadDirectoryReparseTag(string path)
    {
        EnsurePlaceholdersVisible();
        using var handle = CreateFile(ToWin32Path(path), FileReadAttributes, ShareAll, IntPtr.Zero, OpenExisting,
            FlagOpenReparsePoint | FlagOpenNoRecall | FlagBackupSemantics, IntPtr.Zero);
        if (handle.IsInvalid)
            return null;
        if (!GetFileInformationByHandleEx(handle, InfoClass.FileAttributeTagInfo, out FileAttributeTag tag, (uint)Marshal.SizeOf<FileAttributeTag>()))
            return null;
        return (tag.FileAttributes & (uint)FileAttributes.ReparsePoint) != 0 ? tag.ReparseTag : 0;
    }

    /// <summary>
    /// IO_REPARSE_TAG_CLOUD (0x9000001A) e as variantes CLOUD_1 a CLOUD_F (0x9000101A a 0x9000F01A), usadas pela
    /// Cloud Files API (OneDrive e outros). Os bits 12 a 15 distinguem as variantes.
    /// </summary>
    internal static bool IsCloudTag(uint tag) => (tag & 0xFFFF_0FFF) == 0x9000_001A;

    /// <summary>
    /// FileProcessIdsUsingFileInformation: verdadeiro se algum processo tem o arquivo aberto para dados. Handles que só
    /// leem atributos, como o desta consulta, não contam. Null se o volume não responder.
    /// </summary>
    internal static bool? IsOpenedByAnyProcess(SafeFileHandle handle)
    {
        const int Capacity = 512;
        // NumberOfProcessIdsInList (com alinhamento) seguido dos identificadores.
        var buffer = new long[1 + Capacity];
        var status = NtQueryInformationFile(handle, new IntPtr[2], buffer, (uint)(buffer.Length * sizeof(long)), 47);
        return status < 0 ? null : (uint)buffer[0] > 0;
    }

    /// <summary>
    /// Verdadeiro só se o disco da unidade (ex.: C:\) informa que não tem custo de busca. Abre o volume sem nenhum
    /// direito de leitura ou escrita, o que dispensa administrador, e só faz essa consulta.
    /// </summary>
    internal static bool IsSolidState(string root)
    {
        const uint QueryProperty = 0x002D_1400; // IOCTL_STORAGE_QUERY_PROPERTY
        const uint SeekPenalty = 7; // StorageDeviceSeekPenaltyProperty
        if (root is not [_, ':', ..])
            return false;
        using var volume = CreateFile($@"\\.\{root[0]}:", 0, ShareAll, IntPtr.Zero, OpenExisting, 0, IntPtr.Zero);
        if (volume.IsInvalid)
            return false;
        // Resposta: versão, tamanho e um byte que indica se há custo de busca.
        var answer = new uint[3];
        return DeviceIoControl(volume, QueryProperty, [SeekPenalty, 0, 0], 3 * sizeof(uint), answer, 3 * sizeof(uint), out var written, IntPtr.Zero)
            && written > 2 * sizeof(uint) && (answer[2] & 0xFF) == 0;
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

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool DeviceIoControl(SafeFileHandle device, uint code, uint[] input, uint inputSize, [Out] uint[] output, uint outputSize, out uint written, IntPtr overlapped);

    [LibraryImport("ntdll.dll")]
    private static partial int NtQueryInformationFile(SafeFileHandle handle, [Out] IntPtr[] ioStatusBlock, [Out] long[] info, uint length, int infoClass);

    [LibraryImport("ntdll.dll")]
    private static partial sbyte RtlSetProcessPlaceholderCompatibilityMode(sbyte mode);

    [LibraryImport("ntdll.dll")]
    private static partial sbyte RtlQueryProcessPlaceholderCompatibilityMode();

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
    private static partial bool SetFileInformationByHandle(SafeFileHandle handle, InfoClass infoClass, byte[] info, uint size);

    [LibraryImport("kernel32.dll", EntryPoint = "GetFinalPathNameByHandleW", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
    private static partial uint GetFinalPathNameByHandle(SafeFileHandle handle, [Out] char[] path, uint length, uint flags);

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
