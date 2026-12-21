using WithK.Application.Abstractions;

namespace WithK.Infrastructure.Windows;

public sealed class DriveSpaceProvider : IDriveSpaceProvider
{
    public IReadOnlyList<DriveSpace> FixedDrives()
    {
        var result = new List<DriveSpace>();
        foreach (var drive in DriveInfo.GetDrives())
        {
            try
            {
                if (drive.DriveType == DriveType.Fixed && drive.IsReady && drive.TotalSize > 0)
                    result.Add(new DriveSpace(drive.Name, string.IsNullOrWhiteSpace(drive.VolumeLabel) ? null : drive.VolumeLabel, drive.TotalSize, drive.TotalFreeSpace));
            }
            catch (IOException)
            {
                // Unidade bloqueada (ex.: BitLocker) ou removida agora: fica de fora.
            }
            catch (UnauthorizedAccessException)
            {
                // Idem.
            }
        }
        return result;
    }
}
