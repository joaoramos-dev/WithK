using System.ComponentModel;
using WithK.App.ViewModels;
using WithK.TestKit;

namespace WithK.App.Tests;

[Collection("ui")]
public class AnalysisViewModelTests(UiFixture ui)
{
    [Fact]
    public Task A_complete_analysis_publishes_and_saves_the_summary() => ui.Run(async () =>
    {
        var shell = new TestShell();

        await shell.Analysis.StartCommand.ExecuteAsync(null);

        Assert.False(shell.Analysis.IsRunning);
        Assert.True(shell.Analysis.ShowCompleted);
        Assert.False(shell.Analysis.HasMessage);
        Assert.NotNull(shell.Session.Report);
        Assert.Same(shell.Session.Summary, shell.Saved);
        Assert.Contains("15 arquivos examinados", shell.Analysis.Completed!.Headline, StringComparison.Ordinal);
        Assert.Contains(shell.Analysis.Completed.Gaps, g => g.StartsWith("1 local não pôde ser lido", StringComparison.Ordinal));
    });

    [Fact]
    public Task No_text_shows_a_percentage() => ui.Run(async () =>
    {
        var texts = new List<string>();
        var system = FakeSystem.Typical();
        for (var i = 0; i < 2000; i++)
            system.Add($@"{SyntheticSystem.Profile}\Downloads\d{i}.bin", 2_000_000 + (i / 2), content: 100 + (i / 2));
        var shell = new TestShell(system);
        void Collect(object? sender, PropertyChangedEventArgs e)
        {
            if (sender!.GetType().GetProperty(e.PropertyName!)?.GetValue(sender) is string text)
                texts.Add(text);
        }
        shell.Analysis.PropertyChanged += Collect;
        foreach (var step in shell.Analysis.Steps)
            step.PropertyChanged += Collect;

        await shell.Analysis.StartCommand.ExecuteAsync(null);

        Assert.NotEmpty(texts);
        Assert.DoesNotContain(texts, t => t.Contains('%', StringComparison.Ordinal));
    });

    [Fact]
    public Task Cancelling_keeps_the_previous_results() => ui.Run(async () =>
    {
        var shell = new TestShell();
        await shell.Analysis.StartCommand.ExecuteAsync(null);
        var previous = shell.Session.Report;
        using var reached = new ManualResetEventSlim();
        shell.System.OnFile = () =>
        {
            reached.Set();
            Thread.Sleep(20);
        };

        var second = shell.Analysis.StartCommand.ExecuteAsync(null);
        await UiFixture.Until(() => reached.IsSet);
        Assert.False(shell.Analysis.StartCommand.CanExecute(null));
        shell.Analysis.CancelCommand.Execute(null);
        Assert.Equal("Cancelando…", shell.Analysis.CancelText);
        await second;

        Assert.Same(previous, shell.Session.Report);
        Assert.Contains("resultados anteriores foram mantidos", shell.Analysis.Message, StringComparison.Ordinal);
        Assert.False(shell.Analysis.ShowCompleted);
        Assert.True(shell.Analysis.StartCommand.CanExecute(null));
    });

    [Fact]
    public Task A_failure_is_shown_and_a_new_analysis_can_start() => ui.Run(async () =>
    {
        var shell = new TestShell();
        shell.System.OnFile = () => throw new IOException("unidade removida");

        await shell.Analysis.StartCommand.ExecuteAsync(null);

        Assert.Contains("unidade removida", shell.Analysis.Message, StringComparison.Ordinal);
        Assert.Null(shell.Session.Report);
        shell.System.OnFile = null;
        await shell.Analysis.StartCommand.ExecuteAsync(null);
        Assert.NotNull(shell.Session.Report);
    });

    [Fact]
    public Task Failing_to_save_the_summary_does_not_lose_the_analysis() => ui.Run(async () =>
    {
        var shell = new TestShell { SaveFails = true };
        await shell.Analysis.StartCommand.ExecuteAsync(null);
        Assert.NotNull(shell.Session.Report);
        Assert.True(shell.Analysis.ShowCompleted);
    });

    [Fact]
    public Task Folders_can_be_added_removed_and_ignored() => ui.Run(async () =>
    {
        var shell = new TestShell { NextFolder = SyntheticSystem.Profile.ToUpperInvariant() };
        var vm = shell.Analysis;
        vm.AddRootCommand.Execute(null);
        Assert.Single(vm.Roots);

        shell.NextFolder = @"C:\Users";
        vm.AddExclusionCommand.Execute(null);
        Assert.Empty(vm.Exclusions);
        Assert.True(vm.HasMessage);

        shell.NextFolder = SyntheticSystem.Profile + @"\Videos";
        vm.AddExclusionCommand.Execute(null);
        Assert.Single(vm.Exclusions);
        await vm.StartCommand.ExecuteAsync(null);
        Assert.DoesNotContain(shell.Session.Report!.Items, i => i.Path.Contains("Videos", StringComparison.Ordinal));

        shell.NextFolder = null;
        vm.AddRootCommand.Execute(null);
        vm.RemoveRootCommand.Execute(vm.Roots[0]);
        Assert.Empty(vm.Roots);
        Assert.False(vm.StartCommand.CanExecute(null));
    });

    [Fact]
    public Task Steps_end_as_done() => ui.Run(async () =>
    {
        var shell = new TestShell();
        await shell.Analysis.StartCommand.ExecuteAsync(null);
        Assert.All(shell.Analysis.Steps.SkipLast(1), s => Assert.Equal(StepState.Done, s.State));
    });
}
