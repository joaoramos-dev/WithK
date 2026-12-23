using System.Security;
using Microsoft.Win32;
using WithK.Application.Abstractions;
using WithK.Infrastructure.Windows;

namespace WithK.Infrastructure.FileSystem;

/// <summary>Tipo de unidade, sistema de arquivos e política de último acesso. Só lê o registro, nunca escreve.</summary>
public sealed class VolumeInfoProvider : IVolumeInfoProvider
{
    private const string FileSystemKey = @"SYSTEM\CurrentControlSet\Control\FileSystem";
    private const string LastAccessValue = "NtfsDisableLastAccessUpdate";

    public VolumeInfo Describe(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        var full = Path.GetFullPath(path);
        var root = Path.GetPathRoot(full) ?? full;
        if (root.StartsWith(@"\\", StringComparison.Ordinal))
            return new VolumeInfo(root, VolumeKind.Network, null, LastAccessTracking.Unknown);

        var drive = new DriveInfo(root);
        var kind = drive.DriveType switch
        {
            DriveType.Fixed => VolumeKind.Fixed,
            DriveType.Removable => VolumeKind.Removable,
            DriveType.Network => VolumeKind.Network,
            DriveType.CDRom => VolumeKind.Optical,
            DriveType.Ram => VolumeKind.Ram,
            _ => VolumeKind.Unknown,
        };

        string? fileSystem = null;
        try
        {
            if (drive.IsReady)
                fileSystem = drive.DriveFormat;
        }
        catch (IOException)
        {
            // Unidade sem mídia ou indisponível: sistema de arquivos desconhecido.
        }
        catch (UnauthorizedAccessException)
        {
            // Idem.
        }

        var lastAccess = string.Equals(fileSystem, "NTFS", StringComparison.OrdinalIgnoreCase)
            ? ReadNtfsLastAccessPolicy()
            : LastAccessTracking.Unknown;
        return new VolumeInfo(root, kind, fileSystem, lastAccess) { IsSolidState = kind == VolumeKind.Fixed && NativeFile.IsSolidState(root) };
    }

    /// <summary>
    /// Bit 0 de NtfsDisableLastAccessUpdate: 1 desliga a atualização. Valores do Windows 10+:
    /// 0x80000000/0x80000002 ligado, 0x80000001/0x80000003 desligado (gerenciado pelo usuário/sistema).
    /// </summary>
    internal static LastAccessTracking Interpret(object? value) => value switch
    {
        int v => (v & 1) == 0 ? LastAccessTracking.Enabled : LastAccessTracking.Disabled,
        _ => LastAccessTracking.Unknown,
    };

    private static LastAccessTracking ReadNtfsLastAccessPolicy()
    {
        try
        {
            using var key = Registry.LocalMachine.OpenSubKey(FileSystemKey, writable: false);
            return Interpret(key?.GetValue(LastAccessValue));
        }
        catch (SecurityException)
        {
            return LastAccessTracking.Unknown;
        }
        catch (UnauthorizedAccessException)
        {
            return LastAccessTracking.Unknown;
        }
    }
}
