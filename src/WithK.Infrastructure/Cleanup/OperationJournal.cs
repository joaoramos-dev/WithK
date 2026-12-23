using WithK.Application.Abstractions;
using WithK.Domain.Cleanup;

namespace WithK.Infrastructure.Cleanup;

/// <summary>Um arquivo de linhas JSON por operação, em <c>data\operations</c>, que só cresce.</summary>
public sealed class OperationJournal(IAppDataPaths paths) : IOperationJournal
{
    private const int Version = 1;
    private const string Extension = ".jsonl";

    private string Folder => Path.Join(paths.Data, "operations");

    public IDisposable? TryLock()
    {
        try
        {
            Directory.CreateDirectory(Folder);
            return new FileStream(Path.Join(Folder, "lock"), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    public IOperationLog Create(string id, DateTimeOffset startedUtc)
    {
        Directory.CreateDirectory(Folder);
        var path = PathOf(id);
        if (File.Exists(path))
            throw new IOException($"A operação {id} já existe.");
        var log = new Log(path);
        log.Write(new Line { Version = Version, StartedUtc = startedUtc });
        return log;
    }

    public void Import(OperationRecord record)
    {
        ArgumentNullException.ThrowIfNull(record);
        Directory.CreateDirectory(Folder);
        var temporary = PathOf(record.Id) + ".tmp";
        // Sobra de uma tentativa interrompida: recomeça do zero.
        File.WriteAllBytes(temporary, []);
        using (var log = new Log(temporary))
        {
            log.Write(new Line { Version = Version, StartedUtc = record.StartedUtc });
            foreach (var entry in record.Entries)
                log.Write(entry);
            log.Write(record.Status);
        }
        File.Move(temporary, PathOf(record.Id), overwrite: false);
    }

    public IOperationLog Append(string id) => new Log(PathOf(id));

    public IReadOnlyList<string> List()
    {
        try
        {
            return Directory.Exists(Folder)
                ? [.. Directory.EnumerateFiles(Folder, "*" + Extension).Select(f => Path.GetFileNameWithoutExtension(f)).OrderDescending(StringComparer.Ordinal)]
                : [];
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return [];
        }
    }

    public OperationRecord? Load(string id)
    {
        try
        {
            var lines = DurableLines.Read<Line>(PathOf(id)).ToList();
            if (lines.FirstOrDefault() is not { Version: Version, StartedUtc: { } started })
                return null;
            return new OperationRecord(
                id, started,
                lines.LastOrDefault(l => l.Status is not null)?.Status ?? OperationStatus.Running,
                OperationRecord.Latest(lines.Select(l => l.Entry).OfType<OperationEntry>().Where(e => e.IsSound)));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    private string PathOf(string id)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(id);
        if (!id.All(c => char.IsAsciiLetterOrDigit(c) || c == '-'))
            throw new ArgumentException("Identificador de operação inválido.", nameof(id));
        return Path.Join(Folder, id + Extension);
    }

    /// <summary>A primeira linha identifica a operação; as outras trazem uma entrada ou o fim.</summary>
    private sealed record Line
    {
        public int? Version { get; init; }

        public DateTimeOffset? StartedUtc { get; init; }

        public DateTimeOffset AtUtc { get; init; } = DateTimeOffset.UtcNow;

        public OperationEntry? Entry { get; init; }

        public OperationStatus? Status { get; init; }
    }

    private sealed class Log(string path) : IOperationLog
    {
        private readonly DurableLines _lines = new(path);

        public void Write(Line line) => _lines.Write(line);

        public void Write(OperationEntry entry) => Write(new Line { Entry = entry });

        public void Write(OperationStatus status) => Write(new Line { Status = status });

        public void Dispose() => _lines.Dispose();
    }
}
