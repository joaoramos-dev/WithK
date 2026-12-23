using WithK.Application.Abstractions;
using WithK.Application.Analysis;
using WithK.Domain.Classification;
using WithK.Domain.Risk;
using WithK.TestKit;

namespace WithK.Application.Tests.Analysis;

public class AnalysisRunnerTests
{
    private static readonly ScanRequest Profile = new([SyntheticSystem.Profile]);

    [Fact]
    public async Task Steps_run_in_order_and_counters_never_go_back()
    {
        var seen = new List<AnalysisProgress>();

        await FakeSystem.Typical().CreateRunner().RunAsync(Profile, new SyncProgress<AnalysisProgress>(seen.Add));

        Assert.Equal(Enum.GetValues<AnalysisStep>(), seen.Select(p => p.Step).Distinct());
        foreach (var (before, after) in seen.Zip(seen.Skip(1)))
        {
            Assert.True(after.Step >= before.Step && after.Files >= before.Files && after.Bytes >= before.Bytes);
            Assert.True(after.Step != before.Step || after.Done >= before.Done);
        }
    }

    [Fact]
    public async Task Quarantined_files_are_never_analyzed()
    {
        var system = new FakeSystem().Add(@"C:\dados\a.log", 5_000_000, content: 7).Add(@"C:\.withk\quarantine\S-1\op\000001.withk", 5_000_000, content: 7);
        var report = await system.CreateRunner().RunAsync(new ScanRequest([@"C:\"]));
        Assert.Equal(1, report.Summary.FileCount);
        Assert.DoesNotContain(report.Items, i => i.Category == ItemCategory.Duplicate);
    }

    /// <summary>
    /// Cópias em cache ou em pasta temporária já estão no item da pasta: ler o conteúdo delas não muda nenhuma sugestão.
    /// </summary>
    [Fact]
    public async Task Copies_in_caches_are_not_read_and_the_suggestions_stay_complete()
    {
        const long Size = 3_000_000;
        const string Docs = SyntheticSystem.Profile + @"\Documents";
        var system = new FakeSystem()
            .Add(SyntheticSystem.Temp + @"\p1\a.bin", Size, content: 1).Add(SyntheticSystem.Temp + @"\p2\a.bin", Size, content: 1)
            .Add(SyntheticSystem.Roaming + @"\App\Cache\a", Size, content: 1);
        var report = await system.CreateRunner().RunAsync(Profile);
        Assert.Equal(0, system.HashCount);
        Assert.Equal(3 * Size, report.Items.Sum(i => i.RecoverableBytes));
        Assert.DoesNotContain(report.Items, i => i.Category == ItemCategory.Duplicate);

        // Uma cópia fora: continua sem par confiável. Duas: são comparadas entre si, sem a do cache.
        system.Add(Docs + @"\a.bin", Size, content: 1);
        await system.CreateRunner().RunAsync(Profile);
        Assert.Equal(0, system.HashCount);
        system.Add(Docs + @"\b.bin", Size, content: 1);
        report = await system.CreateRunner().RunAsync(Profile);
        Assert.Equal([Docs + @"\a.bin", Docs + @"\b.bin"], report.Items.Where(i => i.Facts.IsDuplicate).Select(i => i.Path).Order());
        Assert.InRange(system.HashCount, 2, 4);
    }

    [Fact]
    public async Task Large_protected_places_are_explained_without_counting_anything_twice()
    {
        const long GB = 1L << 30;
        var system = new FakeSystem()
            .Add(@"C:\hiberfil.sys", 7 * GB)
            .Add(SyntheticSystem.Local + @"\Docker\wsl\disk\data.vhdx", 5 * GB)
            .Add(SyntheticSystem.Local + @"\npm-cache\_npx\0a\index.js", 2 * GB)
            .Add(SyntheticSystem.Local + @"\npm-cache\outro\a", GB)
            .Add(SyntheticSystem.Roaming + @"\App\Cache\a", 3 * GB)
            .Add(SyntheticSystem.Roaming + @"\App\dados\a.db", GB)
            .Add(SyntheticSystem.Local + @"\Pequeno\a", GB / 4)
            .Add(SyntheticSystem.Temp + @"\pasta\a", 4 * GB, ageDays: 1)
            .Add(@"C:\Program Files\Jogo\a.pak", 6 * GB);
        var report = await system.CreateRunner().RunAsync(new ScanRequest([@"C:\"]));

        Assert.Equal(
            [("Hibernação", 7 * GB), ("Jogo", 6 * GB), ("Docker", 5 * GB), ("Ferramentas do npx", 2 * GB), ("npm-cache", GB), ("App", GB)],
            report.Held.Select(h => (h.Name, h.Bytes)));
        Assert.All(report.Held, h => Assert.True(h.Reason.Length > 0 && h.Advice.Length > 0));
        // Só informa: nenhum destes locais vira item que possa ser marcado.
        Assert.DoesNotContain(report.Items, i => i.IsSelectable && report.Held.Any(h => h.Path == i.Path));
    }

    [Fact]
    public async Task Summary_matches_the_items_and_never_counts_low_as_recoverable()
    {
        var report = await FakeSystem.Typical().CreateRunner().RunAsync(Profile);

        long Sum(Confidence c) => report.Items.Where(i => i.Confidence == c).Sum(i => i.RecoverableBytes);
        var s = report.Summary;
        Assert.Equal((Sum(Confidence.High), Sum(Confidence.Moderate), Sum(Confidence.Low)), (s.HighBytes, s.ModerateBytes, s.LowBytes));
        Assert.True(s is { HighBytes: > 0, ModerateBytes: > 0, LowBytes: > 0 }, s.ToString());
        Assert.Equal(s.HighBytes + s.ModerateBytes, s.RecoverableBytes);
        Assert.Equal(s.RecoverableBytes, s.Categories.Sum(c => c.RecoverableBytes));
        Assert.Equal(s.LowBytes, s.Categories.Sum(c => c.ReviewBytes));
        Assert.Equal(report.Items.Count(i => i.Confidence is null), s.ProtectedItems);
        Assert.True(s.ProtectedItems > 0);
        Assert.Equal(15, s.FileCount);
        Assert.Contains(report.Items, i => i.Category == ItemCategory.Duplicate && i.DuplicateGroup is not null);
        Assert.Equal(1, report.Gaps.Unread);
        Assert.Single(report.Gaps.Samples);
    }

    [Theory]
    [InlineData(AnalysisStep.SystemContext)]
    [InlineData(AnalysisStep.Scan)]
    [InlineData(AnalysisStep.Duplicates)]
    [InlineData(AnalysisStep.Protection)]
    [InlineData(AnalysisStep.Caches)]
    [InlineData(AnalysisStep.Classification)]
    public async Task Cancelling_in_any_step_throws_and_allows_a_new_run(AnalysisStep step)
    {
        using var cancellation = new CancellationTokenSource();
        var runner = FakeSystem.Typical().CreateRunner();
        var progress = new SyncProgress<AnalysisProgress>(p =>
        {
            if (p.Step == step)
                cancellation.Cancel();
        });

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => runner.RunAsync(Profile, progress, cancellation.Token));

        Assert.NotEmpty((await runner.RunAsync(Profile)).Items);
    }

    [Fact]
    public async Task Only_one_run_at_a_time()
    {
        var release = new TaskCompletionSource();
        var system = FakeSystem.Typical();
        system.OnFile = () => release.Task.Wait(TimeSpan.FromSeconds(30));
        var runner = system.CreateRunner();

        var first = runner.RunAsync(Profile);
        await Assert.ThrowsAsync<InvalidOperationException>(() => runner.RunAsync(Profile));
        release.SetResult();

        await first;
    }

    [Fact]
    public async Task Groups_with_only_protected_files_are_not_read()
    {
        var system = new FakeSystem()
            .Add(@"C:\Windows\a.log", 5_000_000, content: 1)
            .Add(@"C:\Windows\b.log", 5_000_000, content: 1);

        await system.CreateRunner().RunAsync(new ScanRequest([@"C:\"]));

        Assert.Equal(0, system.HashCount);
    }
}
