namespace WithK.Application.Abstractions;

public enum VolumeKind
{
    Unknown,
    Fixed,
    Removable,
    Network,
    Optical,
    Ram,
}

/// <summary>Se o NTFS atualiza a data de último acesso. Sem certeza, a data não deve pesar na decisão.</summary>
public enum LastAccessTracking
{
    Unknown,
    Enabled,
    Disabled,
}

public sealed record VolumeInfo(string RootPath, VolumeKind Kind, string? FileSystem, LastAccessTracking LastAccess);

public interface IVolumeInfoProvider
{
    VolumeInfo Describe(string path);
}
