using System.IO.Enumeration;
using System.Runtime.CompilerServices;
using System.Security;
using System.Threading.Channels;
using WithK.Application.Abstractions;
using WithK.Domain.Files;
using WithK.Infrastructure.Windows;

namespace WithK.Infrastructure.FileSystem;

/// <summary>
/// Scanner somente leitura. Usa <see cref="FileSystemEnumerable{TResult}"/> (dados da listagem do diretório,
/// sem abrir arquivos) e uma fila própria de pastas processada por N workers, sem recursão do .NET,
/// para controlar links e erros pasta a pasta. A saída passa por um canal limitado: com consumidor lento,
/// o scanner espera em vez de acumular memória.
/// </summary>
public sealed class FileSystemScanner : IFileSystemScanner
{
    public const int DefaultChannelCapacity = 4096;
    private const int CancellationCheckInterval = 256;
    private const int SolidStateParallelism = 4;
    private const int DefaultParallelism = 2; // em disco com partes móveis, mais leituras ao mesmo tempo disputam a cabeça

    private static readonly EnumerationOptions ListingOptions = new()
    {
        RecurseSubdirectories = false,
        IgnoreInaccessible = false,
        AttributesToSkip = 0,
        ReturnSpecialDirectories = false,
        MatchType = MatchType.Simple,
    };

    private readonly int _capacity;

    public FileSystemScanner()
        : this(DefaultChannelCapacity)
    {
    }

    public FileSystemScanner(int channelCapacity)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(channelCapacity, 1);
        _capacity = channelCapacity;
    }

    public async IAsyncEnumerable<ScanEvent> ScanAsync(ScanRequest request, [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        NativeFile.EnsurePlaceholdersVisible();
        var output = Channel.CreateBounded<ScanEvent>(new BoundedChannelOptions(_capacity)
        {
            SingleReader = true,
            SingleWriter = false,
            FullMode = BoundedChannelFullMode.Wait,
        });

        using var stop = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        var producer = Task.Run(() => RunAsync(request, output.Writer, stop.Token), CancellationToken.None);
        try
        {
            await foreach (var ev in output.Reader.ReadAllAsync(cancellationToken).ConfigureAwait(false))
                yield return ev;
        }
        finally
        {
            // Encerramento antecipado (break, cancelamento ou erro): para os workers e espera todos
            // terminarem, para nenhum handle de diretório ficar aberto depois que o chamador sai.
            await stop.CancelAsync().ConfigureAwait(false);
            await producer.ConfigureAwait(false);
        }
    }

    /// <summary>Nunca lança: falhas inesperadas são entregues ao consumidor pelo canal de saída.</summary>
    private static async Task RunAsync(ScanRequest request, ChannelWriter<ScanEvent> output, CancellationToken ct)
    {
        try
        {
            var work = new WorkQueue();
            foreach (var root in request.Roots)
            {
                var issue = CheckRoot(root);
                if (issue is null)
                {
                    work.Enqueue(root);
                    if (IsReparsePoint(root)) // passou em CheckRoot: só pode ser pasta de nuvem
                        await output.WriteAsync(new CloudDirectoryEntered(root), ct).ConfigureAwait(false);
                }
                else
                    await output.WriteAsync(new IssueFound(issue), ct).ConfigureAwait(false);
            }

            if (work.IsIdle)
            {
                output.TryComplete();
                return;
            }

            var workers = new Task[request.MaxParallelism ?? ParallelismFor(request.Roots)];
            for (var i = 0; i < workers.Length; i++)
                workers[i] = Task.Run(() => WorkerAsync(work, request, output, ct), ct);
            await Task.WhenAll(workers).ConfigureAwait(false);
            output.TryComplete();
        }
        catch (OperationCanceledException)
        {
            output.TryComplete();
        }
#pragma warning disable CA1031 // Qualquer falha precisa chegar ao consumidor em vez de travar a varredura.
        catch (Exception ex)
#pragma warning restore CA1031
        {
            output.TryComplete(ex);
        }
    }

    private static int ParallelismFor(IReadOnlyList<string> roots) =>
        roots.Select(r => Path.GetPathRoot(r) ?? r).Distinct(StringComparer.OrdinalIgnoreCase).All(NativeFile.IsSolidState) ? SolidStateParallelism : DefaultParallelism;

    private static async Task WorkerAsync(WorkQueue work, ScanRequest request, ChannelWriter<ScanEvent> output, CancellationToken ct)
    {
        try
        {
            await foreach (var (dir, created) in work.Reader.ReadAllAsync(ct).ConfigureAwait(false))
            {
                try
                {
                    await ScanDirectoryAsync(dir, created, work, request, output, ct).ConfigureAwait(false);
                }
                finally
                {
                    work.Done();
                }
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            work.Fail(ex); // acorda os outros workers para a varredura não ficar presa
            throw;
        }
    }

    private static async Task ScanDirectoryAsync(string dir, DateTimeOffset? created, WorkQueue work, ScanRequest request, ChannelWriter<ScanEvent> output, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        await WriteAsync(output, new DirectoryEntered(dir) { CreatedUtc = created }, ct).ConfigureAwait(false);

        IEnumerator<RawEntry>? listing = null;
        try
        {
            ScanIssue? failure = null;
            try
            {
                listing = new FileSystemEnumerable<RawEntry>(dir, static (ref FileSystemEntry e) => RawEntry.From(ref e), ListingOptions)
                    .GetEnumerator();
            }
            catch (Exception ex) when (Classify(ex) is { } kind)
            {
                failure = new ScanIssue(dir, kind, ex.Message);
            }

            var count = 0;
            while (failure is null && listing is not null)
            {
                if (++count % CancellationCheckInterval == 0)
                    ct.ThrowIfCancellationRequested();

                RawEntry item;
                try
                {
                    if (!listing.MoveNext())
                        break;
                    item = listing.Current;
                }
                catch (Exception ex) when (Classify(ex) is { } kind)
                {
                    failure = new ScanIssue(dir, kind, ex.Message);
                    break;
                }

                await HandleAsync(dir, item, work, request, output, ct).ConfigureAwait(false);
            }

            if (failure is not null)
                await WriteAsync(output, new IssueFound(failure), ct).ConfigureAwait(false);
        }
        finally
        {
            listing?.Dispose();
        }
    }

    private static ValueTask HandleAsync(string dir, RawEntry item, WorkQueue work, ScanRequest request, ChannelWriter<ScanEvent> output, CancellationToken ct)
    {
        if (!item.IsDirectory)
        {
            var entry = new FileEntry(dir, item.Name, item.Length, item.CreatedUtc, item.LastWriteUtc, item.LastAccessUtc, item.Attributes);
            return WriteAsync(output, new FileFound(entry), ct);
        }

        var path = Path.Join(dir, item.Name);
        if (request.IsExcluded(path))
            return ValueTask.CompletedTask;
        if ((item.Attributes & FileAttributes.ReparsePoint) == 0)
        {
            work.Enqueue(path, item.CreatedUtc);
            return ValueTask.CompletedTask;
        }

        // Só pastas de sincronização em nuvem são listadas; junctions, symlinks e montagens nunca são seguidos.
        if (!IsCloudDirectory(path))
            return WriteAsync(output, new IssueFound(LinkIssue(path, item.Attributes)), ct);
        work.Enqueue(path, item.CreatedUtc);
        return WriteAsync(output, new CloudDirectoryEntered(path), ct);
    }

    private static ScanIssue? CheckRoot(string root)
    {
        FileAttributes attributes;
        try
        {
            attributes = File.GetAttributes(root);
        }
        catch (Exception ex) when (Classify(ex) is { } kind)
        {
            return new ScanIssue(root, kind, ex.Message);
        }

        if ((attributes & FileAttributes.Directory) == 0)
            return new ScanIssue(root, ScanIssueKind.IoError, "A raiz não é uma pasta.");
        if ((attributes & FileAttributes.ReparsePoint) != 0 && !IsCloudDirectory(root))
            return LinkIssue(root, attributes);
        return null;
    }

    private static bool IsReparsePoint(string path)
    {
        try
        {
            return (File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0;
        }
        catch (Exception ex) when (Classify(ex) is not null)
        {
            return false;
        }
    }

    /// <summary>A tag de reparse é lida pelo handle do próprio ponto de reparse: não segue o link nem dispara download.</summary>
    private static bool IsCloudDirectory(string path) => NativeFile.ReadDirectoryReparseTag(path) is { } tag && NativeFile.IsCloudTag(tag);

    private static ScanIssue LinkIssue(string path, FileAttributes attributes) =>
        CloudPlaceholderPolicy.IsPlaceholder(attributes)
            ? new ScanIssue(path, ScanIssueKind.CloudDirectoryNotEntered, "Pasta de sincronização em nuvem: não aberta para não disparar download.")
            : new ScanIssue(path, ScanIssueKind.LinkNotFollowed, "Junction, link simbólico ou ponto de montagem: não seguido.");

    private static ScanIssueKind? Classify(Exception ex) => ex switch
    {
        UnauthorizedAccessException or SecurityException => ScanIssueKind.AccessDenied,
        DirectoryNotFoundException or FileNotFoundException => ScanIssueKind.NotFound,
        PathTooLongException => ScanIssueKind.PathTooLong,
        IOException => ScanIssueKind.IoError,
        _ => null,
    };

    private static ValueTask WriteAsync(ChannelWriter<ScanEvent> output, ScanEvent ev, CancellationToken ct) =>
        output.TryWrite(ev) ? ValueTask.CompletedTask : output.WriteAsync(ev, ct);

    private readonly record struct RawEntry(
        string Name,
        bool IsDirectory,
        FileAttributes Attributes,
        long Length,
        DateTimeOffset CreatedUtc,
        DateTimeOffset LastWriteUtc,
        DateTimeOffset LastAccessUtc)
    {
        public static RawEntry From(ref FileSystemEntry e) =>
            new(e.FileName.ToString(), e.IsDirectory, e.Attributes, e.Length, e.CreationTimeUtc, e.LastWriteTimeUtc, e.LastAccessTimeUtc);
    }

    /// <summary>Fila de pastas pendentes; termina quando a última pasta em andamento acaba sem gerar novas.</summary>
    private sealed class WorkQueue
    {
        private readonly Channel<(string Path, DateTimeOffset? CreatedUtc)> _channel = Channel.CreateUnbounded<(string, DateTimeOffset?)>();
        private int _pending;

        public ChannelReader<(string Path, DateTimeOffset? CreatedUtc)> Reader => _channel.Reader;

        public bool IsIdle => Volatile.Read(ref _pending) == 0;

        public void Enqueue(string directory, DateTimeOffset? createdUtc = null)
        {
            Interlocked.Increment(ref _pending);
            _channel.Writer.TryWrite((directory, createdUtc));
        }

        public void Done()
        {
            if (Interlocked.Decrement(ref _pending) == 0)
                _channel.Writer.TryComplete();
        }

        public void Fail(Exception ex) => _channel.Writer.TryComplete(ex);
    }
}
