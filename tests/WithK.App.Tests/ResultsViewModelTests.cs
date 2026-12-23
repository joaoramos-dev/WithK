using System.Diagnostics;
using WithK.App.Services;
using WithK.App.ViewModels;
using WithK.Application.Analysis;
using WithK.Domain.Classification;
using WithK.Domain.Protection;
using WithK.Domain.Recommendations;
using WithK.Domain.Risk;
using WithK.TestKit;

namespace WithK.App.Tests;

public class ResultsViewModelTests
{
    private static async Task<TestShell> Analyzed()
    {
        var shell = new TestShell();
        shell.Publish(await shell.System.CreateRunner().RunAsync(new([SyntheticSystem.Profile])));
        return shell;
    }

    [Fact]
    public async Task Protected_items_are_hidden_until_asked_and_always_explained()
    {
        var results = (await Analyzed()).Results;
        Assert.DoesNotContain(results.Items, i => i.IsBlocked);

        results.ShowProtected = true;

        var blocked = results.Items.Where(i => i.IsBlocked).ToList();
        Assert.Contains(blocked, i => i.ConfidenceText == "Protegido" && i.ProtectionText.StartsWith("Protegido. ", StringComparison.Ordinal));
        Assert.Contains(blocked, i => i.ConfidenceText == "Em uso");
        Assert.All(blocked, i =>
        {
            Assert.NotEmpty(i.Reason);
            Assert.StartsWith("Nenhum", i.RecoverableText, StringComparison.Ordinal);
        });
    }

    [Fact]
    public async Task Every_item_has_a_reason()
    {
        var results = (await Analyzed()).Results;
        results.ShowProtected = true;
        Assert.All(results.Items, i => Assert.NotEmpty(i.Reason));
    }

    [Fact]
    public async Task Filters_search_and_total_work_together()
    {
        var shell = await Analyzed();
        var results = shell.Results;
        var all = results.Items.Count;

        results.ShowCategory(ItemCategory.Duplicate);
        Assert.All(results.Items, i => Assert.Equal(ItemCategory.Duplicate, i.Item.Category));
        Assert.Single(results.Categories, c => c.IsSelected);

        results.Search = "RELATÓRIO";
        Assert.NotEmpty(results.Items);
        results.Search = "não existe";
        Assert.True(results.IsEmpty);
        results.ClearFiltersCommand.Execute(null);
        Assert.Equal(all, results.Items.Count);

        results.Actions.Single(c => c.Value == RecommendedAction.Keep).IsSelected = true;
        Assert.Single(results.Actions, c => c.IsSelected);
        Assert.NotEmpty(results.Items);
        Assert.All(results.Items, i => Assert.Equal("Melhor manter", i.RecommendationText));
        Assert.StartsWith("0\u00A0B potencialmente recuperáveis, mais ", results.TotalText, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Sorting_toggles_direction()
    {
        var results = (await Analyzed()).Results;
        long[] Sizes() => [.. results.Items.Select(i => i.Item.Facts.SizeBytes)];
        // Sem nenhum clique, o que pode sair vem antes, do maior para o menor em cada recomendação.
        Assert.Equal(results.Items.OrderByDescending(i => i.Action).ThenByDescending(i => i.Item.Facts.SizeBytes), results.Items);
        Assert.Equal(RecommendedAction.CanGo, results.Items[0].Action);
        var first = results.Items;
        results.SortByCommand.Execute(ResultSort.Recommendation);
        Assert.Equal(results.Items.OrderBy(i => i.Action).ThenByDescending(i => i.Item.Facts.SizeBytes), results.Items);
        results.SortByCommand.Execute(ResultSort.Recommendation);
        Assert.Equal(first, results.Items);
        results.SortByCommand.Execute(ResultSort.Size);
        Assert.Equal(Sizes().OrderDescending(), Sizes());
        results.SortByCommand.Execute(ResultSort.Size);
        Assert.Equal(Sizes().Order(), Sizes());
        results.SortByCommand.Execute(ResultSort.Name);
        Assert.False(results.Descending);
        Assert.Equal(results.Items.OrderBy(i => i.Name, StringComparer.CurrentCultureIgnoreCase).Select(i => i.Name), results.Items.Select(i => i.Name));
        results.SortByCommand.Execute(ResultSort.Confidence);
        Assert.Equal(results.Items.Max(i => i.ConfidenceLevel), results.Items[0].ConfidenceLevel);
    }

    [Fact]
    public async Task Selection_survives_only_while_the_item_is_listed()
    {
        var results = (await Analyzed()).Results;
        var item = results.Items[^1];
        results.Selected = item;
        results.SortByCommand.Execute(ResultSort.Name);
        Assert.Same(item, results.Selected);
        results.Search = "não existe";
        Assert.Null(results.Selected);
    }

    [Fact]
    public async Task Duplicates_list_every_copy()
    {
        var results = (await Analyzed()).Results;
        results.ShowProtected = true;
        var copies = results.Items.Where(i => i.Item.DuplicateGroup is not null).ToList();
        Assert.Equal(2, copies.Count);
        Assert.Equal(copies, copies[0].Copies);
        Assert.Equal(copies, copies[1].Copies);
        Assert.Single(copies, c => c.IsSuggestedCopy);
    }

    [Fact]
    public async Task Revealing_a_missing_item_shows_a_message()
    {
        var shell = await Analyzed();
        shell.Results.Selected = shell.Results.Items[0];
        await shell.Results.RevealCommand.ExecuteAsync(shell.Results.Selected);
        Assert.Equal([shell.Results.Items[0].Path], shell.Revealed);
        Assert.False(shell.Results.HasMessage);

        shell.RevealWorks = false;
        await shell.Results.RevealCommand.ExecuteAsync(shell.Results.Selected);
        Assert.True(shell.Results.HasMessage);
        shell.Results.Selected = shell.Results.Items[1];
        Assert.False(shell.Results.HasMessage);
    }

    [Fact]
    public async Task Restored_summary_has_no_list()
    {
        var summary = (await Analyzed()).Session.Summary!;
        var shell = new TestShell();
        Assert.Equal("Nenhuma análise ainda", shell.Results.EmptyTitle);
        shell.Session.Restore(summary);
        Assert.False(shell.Results.HasReport);
        Assert.Equal("A lista não fica gravada", shell.Results.EmptyTitle);
        Assert.False(shell.Dashboard.HasPriorities);
        Assert.True(shell.Dashboard.HasSummary);
    }

    [Fact]
    public async Task Dashboard_separates_low_confidence_and_opens_the_filtered_list()
    {
        var shell = await Analyzed();
        var dashboard = shell.Dashboard;
        Assert.All(dashboard.Priorities, i => Assert.True(i.Action >= RecommendedAction.Review));
        Assert.Equal(dashboard.Priorities.OrderByDescending(i => i.Action).ThenByDescending(i => i.Item.RecoverableBytes), dashboard.Priorities);
        Assert.Equal("Pode sair", dashboard.Priorities[0].RecommendationText);
        Assert.True(dashboard.HasPriorities);
        Assert.Equal(shell.Session.Summary!.RecoverableBytes, dashboard.Categories.Sum(c => (long)c.Recoverable));

        PageKey? target = null;
        dashboard.NavigationRequested += (_, key) => target = key;
        dashboard.OpenCategoryCommand.Execute(dashboard.Categories[0]);
        Assert.Equal(PageKey.Results, target);
        Assert.All(shell.Results.Items, i => Assert.Equal(dashboard.Categories[0].Category, i.Item.Category));

        dashboard.OpenItemCommand.Execute(dashboard.Priorities[^1]);
        Assert.Same(dashboard.Priorities[^1].Item, shell.Results.Selected!.Item);

        await dashboard.LoadDrivesAsync();
        Assert.Equal(["Sistema (C:)", "E:"], dashboard.DriveList.Select(d => d.Name));
    }

    [Fact]
    [Trait("Category", "Timing")]
    public void Ten_thousand_items_filter_and_sort_within_100_ms()
    {
        var shell = new TestShell();
        shell.Publish(SampleReport.WithItems(10_000));
        var worst = TimeSpan.Zero;
        void Measure(Action action)
        {
            action(); // descarta a compilação do primeiro uso
            // A melhor de três: uma medição só também mede os outros programas da máquina.
            var best = Enumerable.Range(0, 3).Min(_ =>
            {
                var watch = Stopwatch.StartNew();
                action();
                return watch.Elapsed.Ticks;
            });
            worst = TimeSpan.FromTicks(Math.Max(worst.Ticks, best));
        }

        foreach (var sort in Enum.GetValues<ResultSort>())
            Measure(() => shell.Results.SortByCommand.Execute(sort));
        Measure(() => shell.Results.Search = shell.Results.Search.Length == 0 ? "arquivo 9" : "");
        Measure(() => shell.Results.ShowProtected = !shell.Results.ShowProtected);

        Assert.True(worst < TimeSpan.FromMilliseconds(100), $"{worst.TotalMilliseconds:0} ms");
    }
}

internal static class SampleReport
{
    public static AnalysisReport WithItems(int count)
    {
        var now = FakeClock.DefaultStart;
        var items = Enumerable.Range(0, count).Select(i => ClassifiedItem.Create(
            new ItemFacts
            {
                Path = $@"C:\Users\u\Downloads\grupo {i % 100}\arquivo {i * 7919 % count}.log",
                Kind = ItemKind.File,
                Verdict = i % 20 == 0
                    ? ProtectionVerdict.Protect(ProtectionRules.SensitiveType, "Tipo sensível.")
                    : ProtectionVerdict.Allow(ProtectionRules.Default, "Nenhuma regra."),
                SizeBytes = (count - i) * 1_000_000L,
                ActivityUtc = now.AddDays(-500),
                Usage = FileUsage.Free,
            },
            ClassificationThresholds.Default,
            now)).Select(i => i.Confidence is null ? i : i with { OwnBytes = i.Facts.SizeBytes, RecoverableBytes = i.Facts.SizeBytes }).ToList();
        var summary = new AnalysisSummary(now, TimeSpan.FromSeconds(9), [@"C:\"], count, items.Sum(i => i.Facts.SizeBytes), 0, 0, 0, 0, []);
        return new AnalysisReport(summary, items, new AnalysisGaps(0, 0, 0, 0, 0, 0, [], []));
    }
}
