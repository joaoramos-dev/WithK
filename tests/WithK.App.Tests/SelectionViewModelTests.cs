using System.Diagnostics;
using WithK.App.ViewModels;
using WithK.Domain.Classification;
using WithK.Domain.Recommendations;
using WithK.TestKit;

namespace WithK.App.Tests;

public class SelectionViewModelTests
{
    private static async Task<TestShell> Analyzed()
    {
        var shell = new TestShell();
        await shell.Analysis.StartCommand.ExecuteAsync(null);
        shell.Results.ShowProtected = true;
        return shell;
    }

    private static ResultItemViewModel First(TestShell shell, Func<ResultItemViewModel, bool> match) => shell.Results.Items.First(match);

    [Fact]
    public async Task Nothing_is_marked_until_the_user_does_it_and_a_new_analysis_starts_over()
    {
        var shell = await Analyzed();
        Assert.False(shell.Selection.IsBarVisible);
        Assert.All(shell.Results.Items, i => Assert.False(i.IsMarked));

        var item = First(shell, i => i.CanMark);
        shell.Selection.ToggleCommand.Execute(item);
        Assert.True(item.IsMarked);
        Assert.True(shell.Selection.IsBarVisible);
        Assert.EndsWith(", marcado", item.AccessibleName, StringComparison.Ordinal);

        await shell.Analysis.StartCommand.ExecuteAsync(null);
        Assert.Equal(0, shell.Selection.Count);
        Assert.All(shell.Results.Items, i => Assert.False(i.IsMarked));
    }

    [Fact]
    public async Task Cancelling_a_later_analysis_keeps_items_and_marks()
    {
        var shell = await Analyzed();
        var item = First(shell, i => i.CanMark);
        shell.Selection.ToggleCommand.Execute(item);
        shell.System.OnFile = () => shell.Analysis.CancelCommand.Execute(null);
        await shell.Analysis.StartCommand.ExecuteAsync(null);
        Assert.True(item.IsMarked);
        Assert.Contains(item, shell.Results.Items);
        Assert.Equal([item], shell.Selection.Marked);
    }

    [Fact]
    public async Task Blocked_items_are_refused_with_a_reason()
    {
        var shell = await Analyzed();
        var blocked = shell.Results.Items.Where(i => i.IsBlocked).ToList();
        Assert.NotEmpty(blocked);
        foreach (var item in blocked)
        {
            Assert.False(item.CanMark);
            shell.Selection.ToggleCommand.Execute(item);
            Assert.False(item.IsMarked);
            Assert.True(shell.Selection.HasMessage);
            Assert.False(shell.Selection.HasMarks);
        }
    }

    [Fact]
    public async Task Last_copy_is_refused_and_the_checkbox_goes_back()
    {
        var shell = await Analyzed();
        var copies = First(shell, i => i.Copies.Count > 0).Copies;
        shell.Selection.ToggleCommand.Execute(copies[0]);
        var refreshed = false;
        copies[1].PropertyChanged += (_, e) => refreshed |= e.PropertyName == nameof(ResultItemViewModel.IsChecked);
        shell.Selection.ToggleCommand.Execute(copies[1]);
        Assert.Equal([copies[0]], shell.Selection.Marked);
        Assert.True(refreshed);
        Assert.Contains("uma cópia precisa ficar", shell.Selection.Message, StringComparison.Ordinal);

        shell.Selection.ToggleCommand.Execute(copies[0]);
        shell.Selection.ToggleCommand.Execute(copies[1]);
        Assert.Equal([copies[1]], shell.Selection.Marked);
        Assert.False(shell.Selection.HasMessage);
    }

    [Fact]
    public async Task Safe_group_marks_exactly_what_it_listed()
    {
        var shell = await Analyzed();
        shell.Results.OpenGroupsCommand.Execute(null);
        Assert.True(shell.Results.ShowGroups);
        Assert.Contains(shell.Selection.Groups, g => g.HasItems);
        var group = shell.Selection.Groups.First(g => g.HasItems);
        Assert.False(shell.Selection.HasMarks);

        shell.Selection.MarkGroupCommand.Execute(group);
        Assert.Equal(group.Items.ToHashSet(), shell.Selection.Marked.ToHashSet());
        Assert.False(group.CanMark);
        Assert.All(shell.Selection.Marked, i => Assert.True(i.Action >= RecommendedAction.Review));

        shell.Results.Selected = shell.Results.Items[0];
        Assert.False(shell.Results.ShowGroups);
        shell.Selection.ClearCommand.Execute(null);
        Assert.True(group.CanMark);
        Assert.False(shell.Selection.IsBarVisible);
    }

    [Fact]
    public async Task Filters_keep_the_marks_and_say_how_many_are_hidden()
    {
        var shell = await Analyzed();
        var results = shell.Results;
        var item = First(shell, i => i.CanMark && i.Item.Category == ItemCategory.Temporary);
        shell.Selection.ToggleCommand.Execute(item);
        Assert.Empty(results.HiddenMarksText);

        results.Search = "não existe";
        Assert.True(item.IsMarked);
        Assert.StartsWith("1 marcado está oculto", results.HiddenMarksText, StringComparison.Ordinal);

        results.ToggleOnlyMarkedCommand.Execute(null);
        Assert.Equal([item], results.Items);
        Assert.Empty(results.HiddenMarksText);

        // Desmarcar um de dois não some com a linha: dá para desfazer ali mesmo.
        results.ToggleOnlyMarkedCommand.Execute(null);
        shell.Selection.ToggleCommand.Execute(First(shell, i => i.CanMark && i != item && i.Item.DuplicateGroup is null));
        results.ToggleOnlyMarkedCommand.Execute(null);
        shell.Selection.ToggleCommand.Execute(item);
        Assert.Equal(2, results.Items.Count);
        shell.Selection.ToggleCommand.Execute(item);
        results.Search = "a";
        Assert.False(results.OnlyMarked);

        results.ToggleOnlyMarkedCommand.Execute(null);
        shell.Selection.ClearCommand.Execute(null);
        Assert.False(results.OnlyMarked);
        Assert.True(results.Items.Count > 1);
    }

    [Fact]
    [Trait("Category", "Timing")]
    public void Marking_is_immediate_with_fifty_thousand_items()
    {
        var report = SampleReport.WithItems(50_000);
        // A melhor de três medições: outro programa ocupando o computador atrasa uma, mas uma lentidão real atrasa todas.
        var worst = Enumerable.Range(0, 3).Select(_ => SlowestMark(report)).ToList();
        Assert.True(worst.Min() < 100, string.Join(", ", worst.Select(w => $"{w:0} ms")));
    }

    private static double SlowestMark(Application.Analysis.AnalysisReport report)
    {
        var shell = new TestShell();
        shell.Publish(report);
        var slowest = 0d;
        // O primeiro prepara os grupos de duplicados, e também conta.
        foreach (var item in shell.Results.Items.Where(i => i.CanMark).Take(20).ToList())
        {
            var watch = Stopwatch.StartNew();
            shell.Selection.ToggleCommand.Execute(item);
            slowest = Math.Max(slowest, watch.Elapsed.TotalMilliseconds);
        }
        Assert.Equal(20, shell.Selection.Count);
        return slowest;
    }
}
