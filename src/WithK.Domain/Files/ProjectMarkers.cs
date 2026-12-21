namespace WithK.Domain.Files;

/// <summary>Arquivos e pastas que indicam a raiz de um projeto de desenvolvimento.</summary>
public static class ProjectMarkers
{
    private static readonly HashSet<string> Directories = new(StringComparer.OrdinalIgnoreCase) { ".git", ".svn", ".hg" };

    private static readonly HashSet<string>.AlternateLookup<ReadOnlySpan<char>> DirectoryLookup =
        Directories.GetAlternateLookup<ReadOnlySpan<char>>();

    private static readonly HashSet<string>.AlternateLookup<ReadOnlySpan<char>> Names =
        new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            ".git", // em worktrees e submódulos, .git é um arquivo
            "package.json", "pyproject.toml", "Cargo.toml", "go.mod", "pom.xml", "build.gradle",
        }.GetAlternateLookup<ReadOnlySpan<char>>();

    private static readonly HashSet<string>.AlternateLookup<ReadOnlySpan<char>> Extensions =
        new HashSet<string>(StringComparer.OrdinalIgnoreCase) { ".sln", ".slnx", ".csproj" }.GetAlternateLookup<ReadOnlySpan<char>>();

    public static bool IsMarkerDirectory(string directory) => DirectoryLookup.Contains(Path.GetFileName(directory.AsSpan()));

    /// <summary>Chamado uma vez por arquivo da varredura: não aloca.</summary>
    public static bool IsMarkerFile(ReadOnlySpan<char> fileName) =>
        Names.Contains(fileName) || Extensions.Contains(Path.GetExtension(fileName));
}
