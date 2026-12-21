using WithK.Application.Abstractions;
using WithK.Application.Analysis;
using WithK.Application.Pipeline.Classification;
using WithK.Application.Pipeline.Context;
using WithK.Application.Pipeline.Discovery;
using WithK.Application.Pipeline.Fingerprinting;
using WithK.Domain.Classification;
using WithK.Infrastructure.FileSystem;
using WithK.Infrastructure.Fingerprinting;
using WithK.Infrastructure.Windows;
using WithK.TestKit;

namespace WithK.Infrastructure.Tests.Analysis;

/// <summary>A análise inteira, com os leitores reais, sobre uma pasta de teste.</summary>
public class ReadOnlyAnalysisTests
{
    [Fact]
    public async Task A_full_analysis_changes_nothing_on_disk()
    {
        using var sandbox = new SandboxBuilder();
        sandbox.File(@"cópias\a.bin", 2_000_000);
        sandbox.File(@"cópias\b.bin", 2_000_000);
        sandbox.File(@"registros\servico.log", 50_000);
        sandbox.File(@"d'água, final\nota.txt", 10);
        sandbox.Bulk("muitos", 500);
        var before = await sandbox.StableSnapshotAsync();
        var fake = new FakeSystem();
        var volumes = new VolumeInfoProvider();
        var scanner = new FileSystemScanner();
        var runner = new AnalysisRunner(
            new ContextStage(fake, fake), new DiscoveryStage(scanner, fake.Clock),
            new FingerprintStage(new FileIdentityReader(), new ContentHasher(), volumes),
            new CacheMeasureStage(scanner), new ClassificationStage(volumes, new FileUsageProbe(), fake.Clock), fake.Clock);

        var report = await runner.RunAsync(new ScanRequest([sandbox.Root]));

        Assert.Equal(504, report.Summary.FileCount);
        Assert.Contains(report.Items, i => i.Category == ItemCategory.Duplicate);
        Assert.Equal(before, sandbox.Snapshot());
    }
}
