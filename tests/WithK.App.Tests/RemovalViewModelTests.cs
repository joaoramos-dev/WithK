using WithK.App.Design;
using WithK.App.Services;
using WithK.App.ViewModels;
using WithK.Application.Abstractions;
using WithK.Domain.Cleanup;
using WithK.Domain.Files;
using WithK.Domain.Protection;
using WithK.Domain.Risk;
using WithK.TestKit;

namespace WithK.App.Tests;

public class RemovalViewModelTests
{
    private const string Render = SyntheticSystem.Temp + @"\render_0042.tmp";

    /// <summary>Análise feita, um temporário e uma cópia marcados, na revisão.</summary>
    private static async Task<TestShell> Review(params string[] also)
    {
        var shell = new TestShell();
        await shell.Analysis.StartCommand.ExecuteAsync(null);
        foreach (var path in (string[])[Render, .. also])
            shell.Selection.ToggleCommand.Execute(shell.Session.Items.Single(i => i.Path == path));
        await shell.Results.ReviewCommand.ExecuteAsync(null);
        return shell;
    }

    [Fact]
    public async Task Nothing_moves_before_the_confirmation()
    {
        var shell = await Review();
        Assert.Equal(RemovalStage.Review, shell.Removal.Stage);
        Assert.Equal("Mover 1 item para a quarentena", shell.Removal.ConfirmText);
        Assert.Contains(@"C:\.withk", shell.Removal.Notice, StringComparison.Ordinal);
        Assert.Contains("não libera espaço", shell.Removal.Notice, StringComparison.Ordinal);
        Assert.Equal(0, shell.System.Moves);
        Assert.Empty(shell.System.Operations);
        Assert.True(shell.Session.Items.Single(i => i.Path == Render).IsMarked);
    }

    [Fact]
    public async Task Confirming_moves_updates_the_list_and_can_be_undone()
    {
        var shell = await Review();
        var before = shell.Session.Summary!.RecoverableBytes;
        await shell.Removal.ConfirmCommand.ExecuteAsync(null);
        Assert.Equal((RemovalStage.Result, "Operação concluída"), (shell.Removal.Stage, shell.Removal.Heading));
        Assert.False(shell.System.Exists(Render));
        Assert.DoesNotContain(shell.Session.Items, i => i.Path == Render);
        Assert.Equal(before - (212L * 1024 * 1024), shell.Session.Summary!.RecoverableBytes);
        Assert.Equal(shell.Session.Summary, shell.Saved);
        Assert.False(shell.Selection.HasMarks);
        Assert.False(shell.Removal.ConfirmCommand.CanExecute(null));

        await shell.History.LoadAsync();
        Assert.Equal(Render, Assert.Single(shell.Quarantine.Items).Path);
        await shell.Removal.UndoCommand.ExecuteAsync(null);
        Assert.Equal("Operação desfeita", shell.Removal.Heading);
        Assert.True(shell.System.Exists(Render));
        Assert.Contains("nova análise", shell.Removal.Message, StringComparison.Ordinal);
        Assert.False(shell.Removal.UndoCommand.CanExecute(null));
        await shell.History.LoadAsync();
        Assert.True(shell.Quarantine.IsEmpty);
        Assert.False(Assert.Single(shell.History.Operations).Record.CanRestore);
    }

    [Fact]
    public async Task Shortcut_only_opens_the_same_review_with_this_operation()
    {
        var shell = await Review();
        Assert.False(shell.Removal.ReviewPurgeCommand.CanExecute(null));
        await shell.Removal.ConfirmCommand.ExecuteAsync(null);
        // Uma segunda operação: a primeira não pode entrar na revisão dela.
        var other = shell.Session.Items.First(i => i.Action == Domain.Recommendations.RecommendedAction.Review && i.CanMark);
        shell.Selection.ToggleCommand.Execute(other);
        await shell.Results.ReviewCommand.ExecuteAsync(null);
        await shell.Removal.ConfirmCommand.ExecuteAsync(null);

        var opened = new List<PageKey>();
        shell.Removal.NavigationRequested += (_, key) => opened.Add(key);
        await shell.Removal.ReviewPurgeCommand.ExecuteAsync(null);
        Assert.Empty(opened); // saiu da página enquanto a quarentena era conferida
        shell.Removal.IsCurrent = true;
        await shell.Removal.ReviewPurgeCommand.ExecuteAsync(null);

        Assert.Equal([PageKey.Purge], opened);
        Assert.Equal((PurgeStage.Review, "Excluir 1 item para sempre"), (shell.Purge.Stage, shell.Purge.ConfirmText));
        Assert.Equal(other.Path, Assert.Single(shell.Purge.Rows, r => !r.IsHeader).Path);
        Assert.False(shell.Purge.ConfirmCommand.CanExecute(null));
        Assert.Equal(0, shell.System.Deletions);

        await shell.Removal.UndoCommand.ExecuteAsync(null);
        Assert.False(shell.Removal.ReviewPurgeCommand.CanExecute(null));
    }

    [Fact]
    public async Task Low_confidence_needs_its_own_confirmation()
    {
        var probe = new TestShell();
        await probe.Analysis.StartCommand.ExecuteAsync(null);
        var low = probe.Session.Items.First(i => i.CanMark && i.Confidence == Confidence.Low && i.Item.DuplicateGroup is null).Path;
        var shell = await Review(low);
        Assert.True(shell.Removal.NeedsLowConfidence);
        Assert.False(shell.Removal.ConfirmCommand.CanExecute(null));
        await shell.Removal.ConfirmCommand.ExecuteAsync(null); // nem forçando o comando
        Assert.Equal(0, shell.System.Moves);
        shell.Removal.IsLowConfidenceAccepted = true;
        Assert.True(shell.Removal.ConfirmCommand.CanExecute(null));
        // Uma nova revisão pede a confirmação de novo.
        await shell.Removal.ReviewAsync();
        Assert.False(shell.Removal.IsLowConfidenceAccepted);
    }

    [Fact]
    public async Task Old_review_is_checked_again_instead_of_confirmed()
    {
        var shell = await Review();
        shell.System.Clock.Advance(RemovalPlan.Validity);
        await shell.Removal.ConfirmCommand.ExecuteAsync(null);
        Assert.Equal((0, RemovalStage.Review), (shell.System.Moves, shell.Removal.Stage));
        Assert.Contains("10 minutos", shell.Removal.Message, StringComparison.Ordinal);
        await shell.Removal.ConfirmCommand.ExecuteAsync(null);
        Assert.Equal(1, shell.System.Moves);
    }

    [Fact]
    public async Task Refused_items_show_the_reason_and_disable_the_confirmation()
    {
        var shell = new TestShell();
        await shell.Analysis.StartCommand.ExecuteAsync(null);
        shell.Selection.ToggleCommand.Execute(shell.Session.Items.Single(i => i.Path == Render));
        shell.System.InUse.Add(Render);
        await shell.Results.ReviewCommand.ExecuteAsync(null);
        Assert.Equal("Nada pode sair agora", shell.Removal.Heading);
        Assert.Contains(shell.Removal.Rows, r => r.Path == Render && r.Detail == "Está aberto em outro programa.");
        Assert.False(shell.Removal.ConfirmCommand.CanExecute(null));
    }

    [Fact]
    public async Task Open_app_keeps_its_cache()
    {
        var shell = new TestShell();
        await shell.Analysis.StartCommand.ExecuteAsync(null);
        shell.Selection.ToggleCommand.Execute(shell.Session.Items.Single(i => i.Path == SyntheticSystem.Roaming + @"\App\Cache"));
        shell.System.Computer = shell.System.Computer with { Processes = [new RunningProcess("app", null)] };
        await shell.Results.ReviewCommand.ExecuteAsync(null);
        Assert.Contains(shell.Removal.Rows, r => r.Detail.StartsWith("A aplicação dona está aberta", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Analysis_and_removal_never_run_together()
    {
        var shell = await Review();
        shell.System.OnFile = () => Thread.Sleep(5);
        var analysis = shell.Analysis.StartCommand.ExecuteAsync(null);
        Assert.False(shell.Removal.ConfirmCommand.CanExecute(null));
        Assert.False(shell.Results.ReviewCommand.CanExecute(null));
        await analysis;
        // A análise nova invalida a revisão que estava aberta.
        Assert.Equal(RemovalStage.None, shell.Removal.Stage);

        Assert.True(shell.Session.TryBegin(SessionActivity.Removal));
        Assert.False(shell.Analysis.StartCommand.CanExecute(null));
        shell.Session.End();
        Assert.True(shell.Analysis.StartCommand.CanExecute(null));
    }

    [Fact]
    public async Task Partial_failure_is_listed_file_by_file()
    {
        var iso = SyntheticSystem.Temp + @"\instalacao-3f2a\pacote.cab";
        var probe = new TestShell();
        await probe.Analysis.StartCommand.ExecuteAsync(null);
        var other = probe.Session.Items.First(i => i.CanMark && i.Path != Render && iso.StartsWith(i.Path, StringComparison.OrdinalIgnoreCase)).Path;
        var shell = await Review(other);
        shell.System.InUse.Add(Render);
        shell.Removal.IsLowConfidenceAccepted = true;
        await shell.Removal.ConfirmCommand.ExecuteAsync(null);
        Assert.Contains("1 arquivo na quarentena", shell.Removal.Summary, StringComparison.Ordinal);
        Assert.Contains("1 arquivo não saiu do lugar", shell.Removal.Summary, StringComparison.Ordinal);
        Assert.Contains(shell.Removal.Rows, r => r.Path == Render && r.IsProblem);
        Assert.Contains(shell.Session.Items, i => i.Path == Render);
    }

    [Fact]
    public async Task Without_a_journal_nothing_moves()
    {
        var shell = await Review();
        shell.System.JournalFails = true;
        await shell.Removal.ConfirmCommand.ExecuteAsync(null);
        Assert.Equal((0, "A operação parou antes do fim"), (shell.System.Moves, shell.Removal.Heading));
    }

    [Fact]
    public async Task Interrupted_operation_is_shown_when_the_app_opens()
    {
        var shell = new TestShell();
        const string held = @"C:\.withk\quarantine\S-1\x\000001.withk";
        shell.System.Add(held, 100);
        IOperationJournal journal = shell.System;
        using (var log = journal.Create("20261222-100000-abcdef", shell.System.Clock.UtcNow))
            log.Write(new OperationEntry(1, @"C:\a\b.log", @"C:\a\b.log", held, new string('0', 64), new FileStamp(100, default, default), EntryState.Moving));
        PageKey? opened = null;
        shell.Removal.NavigationRequested += (_, key) => opened = key;
        await shell.Removal.RecoverAsync();
        Assert.Equal(PageKey.Removal, opened);
        Assert.Equal("A operação foi interrompida", shell.Removal.Heading);
        Assert.True(shell.Removal.UndoCommand.CanExecute(null));
        Assert.Equal(0, shell.System.Moves);
        opened = null;
        await shell.Removal.RecoverAsync();
        Assert.Null(opened);
    }

    [Fact]
    public void Every_refusal_has_a_plain_explanation()
    {
        var texts = Enum.GetValues<RemovalRefusal>().Select(Formatting.Explain).ToList();
        Assert.All(texts, t => Assert.EndsWith(".", t, StringComparison.Ordinal));
        Assert.Equal(texts.Count, texts.Distinct().Count());
    }
}
