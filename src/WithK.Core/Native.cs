using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace WithK.Core;

internal static class Native
{
    private const uint FILE_READ_ATTRIBUTES = 0x80;
    private const uint FILE_SHARE_ALL = 0x1 | 0x2 | 0x4;
    private const uint OPEN_EXISTING = 3;
    private const uint FILE_FLAG_BACKUP_SEMANTICS = 0x02000000; // necessário para abrir diretórios
    private const uint FILE_NAME_NORMALIZED = 0x0;

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern SafeFileHandle CreateFileW(
        string lpFileName, uint dwDesiredAccess, uint dwShareMode, IntPtr lpSecurityAttributes,
        uint dwCreationDisposition, uint dwFlagsAndAttributes, IntPtr hTemplateFile);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern uint GetFinalPathNameByHandleW(
        SafeFileHandle hFile, char[] lpszFilePath, uint cchFilePath, uint dwFlags);

    /// <summary>
    /// Resolve o caminho final de um item existente seguindo symlinks, junctions,
    /// nomes curtos 8.3 e unidades SUBST. Retorna null se não for possível abrir.
    /// Abre apenas com FILE_READ_ATTRIBUTES: não altera nada nem bloqueia o arquivo.
    /// </summary>
    public static string? GetFinalPath(string path)
    {
        using var handle = CreateFileW(path, FILE_READ_ATTRIBUTES, FILE_SHARE_ALL, IntPtr.Zero,
            OPEN_EXISTING, FILE_FLAG_BACKUP_SEMANTICS, IntPtr.Zero);
        if (handle.IsInvalid)
            return null;

        var buffer = new char[1024];
        uint len = GetFinalPathNameByHandleW(handle, buffer, (uint)buffer.Length, FILE_NAME_NORMALIZED);
        if (len == 0)
            return null;
        if (len > buffer.Length)
        {
            buffer = new char[len];
            len = GetFinalPathNameByHandleW(handle, buffer, len, FILE_NAME_NORMALIZED);
            if (len == 0 || len > buffer.Length)
                return null;
        }

        return StripDevicePrefix(new string(buffer, 0, (int)len));
    }

    internal static string StripDevicePrefix(string p)
    {
        if (p.StartsWith(@"\\?\UNC\", StringComparison.OrdinalIgnoreCase))
            return @"\\" + p[8..];
        if (p.StartsWith(@"\\?\", StringComparison.Ordinal))
            return p[4..];
        return p;
    }

    // ---- Lixeira (SHFileOperation com FOF_ALLOWUNDO) ----

    private const uint FO_DELETE = 0x0003;
    private const ushort FOF_SILENT = 0x0004;
    private const ushort FOF_NOCONFIRMATION = 0x0010;
    private const ushort FOF_ALLOWUNDO = 0x0040;
    private const ushort FOF_NOERRORUI = 0x0400;
    private const ushort FOF_WANTNUKEWARNING = 0x4000;

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct SHFILEOPSTRUCT
    {
        public IntPtr hwnd;
        public uint wFunc;
        public string pFrom;
        public string? pTo;
        public ushort fFlags;
        [MarshalAs(UnmanagedType.Bool)] public bool fAnyOperationsAborted;
        public IntPtr hNameMappings;
        public string? lpszProgressTitle;
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern int SHFileOperationW(ref SHFILEOPSTRUCT lpFileOp);

    /// <summary>
    /// Move para a Lixeira. FOF_WANTNUKEWARNING faz o Windows avisar caso o item
    /// fosse excluído permanentemente (ex.: unidade sem Lixeira) em vez de excluir em silêncio.
    /// </summary>
    public static (bool ok, int code, bool aborted) MoveToRecycleBin(string path)
    {
        var op = new SHFILEOPSTRUCT
        {
            wFunc = FO_DELETE,
            pFrom = path + '\0' + '\0',
            fFlags = FOF_ALLOWUNDO | FOF_NOCONFIRMATION | FOF_SILENT | FOF_NOERRORUI | FOF_WANTNUKEWARNING,
        };
        int rc = SHFileOperationW(ref op);
        return (rc == 0 && !op.fAnyOperationsAborted, rc, op.fAnyOperationsAborted);
    }
}
