using WithK.Application.Abstractions;
using WithK.Application.Cleanup;
using WithK.Application.Pipeline.Context;
using WithK.Domain.Cleanup;
using WithK.Domain.Files;
using WithK.Domain.Fingerprinting;

namespace WithK.TestKit;

/// <summary>Remoção sobre o computador fictício: os arquivos só mudam de nome em memória.</summary>
public sealed partial class FakeSystem : IFileHolder, IQuarantineStore, IOperationJournal, IDriveSpaceProvider
{
    private readonly SortedDictionary<string, (DateTimeOffset Started, List<OperationEntry> Entries, OperationStatus Status)> _operations = new(StringComparer.Ordinal);
    private int _locked;

    /// <summary>Chamado antes de cada movimento.</summary>
    public Action? OnMove { get; set; }

    public int Moves { get; private set; }

    public bool JournalFails { get; set; }

    public IReadOnlyCollection<string> Operations => _operations.Keys;

    public bool Exists(string path) => _byPath.ContainsKey(path);

    public RemovalPlanner CreatePlanner() => new(new ContextStage(this, this), this, this, this, this, this, Clock);

    public RemovalExecutor CreateExecutor() => new(new ContextStage(this, this), this, this, this, Clock);

    public QuarantineCatalog CreateCatalog() => new(this, this, this);

    public OperationRecovery CreateRecovery() => new(new ContextStage(this, this), this, this, this, this, CreateCatalog());

    public QuarantinePurger CreatePurger() => new(this, this, this, this, CreateCatalog(), this, Clock);

    public int Deletions { get; private set; }

    /// <summary>Chamado antes de cada exclusão.</summary>
    public Action? OnDelete { get; set; }

    public IReadOnlyList<DriveSpace> Drives { get; set; } = [new(@"C:\", "Sistema", 476L << 30, 38L << 30), new(@"E:\", null, 1863L << 30, 912L << 30)];

    IReadOnlyList<DriveSpace> IDriveSpaceProvider.FixedDrives() => Drives;

    public HoldResult Hold(string path, HoldMode mode) =>
        !_byPath.ContainsKey(path) ? HoldResult.Fail(RemovalRefusal.NotFound)
        : InUse.Contains(path) ? HoldResult.Fail(RemovalRefusal.InUse)
        : HoldResult.Ok(new FakeHeld(this, path));

    RemovalRefusal? IQuarantineStore.Check(string volumeRoot) => null;

    IQuarantineFolder IQuarantineStore.Create(string volumeRoot, string operationId) => new FakeFolder($@"{volumeRoot}.withk\quarantine\S-1\{operationId}");

    bool IQuarantineStore.PrepareReturn(string directory) => true;

    IReadOnlyList<QuarantinedFolder>? IQuarantineStore.List(string volumeRoot)
    {
        lock (_byPath)
            return [.. _byPath.Where(f => f.Key.StartsWith(volumeRoot + @".withk\quarantine\S-1\", StringComparison.OrdinalIgnoreCase))
            .GroupBy(f => Path.GetFileName(Path.GetDirectoryName(f.Key))!)
            .Select(g => new QuarantinedFolder(g.Key, g.ToDictionary(f => f.Key, f => f.Value.Entry.Length, StringComparer.OrdinalIgnoreCase)))];
    }

    IReadOnlyList<OperationEntry> IQuarantineStore.ReadManifest(string volumeRoot, string operationId) => [];

    bool IQuarantineStore.IsOwn(string path, string operationId) =>
        string.Equals(Path.GetDirectoryName(path), $@"{Path.GetPathRoot(path)}.withk\quarantine\S-1\{operationId}", StringComparison.OrdinalIgnoreCase);

    bool IQuarantineStore.IsReachable(string path) => true;

    void IQuarantineStore.RemoveIfEmpty(string volumeRoot, string operationId)
    {
    }

    IDisposable? IOperationJournal.TryLock() => Interlocked.Exchange(ref _locked, 1) == 0 ? new Release(() => _locked = 0) : null;

    IOperationLog IOperationJournal.Create(string id, DateTimeOffset startedUtc)
    {
        lock (_operations)
            _operations.Add(id, (startedUtc, [], OperationStatus.Running));
        return new FakeLog(this, id);
    }

    void IOperationJournal.Import(OperationRecord record)
    {
        using var log = ((IOperationJournal)this).Create(record.Id, record.StartedUtc);
        foreach (var entry in record.Entries)
            log.Write(entry);
        log.Write(record.Status);
    }

    IOperationLog IOperationJournal.Append(string id) => new FakeLog(this, id);

    IReadOnlyList<string> IOperationJournal.List()
    {
        lock (_operations)
            return [.. _operations.Keys.Reverse()];
    }

    public OperationRecord? Load(string id)
    {
        lock (_operations)
            return _operations.TryGetValue(id, out var o) ? new OperationRecord(id, o.Started, o.Status, OperationRecord.Latest(o.Entries)) : null;
    }

    private sealed class FakeHeld(FakeSystem system, string path) : IHeldFile
    {
        public string FinalPath => path;

        public FileStamp Stamp => FileStamp.Of(system._byPath[path].Entry);

        public FileIdentity Identity => system.Read(path).Identity!.Value;

        public FileAttributes Attributes => FileAttributes.Normal;

        public ContentHash ComputeHash(IProgress<long>? bytesRead, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            bytesRead?.Report(Stamp.Length);
            return FullHash(system._byPath[path].Content);
        }

        public RemovalRefusal? MoveTo(string destination)
        {
            system.Moves++;
            system.OnMove?.Invoke();
            if (system._byPath.ContainsKey(destination))
                return RemovalRefusal.DestinationExists;
            lock (system._byPath)
            {
                system._byPath.Remove(path, out var file);
                var moved = file.Entry with { Directory = Path.GetDirectoryName(destination)!, Name = Path.GetFileName(destination) };
                system._files[system._files.IndexOf(file.Entry)] = moved;
                system._byPath[destination] = file with { Entry = moved };
            }
            return null;
        }

        public RemovalRefusal? Delete()
        {
            system.Deletions++;
            system.OnDelete?.Invoke();
            lock (system._byPath)
            {
                system._byPath.Remove(path, out var file);
                system._files.Remove(file.Entry);
            }
            return null;
        }

        public void Dispose()
        {
        }
    }

    private sealed class FakeFolder(string directory) : IQuarantineFolder
    {
        public string PathFor(int number) => $@"{directory}\{number:D6}.withk";

        public void Record(OperationEntry entry)
        {
        }

        public void Dispose()
        {
        }
    }

    private sealed class FakeLog(FakeSystem system, string id) : IOperationLog
    {
        public void Write(OperationEntry entry)
        {
            if (system.JournalFails)
                throw new IOException("disco cheio");
            lock (system._operations)
                system._operations[id].Entries.Add(entry);
        }

        public void Write(OperationStatus status)
        {
            lock (system._operations)
                system._operations[id] = system._operations[id] with { Status = status };
        }

        public void Dispose()
        {
        }
    }

    private sealed class Release(Action action) : IDisposable
    {
        public void Dispose() => action();
    }
}
