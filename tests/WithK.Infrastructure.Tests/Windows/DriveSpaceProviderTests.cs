using WithK.Infrastructure.Windows;

namespace WithK.Infrastructure.Tests.Windows;

public class DriveSpaceProviderTests
{
    [Fact]
    public void Numbers_are_consistent()
    {
        var drives = new DriveSpaceProvider().FixedDrives();
        Assert.NotEmpty(drives);
        Assert.All(drives, d =>
        {
            Assert.True(d.TotalBytes > 0 && d.FreeBytes >= 0 && d.FreeBytes <= d.TotalBytes);
            Assert.Equal(d.TotalBytes - d.FreeBytes, d.UsedBytes);
        });
    }
}
