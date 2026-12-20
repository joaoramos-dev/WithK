using WithK.Application.Abstractions;
using WithK.Application.Pipeline.Discovery;
using WithK.Application.Pipeline.Fingerprinting;
using WithK.Domain.Files;
using WithK.Domain.Fingerprinting;
using WithK.TestKit;

namespace WithK.Application.Tests.Fingerprinting;

public class FingerprintStageTests
{
    private const long Size = 1_000_000;
    private static readonly DateTimeOffset T = FakeClock.DefaultStart;

    /// <summary>Disco falso: cada caminho tem file ID, conteúdo "parcial" e "completo", e opcionalmente uma falha.</summary>
    private sealed class FakeDisk : IFileIdentityReader, IContentHasher, IVolumeInfoProvider
    {
        public Dictionary<string, (ulong FileId, ulong Partial, char Full)> Files { get; } = new(StringComparer.OrdinalIgnoreCase);

        public Dictionary<string, SkipReason> IdentityFailures { get; } = new(StringComparer.OrdinalIgnoreCase);

        public Dictionary<string, SkipReason> HashFailures { get; } = new(StringComparer.OrdinalIgnoreCase);

        public Dictionary<string, long> LengthOverride { get; } = new(StringComparer.OrdinalIgnoreCase);

        public HashSet<string> NetworkRoots { get; } = new(StringComparer.OrdinalIgnoreCase);

        public List<(string Path, HashMode Mode)> HashCalls { get; } = [];

        public Func<CancellationToken, Task>? OnHash { get; init; }

        public IdentityResult Read(string path)
        {
            if (IdentityFailures.TryGetValue(path, out var f))
                return IdentityResult.Fail(f);
            var file = Files[path];
            var length = LengthOverride.TryGetValue(path, out var l) ? l : Size;
            return IdentityResult.Ok(new FileIdentity(1, file.FileId, 1, length, T));
        }

        public async Task<HashResult> HashAsync(string path, FileIdentity expected, HashMode mode, CancellationToken cancellationToken = default)
        {
            lock (HashCalls)
                HashCalls.Add((path, mode));
            if (OnHash is not null)
                await OnHash(cancellationToken);
            if (HashFailures.TryGetValue(path, out var f))
                return HashResult.Fail(f);
            var file = Files[path];
            return mode == HashMode.Partial
                ? new HashResult(file.Partial, null, null, null, 128 * 1024, true)
                : new HashResult(null, new ContentHash(new string(file.Full, 64)), null, null, Size, true);
        }

        public VolumeInfo Describe(string path) =>
            new(path, NetworkRoots.Contains(path) ? VolumeKind.Network : VolumeKind.Fixed, "NTFS", LastAccessTracking.Enabled);

        public FileEntry Add(string path, ulong fileId, ulong partial, char full)
        {
            Files[path] = (fileId, partial, full);
            return new FileEntry(Path.GetDirectoryName(path)!, Path.GetFileName(path), Size, T, T, T, FileAttributes.Normal);
        }
    }

    private static DiscoverySnapshot Snapshot(params FileEntry[] files) =>
        new([@"C:\r"], DiscoveryStatus.Completed, T, TimeSpan.Zero, files.Length, 1, files.Length * Size, 0, 0, 0, 0,
            new Dictionary<string, DirectoryTotal>(), [], [new SizeGroup(Size, files)], [], 0);

    private static Task<FingerprintResult> Run(FakeDisk disk, DiscoverySnapshot snapshot, FingerprintOptions? options = null, CancellationToken ct = default) =>
        new FingerprintStage(disk, disk, disk).RunAsync(snapshot, null, options, ct);

    [Fact]
    public async Task Identical_files_form_one_group()
    {
        var disk = new FakeDisk();
        var s = Snapshot(disk.Add(@"C:\r\a", 1, 10, 'a'), disk.Add(@"C:\r\b", 2, 10, 'a'), disk.Add(@"D:\c", 3, 10, 'a'));

        var r = await Run(disk, s);

        var g = Assert.Single(r.Duplicates);
        Assert.Equal(3, g.Copies.Count);
        Assert.Equal(2 * Size, g.RecoverableBytes);
        Assert.Equal(2 * Size, r.RecoverableBytes);
        Assert.Equal(FingerprintStatus.Completed, r.Status);
        Assert.Empty(r.Skips);
    }

    [Fact]
    public async Task Hardlinks_are_one_physical_copy_and_never_recoverable()
    {
        var disk = new FakeDisk();
        var s = Snapshot(disk.Add(@"C:\r\a", 1, 10, 'a'), disk.Add(@"C:\r\a-link", 1, 10, 'a'));

        var r = await Run(disk, s);

        Assert.Empty(r.Duplicates);
        var set = Assert.Single(r.Hardlinks);
        Assert.Equal(2, set.Paths.Count);
        Assert.Empty(disk.HashCalls); // uma única cópia física: nada a ler
    }

    [Fact]
    public async Task Hardlink_plus_independent_copy_is_a_group_of_two_copies()
    {
        var disk = new FakeDisk();
        var s = Snapshot(disk.Add(@"C:\r\a", 1, 10, 'a'), disk.Add(@"C:\r\a-link", 1, 10, 'a'), disk.Add(@"C:\r\b", 2, 10, 'a'));

        var r = await Run(disk, s);

        var g = Assert.Single(r.Duplicates);
        Assert.Equal(2, g.Copies.Count);
        Assert.Equal(Size, g.RecoverableBytes);
        Assert.Single(r.Hardlinks);
        Assert.Equal(2, disk.HashCalls.Count(c => c.Mode == HashMode.Partial)); // um caminho por cópia
    }

    [Fact]
    public async Task Distinct_partial_hashes_skip_the_full_read()
    {
        var disk = new FakeDisk();
        var s = Snapshot(disk.Add(@"C:\r\a", 1, 10, 'a'), disk.Add(@"C:\r\b", 2, 20, 'b'));

        var r = await Run(disk, s);

        Assert.Empty(r.Duplicates);
        Assert.DoesNotContain(disk.HashCalls, c => c.Mode == HashMode.Full);
        Assert.Equal(0, r.FullHashes);
        Assert.Equal(2, r.PartialHashes);
    }

    [Fact]
    public async Task Same_partial_but_different_content_is_not_a_duplicate()
    {
        var disk = new FakeDisk();
        var s = Snapshot(disk.Add(@"C:\r\a", 1, 10, 'a'), disk.Add(@"C:\r\b", 2, 10, 'b'), disk.Add(@"C:\r\c", 3, 10, 'a'));

        var r = await Run(disk, s);

        var g = Assert.Single(r.Duplicates);
        Assert.Equal(["a", "c"], g.Copies.Select(c => c.Paths[0].Name).Order());
    }

    [Fact]
    public async Task Failures_become_skips_and_the_rest_continues()
    {
        var disk = new FakeDisk();
        var s = Snapshot(
            disk.Add(@"C:\r\a", 1, 10, 'a'), disk.Add(@"C:\r\b", 2, 10, 'a'),
            disk.Add(@"C:\r\negado", 3, 10, 'a'), disk.Add(@"C:\r\em-uso", 4, 10, 'a'), disk.Add(@"C:\r\mudou", 5, 10, 'a'));
        disk.IdentityFailures[@"C:\r\negado"] = SkipReason.AccessDenied;
        disk.HashFailures[@"C:\r\em-uso"] = SkipReason.InUse;
        disk.LengthOverride[@"C:\r\mudou"] = Size + 1;

        var r = await Run(disk, s);

        Assert.Equal(2, Assert.Single(r.Duplicates).Copies.Count);
        Assert.Contains(r.Skips, k => k.Entry.Name == "negado" && k.Reason == SkipReason.AccessDenied);
        Assert.Contains(r.Skips, k => k.Entry.Name == "em-uso" && k.Reason == SkipReason.InUse);
        Assert.Contains(r.Skips, k => k.Entry.Name == "mudou" && k.Reason == SkipReason.ChangedDuringRead);
    }

    [Fact]
    public async Task Network_volumes_are_unverified_by_default()
    {
        var disk = new FakeDisk();
        disk.NetworkRoots.Add(@"\\srv\share");
        var s = Snapshot(disk.Add(@"\\srv\share\a", 1, 10, 'a'), disk.Add(@"\\srv\share\b", 2, 10, 'a'));

        var r = await Run(disk, s);

        Assert.Empty(r.Duplicates);
        Assert.Equal(2, Assert.Single(r.Unverified).Files.Count);
        Assert.Empty(disk.HashCalls);

        var opted = await Run(disk, s, new FingerprintOptions { HashRemovableAndNetwork = true });
        Assert.Single(opted.Duplicates);
    }

    [Fact]
    public async Task Cancellation_returns_partial_result()
    {
        using var cts = new CancellationTokenSource();
        var disk = new FakeDisk
        {
            OnHash = async ct =>
            {
                await cts.CancelAsync();
                ct.ThrowIfCancellationRequested();
            },
        };
        var s = Snapshot(disk.Add(@"C:\r\a", 1, 10, 'a'), disk.Add(@"C:\r\b", 2, 10, 'a'));

        var r = await Run(disk, s, ct: cts.Token);

        Assert.Equal(FingerprintStatus.Cancelled, r.Status);
        Assert.Empty(r.Duplicates);
    }
}
