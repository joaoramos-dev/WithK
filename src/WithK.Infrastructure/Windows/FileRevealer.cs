using System.Runtime.InteropServices;
using WithK.Application.Abstractions;

namespace WithK.Infrastructure.Windows;

/// <summary>
/// Usa a API do Shell com o identificador do item. Não monta linha de comando do explorer.exe: um nome com
/// vírgula ou aspas não pode virar argumento.
/// </summary>
public sealed partial class FileRevealer : IFileRevealer
{
    public Task<bool> RevealAsync(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        var done = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        // O Shell exige um thread STA e pode demorar: não usa o da interface.
        var thread = new Thread(() =>
        {
            try
            {
                done.SetResult(WithItem(path, id => SHOpenFolderAndSelectItems(id, 0, IntPtr.Zero, 0) >= 0));
            }
            catch (Exception ex) when (ex is COMException or ExternalException)
            {
                done.SetResult(false);
            }
        })
        { IsBackground = true, Name = "Explorer" };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        return done.Task;
    }

    /// <summary>Caminho que o Shell entende para o item, sem abrir nada. Null se ele não existe.</summary>
    internal static string? Resolve(string path)
    {
        string? result = null;
        WithItem(path, id =>
        {
            var buffer = new char[32_768];
            if (SHGetPathFromIDListEx(id, buffer, (uint)buffer.Length, 0))
                result = new string(buffer, 0, Array.IndexOf(buffer, '\0'));
            return true;
        });
        return result;
    }

    private static bool WithItem(string path, Func<IntPtr, bool> action)
    {
        // Só caminhos absolutos do disco: o Shell também aceitaria "shell:" e outros endereços especiais.
        if (!Path.IsPathFullyQualified(path) || !Path.Exists(path))
            return false;
        if (SHParseDisplayName(Path.GetFullPath(path), IntPtr.Zero, out var id, 0, out _) < 0)
            return false;
        try
        {
            return action(id);
        }
        finally
        {
            Marshal.FreeCoTaskMem(id);
        }
    }

    [LibraryImport("shell32.dll", StringMarshalling = StringMarshalling.Utf16)]
    private static partial int SHParseDisplayName(string name, IntPtr bindContext, out IntPtr itemId, uint attributesIn, out uint attributesOut);

    [LibraryImport("shell32.dll")]
    private static partial int SHOpenFolderAndSelectItems(IntPtr folderOrItem, uint count, IntPtr items, uint flags);

    [LibraryImport("shell32.dll", StringMarshalling = StringMarshalling.Utf16)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool SHGetPathFromIDListEx(IntPtr itemId, [Out] char[] path, uint length, uint options);
}
