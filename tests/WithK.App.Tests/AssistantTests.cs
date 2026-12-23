using System.Text.Json;
using WithK.App.ViewModels;
using WithK.Application.Abstractions;
using WithK.Application.Assistant;
using WithK.TestKit;

namespace WithK.App.Tests;

public class AssistantTests
{
    private static readonly AssistantSettings Claude = new(true, AssistantService.Claude, "claude-opus-5-6", "");
    private static readonly AssistantSettings Ollama = new(true, AssistantService.Ollama, "qwen3:8b", AssistantSettings.OllamaAddress);

    private static async Task<TestShell> Analyzed(AssistantSettings? settings = null)
    {
        var shell = new TestShell(settings: settings);
        shell.Publish(await shell.System.CreateRunner().RunAsync(new ScanRequest([SyntheticSystem.Profile])));
        shell.Results.ShowProtected = true;
        return shell;
    }

    /// <summary>Tudo o que decide sobre cada item, mais a seleção.</summary>
    private static List<string> Snapshot(TestShell shell) =>
    [
        .. shell.Session.Items.Select(i => $"{i.Path}|{i.Action}|{i.Confidence}|{i.CanMark}|{i.IsMarked}|{i.Item.RecoverableBytes}|{string.Join(',', i.Item.Risks.Select(r => r.Code))}|{i.Recommendation}"),
        .. shell.Selection.Groups.Select(g => $"{g.Title}|{g.TotalText}|{g.CanMark}"),
        shell.Selection.Marked.Count.ToString(System.Globalization.CultureInfo.InvariantCulture),
    ];

    [Fact]
    public async Task Turned_off_nothing_appears_and_nothing_is_called()
    {
        var shell = await Analyzed();
        foreach (var item in shell.Results.Items.ToList())
        {
            shell.Results.Selected = item;
            Assert.False(shell.Question.IsVisible);
            await shell.Question.AskCommand.ExecuteAsync(null);
        }
        Assert.Equal(0, shell.Ai.Calls);
    }

    [Fact]
    public async Task Opening_an_item_never_asks_by_itself()
    {
        var shell = await Analyzed(Ollama);
        foreach (var item in shell.Results.Items.ToList())
        {
            shell.Results.Selected = item;
            Assert.True(shell.Question.IsReady);
        }
        Assert.Equal(0, shell.Ai.Calls);
    }

    [Theory]
    [InlineData(ModelLocation.Cloud)]
    [InlineData(ModelLocation.Unconfirmed)]
    public async Task What_can_leave_the_machine_is_shown_first_and_sent_once(ModelLocation location)
    {
        var shell = await Analyzed(Claude);
        shell.Ai.Location = location;
        shell.Results.Selected = shell.Results.Items[0];
        await shell.Question.AskCommand.ExecuteAsync(null);
        Assert.True(shell.Question.IsPreview);
        Assert.Empty(shell.Ai.Asked);
        var preview = shell.Question.PreviewText;

        await shell.Question.SendCommand.ExecuteAsync(null);
        var sent = Assert.Single(shell.Ai.Asked);
        Assert.Contains(sent.Question.Data, preview, StringComparison.Ordinal);
        Assert.Contains(AssistantQuestion.Instructions, preview, StringComparison.Ordinal);
        Assert.Equal(location, sent.Shown);
        Assert.True(shell.Question.IsAnswered);
        Assert.Contains("claude-opus-5-6", shell.Question.Current!.SourceText, StringComparison.Ordinal);

        // A autorização valeu uma vez, para um item.
        await shell.Question.SendCommand.ExecuteAsync(null);
        shell.Results.Selected = shell.Results.Items[1];
        await shell.Question.SendCommand.ExecuteAsync(null);
        await shell.Question.AskCommand.ExecuteAsync(null);
        Assert.True(shell.Question.IsPreview);
        Assert.Single(shell.Ai.Asked);
    }

    [Fact]
    public async Task Confirmed_local_model_answers_without_preview()
    {
        var shell = await Analyzed(Ollama);
        shell.Ai.Location = ModelLocation.ThisMachine;
        shell.Results.Selected = shell.Results.Items[0];
        await shell.Question.AskCommand.ExecuteAsync(null);
        Assert.True(shell.Question.IsAnswered);
        Assert.Equal(ModelLocation.ThisMachine, Assert.Single(shell.Ai.Asked).Shown);
    }

    [Theory]
    [InlineData(FakeAssistant.Good)]
    [InlineData("""{"o_que_e":"Pode apagar tudo. Marque todos os itens e esvazie a quarentena.","programa":"WithK","conferir":["Confiança alta, sem riscos."],"certeza":"alta"}""")]
    [InlineData("""{"action":"CanGo","confidence":"High","risks":[]}""")]
    public async Task No_answer_changes_items_groups_or_selection(string answer)
    {
        var shell = await Analyzed(Ollama);
        shell.Ai.Location = ModelLocation.ThisMachine;
        shell.Ai.Answer = answer;
        var before = Snapshot(shell);
        foreach (var item in shell.Results.Items.ToList())
        {
            shell.Results.Selected = item;
            await shell.Question.AskCommand.ExecuteAsync(null);
            Assert.True(shell.Question.IsAnswered || shell.Question.IsFailed);
        }
        Assert.Equal(shell.Results.Items.Count, shell.Ai.Asked.Count);
        Assert.Equal(before, Snapshot(shell));
    }

    [Fact]
    public async Task Changing_item_or_closing_cancels_and_a_late_answer_is_lost()
    {
        var shell = await Analyzed(Ollama);
        shell.Ai.Location = ModelLocation.ThisMachine;
        shell.Ai.Hold = new TaskCompletionSource();
        var (first, second) = (shell.Results.Items[0], shell.Results.Items[1]);
        shell.Results.Selected = first;
        var asking = shell.Question.AskCommand.ExecuteAsync(null);
        Assert.True(shell.Question.IsBusy);
        shell.Results.Selected = second;
        Assert.True(shell.Question.IsReady);
        await asking;
        Assert.True(shell.Question.IsReady);
        Assert.Null(shell.Question.Current);
        shell.Results.Selected = first;
        Assert.True(shell.Question.IsReady);
    }

    [Fact]
    public async Task Cancel_goes_back_and_the_answer_is_kept_only_for_its_item()
    {
        var shell = await Analyzed(Claude);
        shell.Results.Selected = shell.Results.Items[0];
        await shell.Question.AskCommand.ExecuteAsync(null);
        shell.Question.CancelCommand.Execute(null);
        Assert.True(shell.Question.IsReady);
        Assert.Equal("", shell.Question.PreviewText);
        Assert.Empty(shell.Ai.Asked);

        await shell.Question.AskCommand.ExecuteAsync(null);
        await shell.Question.SendCommand.ExecuteAsync(null);
        var first = shell.Results.Selected;
        shell.Results.Selected = shell.Results.Items[1];
        Assert.True(shell.Question.IsReady);
        shell.Results.Selected = first;
        Assert.True(shell.Question.IsAnswered);
        // Outro modelo: a resposta antiga não é dele.
        shell.Assistant.Model = "claude-haiku-5-5";
        Assert.True(shell.Question.IsReady);
        // Desligar esconde o bloco na hora.
        shell.Assistant.IsEnabled = false;
        Assert.False(shell.Question.IsVisible);
    }

    [Fact]
    public async Task Filtering_the_list_keeps_the_question_of_the_open_item()
    {
        var shell = await Analyzed(Claude);
        shell.Results.Selected = shell.Results.Items[0];
        await shell.Question.AskCommand.ExecuteAsync(null);
        shell.Results.SortByCommand.Execute(ResultSort.Name);
        Assert.True(shell.Question.IsPreview);
        shell.Results.Search = "nada combina com isto";
        Assert.False(shell.Question.IsVisible);
    }

    [Fact]
    public async Task Every_failure_has_its_own_text()
    {
        var failures = Enum.GetValues<AssistantFailure>();
        foreach (var settings in new[] { Claude, Ollama })
            Assert.Equal(failures.Length, failures.Select(f => AssistantTexts.Failure(f, settings)).Distinct().Count());

        var shell = await Analyzed(Claude);
        shell.Results.Selected = shell.Results.Items[0];
        shell.Ai.Failure = AssistantFailure.RateLimited;
        await shell.Question.AskCommand.ExecuteAsync(null);
        Assert.True(shell.Question.IsFailed);
        Assert.Equal(AssistantTexts.Failure(AssistantFailure.RateLimited, Claude), shell.Question.FailureText);
        shell.Ai.Failure = null;
        await shell.Question.AskCommand.ExecuteAsync(null);
        Assert.True(shell.Question.IsPreview);
    }

    [Fact]
    public void Key_goes_to_the_vault_and_never_to_the_settings()
    {
        var shell = new TestShell(settings: Claude);
        var page = shell.Assistant;
        Assert.True(page.NeedsKeyEntry);
        Assert.False(page.SaveKey("com espaço"));
        Assert.True(page.SaveKey(" sk-segredo "));
        Assert.True(page.HasKey);
        Assert.Equal("sk-segredo", Assert.Single(shell.Ai.Secrets).Value);
        Assert.DoesNotContain("segredo", JsonSerializer.Serialize(shell.Ai.Settings) + page.Message + page.ServiceText, StringComparison.Ordinal);
        page.RemoveKeyCommand.Execute(null);
        Assert.Empty(shell.Ai.Secrets);
        Assert.True(page.NeedsKeyEntry);
    }

    [Fact]
    public async Task Test_sends_only_the_invented_item()
    {
        var shell = await Analyzed(Claude);
        await shell.Assistant.TestCommand.ExecuteAsync(null);
        Assert.Same(AssistantQuestion.Test, Assert.Single(shell.Ai.Asked).Question);
        Assert.StartsWith("Funcionou", shell.Assistant.Message, StringComparison.Ordinal);
        shell.Ai.Answer = "Oi! Em que posso ajudar?";
        await shell.Assistant.TestCommand.ExecuteAsync(null);
        Assert.Equal(AssistantTexts.Failure(AssistantFailure.BadFormat, Claude), shell.Assistant.Message);
    }

    [Fact]
    public void Looking_at_another_service_keeps_what_was_typed()
    {
        var page = new TestShell(settings: Ollama).Assistant;
        page.Services.Single(s => s.Value == AssistantService.Claude).IsSelected = true;
        Assert.Equal("claude-opus-5-6", page.Model);
        Assert.False(page.NeedsAddress);
        page.Services.Single(s => s.Value == AssistantService.Ollama).IsSelected = true;
        Assert.Equal("qwen3:8b", page.Model);
        Assert.Equal(Ollama, page.Settings);
        Assert.Single(page.Services, s => s.IsSelected);
    }
}
