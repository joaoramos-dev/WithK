using WithK.Domain.Files;

namespace WithK.Application.Abstractions;

/// <summary>Evento emitido pelo scanner, na ordem em que a varredura acontece.</summary>
public abstract record ScanEvent;

/// <summary>A pasta começou a ser listada.</summary>
public sealed record DirectoryEntered(string Path) : ScanEvent
{
    /// <summary>Criação da pasta, vinda da listagem da pasta de cima. Null nas raízes, que não são listadas.</summary>
    public DateTimeOffset? CreatedUtc { get; init; }
}

public sealed record FileFound(FileEntry Entry) : ScanEvent;

public sealed record IssueFound(ScanIssue Issue) : ScanEvent;

/// <summary>Progresso real da varredura: contagens, sem percentual estimado.</summary>
public readonly record struct ScanProgress(
    long Files,
    long Directories,
    long Bytes,
    long Issues,
    string? CurrentDirectory,
    TimeSpan Elapsed);

/// <summary>Pasta de sincronização em nuvem (tag de reparse de nuvem) que será listada, sem abrir arquivos.</summary>
public sealed record CloudDirectoryEntered(string Path) : ScanEvent;
