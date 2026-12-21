namespace WithK.Application.Abstractions;

/// <summary>Espaço de uma unidade fixa, como informado pelo Windows.</summary>
public sealed record DriveSpace(string Root, string? Label, long TotalBytes, long FreeBytes)
{
    public long UsedBytes => TotalBytes - FreeBytes;
}

public interface IDriveSpaceProvider
{
    /// <summary>Unidades fixas disponíveis agora. Uma unidade que não responde é omitida.</summary>
    IReadOnlyList<DriveSpace> FixedDrives();
}
