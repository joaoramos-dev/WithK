namespace WithK.Core;

/// <summary>Categorias de classificação (spec §3.2).</summary>
public enum Category
{
    Temporary,
    Cache,
    Orphan,
    AppResidue,
    Duplicate,
    Old,
    Large,
    AbandonedFolder,
    Other,
}

/// <summary>
/// Nível de confiança (spec §3.3). <see cref="Protected"/> nunca pode ser removido.
/// Ordem numérica crescente = mais evidência de que é descartável.
/// </summary>
public enum Confidence
{
    Protected = 0,
    Low = 1,
    Moderate = 2,
    High = 3,
}

/// <summary>Metadados coletados de um arquivo ou diretório durante a varredura.</summary>
public sealed record FileEntry(
    string FullPath,
    bool IsDirectory,
    long Size,
    DateTime CreatedUtc,
    DateTime ModifiedUtc,
    DateTime? AccessedUtc,
    FileAttributes Attributes)
{
    public string Name => Path.GetFileName(FullPath.TrimEnd('\\'));
    public string Extension => IsDirectory ? string.Empty : Path.GetExtension(FullPath).ToLowerInvariant();
    public bool IsReparsePoint => (Attributes & FileAttributes.ReparsePoint) != 0;
}

/// <summary>Resultado de análise de um item: categoria, confiança e evidências.</summary>
public sealed class Finding
{
    public required FileEntry Entry { get; init; }
    public Category Category { get; set; }
    public Confidence Confidence { get; set; }
    public List<string> Reasons { get; } = new();

    /// <summary>Para duplicatas: identificador do grupo de conteúdo idêntico.</summary>
    public string? DuplicateGroup { get; set; }

    /// <summary>Para duplicatas: caminho da cópia que será mantida.</summary>
    public string? DuplicateOf { get; set; }

    public string FullPath => Entry.FullPath;
    public long Size => Entry.Size;

    /// <summary>Reduz a confiança para no máximo <paramref name="max"/>, registrando o motivo.</summary>
    public void Cap(Confidence max, string reason)
    {
        if (Confidence > max)
        {
            Confidence = max;
            Reasons.Add(reason);
        }
    }
}

public sealed record ScanProgress(long FilesSeen, long DirectoriesSeen, long BytesSeen, string? CurrentPath);

public sealed class ScanOptions
{
    public IReadOnlyList<string> Roots { get; init; } = Array.Empty<string>();

    /// <summary>Itens modificados há menos que isso nunca recebem confiança acima de Baixa.</summary>
    public TimeSpan RecentActivityWindow { get; init; } = TimeSpan.FromDays(14);

    /// <summary>Temporários só recebem Alta confiança se intocados por pelo menos esse tempo.</summary>
    public TimeSpan TempMinAge { get; init; } = TimeSpan.FromDays(7);

    public TimeSpan OldThreshold { get; init; } = TimeSpan.FromDays(365);
    public TimeSpan AbandonedFolderThreshold { get; init; } = TimeSpan.FromDays(730);
    public long LargeFileThreshold { get; init; } = 500L * 1024 * 1024;
    public long AbandonedFolderMinSize { get; init; } = 50L * 1024 * 1024;
    public long DuplicateMinSize { get; init; } = 1024 * 1024;
    public bool FindDuplicates { get; init; } = true;

    /// <summary>Data de referência (injetável para testes).</summary>
    public DateTime NowUtc { get; init; } = DateTime.UtcNow;
}

public sealed class ScanResult
{
    public required IReadOnlyList<Finding> Findings { get; init; }
    public long FilesScanned { get; init; }
    public long BytesScanned { get; init; }
    public long ProtectedItemsSkipped { get; init; }
    public IReadOnlyList<string> Errors { get; init; } = Array.Empty<string>();
    public bool Cancelled { get; init; }
}
