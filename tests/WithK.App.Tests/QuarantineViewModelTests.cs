using WithK.App.Services;
using WithK.App.ViewModels;
using WithK.Domain.Cleanup;
using WithK.TestKit;

namespace WithK.App.Tests;

public class QuarantineViewModelTests
{
    private const string Render = SyntheticSystem.Temp + @"\render_0042.tmp";
    private const string Copy = SyntheticSystem.Profile + @"\Downloads\Relatório anual, versão final (d'água) (1).zip";

    /// <summary>Um temporário e uma cópia já na quarentena.</summary>
    private static async Task<TestShell> Quarantined()
    {
        var shell = new TestShell();
        await shell.Analysis.StartCommand.ExecuteAsync(null);
        foreach (var path in new[] { Render, Copy })
            shell.Selection.ToggleCommand.Execute(shell.Session.Items.Single(i => i.Path == path));
        await shell.Results.ReviewCommand.ExecuteAsync(null);
        shell.Removal.IsLowConfidenceAccepted = true;
        await shell.Removal.ConfirmCommand.ExecuteAsync(null);
        await shell.Quarantine.LoadAsync();
        Assert.Equal(2, shell.Quarantine.Items.Count);
        return shell;
    }

    private static QuarantineItemViewModel ItemOf(TestShell shell, string path) => shell.Quarantine.Items.Single(i => i.Path == path);

    private static async Task<TestShell> Reviewing(params string[] paths)
    {
        var shell = await Quarantined();
        foreach (var path in paths)
            ItemOf(shell, path).IsMarked = true;
        await shell.Quarantine.ReviewPurgeCommand.ExecuteAsync(null);
        Assert.Equal(PurgeStage.Review, shell.Purge.Stage);
        return shell;
    }

    [Fact]
    public async Task Nothing_starts_marked_and_actions_wait_for_a_mark()
    {
        var shell = await Quarantined();
        Assert.All(shell.Quarantine.Items, i => Assert.False(i.IsMarked));
        Assert.False(shell.Quarantine.RestoreCommand.CanExecute(null));
        Assert.False(shell.Quarantine.ReviewPurgeCommand.CanExecute(null));
        Assert.Contains("em C:", shell.Quarantine.TotalText, StringComparison.Ordinal);
        ItemOf(shell, Render).IsMarked = true;
        Assert.True(shell.Quarantine.RestoreCommand.CanExecute(null));
        Assert.True(shell.Dashboard.HasQuarantine);
    }

    [Fact]
    public async Task Only_the_marked_item_returns()
    {
        var shell = await Quarantined();
        ItemOf(shell, Render).IsMarked = true;
        await shell.Quarantine.RestoreCommand.ExecuteAsync(null);
        await shell.Quarantine.LoadAsync();
        Assert.True(shell.System.Exists(Render));
        Assert.False(shell.System.Exists(Copy));
        Assert.Equal(Copy, Assert.Single(shell.Quarantine.Items).Path);
        Assert.Contains("1 arquivo voltou", shell.Quarantine.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Occupied_name_is_explained_and_another_name_is_offered()
    {
        var shell = await Quarantined();
        shell.System.Add(Render, 5);
        ItemOf(shell, Render).IsMarked = true;
        Assert.False(shell.Quarantine.RestoreRenamedCommand.CanExecute(null));
        await shell.Quarantine.RestoreCommand.ExecuteAsync(null);
        await shell.Quarantine.LoadAsync();
        Assert.Contains("Já existe um arquivo", ItemOf(shell, Render).Problem, StringComparison.Ordinal);
        Assert.True(ItemOf(shell, Render).IsMarked);
        await shell.Quarantine.RestoreRenamedCommand.ExecuteAsync(null);
        Assert.True(shell.System.Exists(SyntheticSystem.Temp + @"\render_0042 (restaurado).tmp"));
        Assert.Contains("render_0042 (restaurado).tmp", shell.Quarantine.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Marks_hidden_by_the_search_are_told()
    {
        var shell = await Quarantined();
        ItemOf(shell, Render).IsMarked = true;
        shell.Quarantine.Search = "relatorio"; // sem acento
        Assert.Equal(Copy, Assert.Single(shell.Quarantine.Items).Path);
        Assert.Contains("1 oculto pela busca", shell.Quarantine.MarkedText, StringComparison.Ordinal);
        shell.Quarantine.MarkListedCommand.Execute(null);
        Assert.Equal(2, shell.Quarantine.Marked.Count);
    }

    [Fact]
    public async Task Nothing_is_deleted_before_every_confirmation()
    {
        var shell = await Reviewing(Render, Copy);
        Assert.False(shell.Purge.NeedsLastCopies);
        Assert.Equal("Excluir 2 itens para sempre", shell.Purge.ConfirmText);
        Assert.Contains("menos de 7 dias", shell.Purge.Notice, StringComparison.Ordinal);
        Assert.False(shell.Purge.ConfirmCommand.CanExecute(null));
        await shell.Purge.ConfirmCommand.ExecuteAsync(null); // nem forçando o comando
        Assert.Equal(0, shell.System.Deletions);
        shell.Purge.IsPermanentAccepted = true;
        await shell.Purge.ConfirmCommand.ExecuteAsync(null);
        Assert.Equal((2, PurgeStage.Result, "Exclusão concluída"), (shell.System.Deletions, shell.Purge.Stage, shell.Purge.Heading));
        Assert.Contains("Espaço livre em C:", shell.Purge.Notice, StringComparison.Ordinal);
        await shell.Quarantine.LoadAsync();
        Assert.True(shell.Quarantine.IsEmpty);
        Assert.False(shell.Dashboard.HasQuarantine);
        // O histórico continua contando o que houve, sem oferecer a volta.
        var row = Assert.Single(shell.History.Operations);
        Assert.Contains("2 excluídos para sempre", row.Detail, StringComparison.Ordinal);
        shell.History.OpenCommand.Execute(row);
        Assert.Equal("Arquivos excluídos para sempre", shell.Removal.Heading);
        Assert.False(shell.Removal.UndoCommand.CanExecute(null));
    }

    [Fact]
    public async Task Last_copy_needs_its_own_confirmation()
    {
        var shell = await Quarantined();
        shell.System.InUse.Add(SyntheticSystem.Profile + @"\Downloads\Relatório anual, versão final (d'água).zip"); // a cópia que ficou não pode ser conferida
        ItemOf(shell, Copy).IsMarked = true;
        await shell.Quarantine.ReviewPurgeCommand.ExecuteAsync(null);
        Assert.True(shell.Purge.NeedsLastCopies);
        Assert.StartsWith("Podem ser a última cópia", shell.Purge.Rows[0].Title, StringComparison.Ordinal);
        shell.Purge.IsPermanentAccepted = true;
        Assert.False(shell.Purge.ConfirmCommand.CanExecute(null));
        shell.Purge.IsLastCopiesAccepted = true;
        Assert.True(shell.Purge.ConfirmCommand.CanExecute(null));
    }

    [Fact]
    public async Task Old_review_is_checked_again_and_loses_the_confirmation()
    {
        var shell = await Reviewing(Render);
        shell.Purge.IsPermanentAccepted = true;
        shell.System.Clock.Advance(RemovalPlan.Validity);
        await shell.Purge.ConfirmCommand.ExecuteAsync(null);
        Assert.Equal((0, PurgeStage.Review, false), (shell.System.Deletions, shell.Purge.Stage, shell.Purge.IsPermanentAccepted));
        Assert.Contains("10 minutos", shell.Purge.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Going_back_discards_the_review()
    {
        var shell = await Reviewing(Render);
        shell.Purge.IsPermanentAccepted = true;
        shell.Purge.BackCommand.Execute(null);
        Assert.Equal((PurgeStage.None, false), (shell.Purge.Stage, shell.Purge.IsPermanentAccepted));
        Assert.False(shell.Purge.ConfirmCommand.CanExecute(null));
        Assert.True(ItemOf(shell, Render).IsMarked);
    }

    [Fact]
    public async Task File_that_cannot_go_is_listed_with_the_reason()
    {
        var shell = await Reviewing(Render, Copy);
        shell.System.InUse.Add(ItemOf(shell, Render).Item.Entries[0].Quarantine!);
        shell.Purge.IsPermanentAccepted = true;
        await shell.Purge.ConfirmCommand.ExecuteAsync(null);
        Assert.Equal("Exclusão concluída em parte", shell.Purge.Heading);
        Assert.Contains(shell.Purge.Rows, r => r.Path == Render && r.IsProblem && r.Detail == "Está aberto em outro programa.");
    }

    [Fact]
    public async Task Other_operations_wait()
    {
        var shell = await Reviewing(Render);
        shell.Purge.IsPermanentAccepted = true;
        Assert.True(shell.Session.TryBegin(SessionActivity.Analysis));
        Assert.False(shell.Purge.ConfirmCommand.CanExecute(null));
        Assert.False(shell.Quarantine.RestoreCommand.CanExecute(null));
        shell.Session.End();
        Assert.True(shell.Purge.ConfirmCommand.CanExecute(null));
    }
}
