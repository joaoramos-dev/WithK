using System.Diagnostics;
using WithK.Application.Abstractions;
using WithK.Application.Pipeline.Discovery;
using WithK.Application.Pipeline.Fingerprinting;
using WithK.Domain.Fingerprinting;
using WithK.Infrastructure.FileSystem;
using WithK.Infrastructure.Fingerprinting;
using WithK.TestKit;

namespace WithK.Infrastructure.Tests.Fingerprinting;

public class FingerprintIntegrationTests
{
    private const int Size = 200 * 1024; // acima do mínimo de 64 KB e de 2 × 64 KB (força hash parcial de verdade)

    private static async Task<(DiscoverySnapshot Snapshot, FingerprintResult Result)> Analyze(SandboxBuilder s, Action<DiscoverySnapshot>? between = null)
    {
        var snapshot = await new DiscoveryStage(new FileSystemScanner(), new FakeClock()).RunAsync(new ScanRequest([s.Root]));
        between?.Invoke(snapshot);
        var result = await new FingerprintStage(new FileIdentityReader(), new ContentHasher(), new VolumeInfoProvider()).RunAsync(snapshot);
        return (snapshot, result);
    }

    private static byte[] Pattern(int length, byte seed)
    {
        var data = new byte[length];
        for (var i = 0; i < length; i++)
            data[i] = (byte)(i * 31 + seed);
        return data;
    }

    [Fact]
    public async Task Identical_files_in_different_folders_are_duplicates()
    {
        using var s = new SandboxBuilder();
        var content = Pattern(Size, 1);
        s.FileWithBytes(@"a\foto.jpg", content);
        s.FileWithBytes(@"b\copia.jpg", content);
        s.FileWithBytes(@"c\outra.jpg", Pattern(Size, 2));

        var (_, r) = await Analyze(s);

        var g = Assert.Single(r.Duplicates);
        Assert.Equal(2, g.Copies.Count);
        Assert.Equal(Size, g.RecoverableBytes);
        Assert.Equal(Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(content)), g.Hash.Hex);
        Assert.Empty(r.Skips);
        Assert.Equal(0, r.LastAccessNotPreserved);
    }

    [Fact]
    public async Task Same_edges_with_different_middle_are_separated_by_sha256()
    {
        using var s = new SandboxBuilder();
        var a = Pattern(Size, 5);
        var b = (byte[])a.Clone();
        b[Size / 2] ^= 0xFF; // só o meio muda: hash parcial igual
        s.FileWithBytes("a.bin", a);
        s.FileWithBytes("b.bin", b);

        var (_, r) = await Analyze(s);

        Assert.Empty(r.Duplicates);
        Assert.Equal(2, r.FullHashes);
    }

    [Fact]
    public async Task Different_edges_never_reach_the_full_read()
    {
        using var s = new SandboxBuilder();
        s.FileWithBytes("a.bin", Pattern(4 * 1024 * 1024, 1));
        s.FileWithBytes("b.bin", Pattern(4 * 1024 * 1024, 2));

        var (_, r) = await Analyze(s);

        Assert.Empty(r.Duplicates);
        Assert.Equal(0, r.FullHashes);
        Assert.Equal(2L * 2 * ContentHasher.EdgeBytes, r.BytesRead);
    }

    [Fact]
    public async Task Hardlinks_are_not_duplicates()
    {
        using var s = new SandboxBuilder();
        var original = s.FileWithBytes(@"a\dados.bin", Pattern(Size, 3));
        s.Hardlink(@"b\link.bin", original);

        var (snapshot, r) = await Analyze(s);

        Assert.Single(snapshot.SizeGroups); // a varredura vê dois arquivos do mesmo tamanho
        Assert.Empty(r.Duplicates);
        var set = Assert.Single(r.Hardlinks);
        Assert.Equal(2, set.Paths.Count);
        Assert.Equal(2u, set.Identity.LinkCount);
        Assert.Equal(0, r.BytesRead);
    }

    [Fact]
    public async Task Hardlink_plus_real_copy_counts_two_physical_copies()
    {
        using var s = new SandboxBuilder();
        var content = Pattern(Size, 4);
        var original = s.FileWithBytes(@"a\dados.bin", content);
        s.Hardlink(@"b\link.bin", original);
        s.FileWithBytes(@"c\copia.bin", content);

        var (_, r) = await Analyze(s);

        var g = Assert.Single(r.Duplicates);
        Assert.Equal(2, g.Copies.Count);
        Assert.Equal(Size, g.RecoverableBytes);
        Assert.Single(r.Hardlinks);
    }

    [Fact]
    public async Task File_that_became_cloud_placeholder_is_never_read()
    {
        using var s = new SandboxBuilder();
        var content = Pattern(Size, 6);
        s.FileWithBytes("a.bin", content);
        var b = s.FileWithBytes("b.bin", content);

        var (_, r) = await Analyze(s, between: _ => File.SetAttributes(b, FileAttributes.Archive | FileAttributes.Offline));

        Assert.Empty(r.Duplicates);
        Assert.Contains(r.Skips, k => k.Entry.Name == "b.bin" && k.Reason == SkipReason.CloudPlaceholder);
        Assert.Equal(0, r.BytesRead); // sobrou uma cópia só: nada foi lido
    }

    [Fact]
    public async Task File_changed_after_scan_is_skipped()
    {
        using var s = new SandboxBuilder();
        var content = Pattern(Size, 7);
        s.FileWithBytes("a.bin", content);
        s.FileWithBytes("b.bin", content);
        var c = s.FileWithBytes("c.bin", content);

        var (_, r) = await Analyze(s, between: _ => File.AppendAllText(c, "x"));

        Assert.Equal(2, Assert.Single(r.Duplicates).Copies.Count);
        Assert.Contains(r.Skips, k => k.Entry.Name == "c.bin" && k.Reason == SkipReason.ChangedDuringRead);
    }

    [Fact]
    public async Task Locked_file_is_skipped_as_in_use()
    {
        using var s = new SandboxBuilder();
        var content = Pattern(Size, 8);
        s.FileWithBytes("a.bin", content);
        s.FileWithBytes("b.bin", content);
        var locked = s.FileWithBytes("c.bin", content);

        using var hold = new FileStream(locked, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
        var (_, r) = await Analyze(s);

        Assert.Equal(2, Assert.Single(r.Duplicates).Copies.Count);
        Assert.Contains(r.Skips, k => k.Entry.Name == "c.bin" && k.Reason == SkipReason.InUse);
    }

    [Fact]
    public async Task Fingerprinting_writes_nothing_and_keeps_last_access()
    {
        using var s = new SandboxBuilder();
        var content = Pattern(Size, 9);
        s.FileWithBytes(@"x\a.bin", content);
        s.FileWithBytes(@"y\b.bin", content);
        s.FileWithBytes("pequeno1.bin", Pattern(70 * 1024, 1));
        s.FileWithBytes("pequeno2.bin", Pattern(70 * 1024, 1));
        var before = await StableSnapshot(s);

        var (_, r) = await Analyze(s);

        Assert.Equal(2, r.Duplicates.Count);
        Assert.Equal(0, r.LastAccessNotPreserved);
        var after = s.Snapshot();
        var changed = before.Except(after).Concat(after.Except(before)).Select(l => l.Replace(s.Root, "<raiz>", StringComparison.OrdinalIgnoreCase));
        Assert.True(before.SequenceEqual(after), "Diferenças:\n" + string.Join('\n', changed));
    }

    [Fact]
    public async Task Cancellation_mid_file_is_fast_and_releases_handles()
    {
        var s = new SandboxBuilder();
        try
        {
            const long big = 768L * 1024 * 1024;
            foreach (var name in new[] { "a.bin", "b.bin" })
            {
                using var f = new FileStream(s.PathOf(name), FileMode.CreateNew);
                f.SetLength(big); // conteúdo zerado, criado sem escrever 768 MB
            }

            var snapshot = await new DiscoveryStage(new FileSystemScanner(), new FakeClock()).RunAsync(new ScanRequest([s.Root]));
            using var cts = new CancellationTokenSource();
            var stage = new FingerprintStage(new FileIdentityReader(), new ContentHasher(), new VolumeInfoProvider());
            var watch = new Stopwatch();
            var progress = new SyncProgress(p =>
            {
                if (p.Step == "Hash completo" && !cts.IsCancellationRequested)
                {
                    watch.Start();
                    cts.Cancel();
                }
            });
            var r = await stage.RunAsync(snapshot, progress, new FingerprintOptions { ProgressInterval = TimeSpan.Zero }, cts.Token);
            watch.Stop();

            Assert.Equal(FingerprintStatus.Cancelled, r.Status);
            Assert.True(watch.Elapsed < TimeSpan.FromSeconds(1), $"Cancelamento levou {watch.Elapsed}.");
        }
        finally
        {
            s.Dispose();
        }
        Assert.False(Directory.Exists(s.Root));
    }

    [Fact]
    public void Identity_reader_reports_missing_file()
    {
        using var s = new SandboxBuilder();
        var r = new FileIdentityReader().Read(s.PathOf("nao-existe.bin"));
        Assert.Null(r.Identity);
        Assert.Equal(SkipReason.NotFound, r.Failure);
    }

    [Fact]
    public void Identity_reader_does_not_follow_junctions()
    {
        using var outside = new SandboxBuilder();
        using var s = new SandboxBuilder();
        var link = s.Junction("j", outside.Root);

        // Junction é pasta: sem FILE_FLAG_BACKUP_SEMANTICS o Windows recusa abrir (AccessDenied).
        // Em qualquer caso, não há identidade e o destino nunca é aberto.
        var r = new FileIdentityReader().Read(link);
        Assert.Null(r.Identity);
        Assert.Contains(r.Failure, new SkipReason?[] { SkipReason.ReparsePoint, SkipReason.AccessDenied });
    }

    private static async Task<IReadOnlyList<string>> StableSnapshot(SandboxBuilder s)
    {
        var previous = s.Snapshot();
        for (var i = 0; i < 25; i++)
        {
            await Task.Delay(200);
            var current = s.Snapshot();
            if (previous.SequenceEqual(current))
                return current;
            previous = current;
        }
        throw new InvalidOperationException("A sandbox não estabilizou em 5 s.");
    }

    private sealed class SyncProgress(Action<FingerprintProgress> report) : IProgress<FingerprintProgress>
    {
        public void Report(FingerprintProgress value) => report(value);
    }
}
