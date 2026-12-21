using WithK.Domain.Files;

namespace WithK.Domain.Tests.Files;

public class FileSignalsTests
{
    private static DateTimeOffset Year(int y) => new(y, 1, 1, 0, 0, 0, TimeSpan.Zero);

    private static DateTimeOffset Activity(int created, int written) =>
        new FileEntry(@"D:\x", "a", 1, Year(created), Year(written), Year(2026), FileAttributes.Normal).ActivityUtc;

    [Fact]
    public void Activity_is_the_newest_of_creation_and_write()
    {
        Assert.Equal(Year(2026), Activity(2026, 2010)); // copiado ou extraído recentemente
        Assert.Equal(Year(2024), Activity(2020, 2024));
        Assert.Equal(DateTimeOffset.MaxValue, Activity(1601, 1601)); // data inválida nunca parece antiga
    }

    [Theory]
    [InlineData("setup.MSI", FileKind.Installer)]
    [InlineData("a.log", FileKind.Log)]
    [InlineData("a.dmp", FileKind.Dump)]
    [InlineData("a.zip.crdownload", FileKind.Partial)]
    [InlineData("setup.exe", FileKind.Other)]
    [InlineData("log", FileKind.Other)]
    public void Kind_comes_from_the_extension(string name, FileKind expected) => Assert.Equal(expected, FileKinds.Of(name));

    [Fact]
    public void Project_markers()
    {
        Assert.True(ProjectMarkers.IsMarkerDirectory(@"D:\p\.git"));
        Assert.False(ProjectMarkers.IsMarkerDirectory(@"D:\p\git"));
        Assert.True(ProjectMarkers.IsMarkerFile("WithK.slnx"));
        Assert.True(ProjectMarkers.IsMarkerFile("PACKAGE.json"));
        Assert.False(ProjectMarkers.IsMarkerFile("package-lock.json"));
    }
}
