using WithK.Application.Abstractions;

namespace WithK.Infrastructure;

/// <summary>Diretórios do WithK em %LOCALAPPDATA%\WithK (sem roaming: logs e histórico são da máquina).</summary>
public sealed class AppDataPaths : IAppDataPaths
{
    public AppDataPaths()
        : this(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "WithK"))
    {
    }

    /// <summary>Permite apontar para outra raiz (testes).</summary>
    public AppDataPaths(string root)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(root);
        if (!Path.IsPathFullyQualified(root))
            throw new ArgumentException("A raiz deve ser um caminho absoluto.", nameof(root));
        Root = Path.GetFullPath(root);
    }

    public string Root { get; }
    public string Logs => Path.Combine(Root, "logs");
    public string Data => Path.Combine(Root, "data");

    public void EnsureCreated()
    {
        Directory.CreateDirectory(Logs);
        Directory.CreateDirectory(Data);
    }
}
