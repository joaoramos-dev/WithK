using WithK.Domain.Files;

namespace WithK.Domain.Tests.Protection;

public class PathSafetyTests
{
    [Theory]
    [InlineData("")]
    [InlineData(@"dados\a.txt")]
    [InlineData(@"C:a.txt")]
    [InlineData(@"\dados\a.txt")]
    [InlineData(@"C:\dados\..\Windows\a.txt")]
    [InlineData(@"C:\dados\.\a.txt")]
    [InlineData(@"C:\dados\a.txt:fluxo")]
    [InlineData(@"C:\dados\NUL")]
    [InlineData(@"C:\dados\con.txt")]
    [InlineData(@"C:\COM1\a.txt")]
    [InlineData(@"\\.\PhysicalDrive0")]
    [InlineData(@"\\?\C:\dados\a.txt")]
    [InlineData(@"\??\C:\dados\a.txt")]
    [InlineData(@"C:\dados\a.txt.")]
    [InlineData(@"C:\dados \a.txt")]
    [InlineData(@"C:/dados/a.txt")]
    [InlineData(@"C:\dados\*.txt")]
    public void Ambiguous_paths_are_rejected(string path) => Assert.NotNull(PathSafety.Problem(path));

    [Theory]
    [InlineData(@"C:\")]
    [InlineData(@"C:\dados\a.txt")]
    [InlineData(@"C:\dados\..a\b..c.txt")]
    [InlineData(@"C:\dados\console.txt")]
    [InlineData(@"C:\Usuários\João\férias (1).jpg")]
    [InlineData(@"\\srv\share\a.txt")]
    public void Ordinary_paths_are_accepted(string path) => Assert.Null(PathSafety.Problem(path));
}
