using WithK.Infrastructure.Windows;
using WithK.TestKit;

namespace WithK.Infrastructure.Tests.Windows;

/// <summary>Confere o item que o Shell entende, sem abrir janelas do Explorer.</summary>
public class FileRevealerTests
{
    [Theory]
    [InlineData("simples.txt")]
    [InlineData("com espaços.txt")]
    [InlineData("vírgula, no nome.txt")]
    [InlineData("d'água.txt")]
    [InlineData("ação & reação (1) %TEMP% ^.txt")]
    [InlineData(@"pasta, com vírgula\日本語 😀.txt")]
    [InlineData("a,select,b.txt")]
    public void Shell_resolves_the_exact_item(string name)
    {
        using var sandbox = new SandboxBuilder();
        var path = sandbox.File(name);
        Assert.Equal(path, FileRevealer.Resolve(path), ignoreCase: true);
        Assert.Equal(Path.GetDirectoryName(path), FileRevealer.Resolve(Path.GetDirectoryName(path)!), ignoreCase: true);
    }

    [Fact]
    public async Task Missing_or_special_paths_are_reported_as_failure()
    {
        using var sandbox = new SandboxBuilder();
        var revealer = new FileRevealer();
        Assert.False(await revealer.RevealAsync(sandbox.PathOf("não existe.txt")));
        Assert.False(await revealer.RevealAsync("shell:Downloads"));
        Assert.False(await revealer.RevealAsync("relativo.txt"));
    }
}
