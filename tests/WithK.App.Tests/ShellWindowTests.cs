using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using WithK.App.Design.Controls;
using WithK.App.Shell;
using WithK.App.ViewModels;
using WithK.App.Views;
using WithK.Application.Abstractions;
using WithK.Application.Assistant;
using WithK.Domain.Cleanup;
using WithK.Domain.Files;
using WithK.Domain.Recommendations;
using WithK.Domain.Risk;
using WithK.TestKit;

namespace WithK.App.Tests;

/// <summary>Telas reais. O fixture falha em qualquer erro de binding.</summary>
[Collection("ui")]
public class ShellWindowTests(UiFixture ui, Xunit.Abstractions.ITestOutputHelper output)
{
    private static readonly string[] RemovalWords = ["excluir", "remover", "limpar", "apagar", "lixeira", "quarentena"];

    private static ShellViewModel Shell(ShellWindow window) => (ShellViewModel)window.DataContext;

    private static async Task GoTo(ShellWindow window, PageKey key)
    {
        var shell = Shell(window);
        shell.NavigateCommand.Execute(shell.PageOf(key));
        await UiFixture.Settle();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task Opened_as_administrator_says_so(bool elevated) => ui.Run(async () =>
    {
        var window = new TestShell { IsElevated = elevated }.Open(900, 560);
        await UiFixture.Settle();
        Assert.Equal(elevated ? 1 : 0, UiFixture.Find<TextBlock>(window).Count(t => t.Text.Contains("administrador", StringComparison.Ordinal)));
        window.Close();
    });

    [Fact]
    public Task Overview_explains_large_protected_places_without_offering_an_action() => ui.Run(async () =>
    {
        var system = FakeSystem.Typical().Add(SyntheticSystem.Local + @"\Docker\wsl\disk\data.vhdx", 5 * TestShell.GB)
            .Add(SyntheticSystem.Local + @"\Estúdio\projeto.bin", 2 * TestShell.GB);
        var shell = new TestShell(system);
        var window = shell.Open(900, 560);
        await UiFixture.Settle();
        Assert.False(shell.Dashboard.HasHeld);

        shell.Publish(await system.CreateRunner().RunAsync(new ScanRequest([SyntheticSystem.Profile])));
        await UiFixture.Settle();
        Assert.Equal(2, shell.Dashboard.Held.Count);
        var held = shell.Dashboard.Held[0];
        var row = UiFixture.Find<TextBlock>(window).Single(t => t.Text == held.Advice);
        Assert.Contains(UiFixture.Find<TextBlock>(window), t => t.Text == held.SizeText);
        for (DependencyObject? d = row; d is not null; d = VisualTreeHelper.GetParent(d))
            Assert.False(d is ButtonBase, "a linha não pode ser clicável");
        row.BringIntoView();
        await UiFixture.Settle();
        Render(window, "28-grande-nao-sugerido", 1, 1);
        window.Close();
    });

    [Fact]
    public Task Every_page_loads_empty_and_with_data() => ui.Run(async () =>
    {
        var shell = new TestShell();
        var window = shell.Open();
        foreach (var key in Enum.GetValues<PageKey>())
            await GoTo(window, key);
        Assert.Single(UiFixture.Find<PurgePage>(window));

        await shell.Analysis.StartCommand.ExecuteAsync(null);
        shell.Results.ShowProtected = true;
        foreach (var key in Enum.GetValues<PageKey>())
        {
            await GoTo(window, key);
            // A revisão não está no menu: nela, nenhum item fica marcado.
            Assert.Equal(key is PageKey.Removal or PageKey.Purge ? [] : [key], UiFixture.Find<RadioButton>(window)
                .Where(r => r.GroupName == "nav" && r.IsChecked == true).Select(r => ((PageViewModel)r.DataContext).Key));
        }

        await GoTo(window, PageKey.Results);
        foreach (var item in shell.Results.Items)
        {
            shell.Results.Selected = item;
            await UiFixture.Settle();
        }
        shell.Results.OpenGroupsCommand.Execute(null);
        shell.Selection.MarkGroupCommand.Execute(shell.Selection.Groups.First(g => g.HasItems));
        await UiFixture.Settle();
        window.Close();
    });

    [Fact]
    public Task Assistant_page_and_question_load_in_every_state() => ui.Run(async () =>
    {
        var shell = new TestShell(settings: new AssistantSettings(true, AssistantService.Claude, "claude-opus-5-6", ""));
        var window = shell.Open(1240, 800);
        await GoTo(window, PageKey.Assistant);
        Render(window, "40-ia-claude", 1, 1);
        shell.Assistant.SaveKey("sk-teste");
        shell.Assistant.Services.Single(s => s.Value == AssistantService.Ollama).IsSelected = true;
        await shell.Assistant.FindModelsCommand.ExecuteAsync(null);
        shell.Assistant.PickModelCommand.Execute(shell.Assistant.Models[1]);
        await shell.Assistant.TestCommand.ExecuteAsync(null);
        await UiFixture.Settle();
        Render(window, "41-ia-ollama", 1, 1);
        shell.Assistant.IsEnabled = false;
        await UiFixture.Settle();
        Render(window, "42-ia-desligada", 1, 1);

        shell.Assistant.IsEnabled = true;
        shell.Assistant.Services.Single(s => s.Value == AssistantService.Claude).IsSelected = true;
        shell.Publish(await shell.System.CreateRunner().RunAsync(new ScanRequest([SyntheticSystem.Profile])));
        await GoTo(window, PageKey.Results);
        shell.Results.Selected = shell.Results.Items.First(i => i.Path.Contains("EditorAntigo", StringComparison.Ordinal));
        await ShowQuestion("43-ia-perguntar");
        await shell.Question.AskCommand.ExecuteAsync(null);
        await ShowQuestion("44-ia-previa");
        // O texto na tela é o que será enviado, inteiro.
        Assert.Contains(UiFixture.Find<TextBox>(window), t => t.IsReadOnly && t.Text == shell.Question.PreviewText);
        shell.Ai.Hold = new TaskCompletionSource();
        var sending = shell.Question.SendCommand.ExecuteAsync(null);
        await ShowQuestion("45-ia-esperando");
        shell.Ai.Hold.SetResult();
        await sending;
        await ShowQuestion("46-ia-resposta");
        shell.Ai.Failure = AssistantFailure.NoCredit;
        await shell.Question.AskCommand.ExecuteAsync(null);
        await ShowQuestion("47-ia-falha");
        window.Close();

        async Task ShowQuestion(string name)
        {
            await UiFixture.Settle();
            var view = UiFixture.Find<QuestionView>(window).Single();
            Assert.True(view.IsVisible);
            view.BringIntoView();
            await UiFixture.Settle();
            Render(window, name, 1, 1);
        }
    });

    [Fact]
    public Task Running_and_failed_states_load() => ui.Run(async () =>
    {
        var shell = new TestShell();
        shell.System.OnFile = () => Thread.Sleep(30);
        var window = shell.Open();
        await GoTo(window, PageKey.Analysis);

        var run = shell.Analysis.StartCommand.ExecuteAsync(null);
        await UiFixture.Until(() => shell.Analysis.Steps[1].State == StepState.Active);
        Assert.Contains(UiFixture.Find<TextBlock>(window), t => t.Text == "Examinar arquivos");
        shell.System.OnFile = () => throw new IOException("falha de leitura");
        await run;
        await UiFixture.Settle();
        Assert.Contains(UiFixture.Find<TextBlock>(window), t => t.Text.Contains("falha de leitura", StringComparison.Ordinal));
        window.Close();
    });

    [Fact]
    public Task Results_offer_marking_but_only_the_review_can_lead_to_a_removal() => ui.Run(async () =>
    {
        var shell = new TestShell();
        await shell.Analysis.StartCommand.ExecuteAsync(null);
        shell.Results.ShowProtected = true;
        shell.Selection.ToggleCommand.Execute(shell.Results.Items.First(i => i.CanMark));
        shell.Results.Selected = shell.Results.Items.First(i => i.IsBlocked);
        var window = shell.Open();
        await GoTo(window, PageKey.Results);

        var rows = UiFixture.Find<ListBoxItem>(window).ToList();
        Assert.Contains(rows, r => ((ResultItemViewModel)r.DataContext).IsBlocked);
        Assert.All(rows, row =>
        {
            var item = (ResultItemViewModel)row.DataContext;
            var boxes = UiFixture.Find<CheckBox>(row).ToList();
            Assert.Equal(item.CanMark ? 1 : 0, boxes.Count);
            Assert.All(boxes, b => Assert.Equal(item.IsMarked, b.IsChecked));
        });
        Assert.All(UiFixture.Find<ButtonBase>(window), b => Assert.DoesNotContain(RemovalWords, w =>
            UiFixture.Find<TextBlock>(b).Select(x => x.Text).Append(AutomationProperties.GetName(b)).Any(x => x.Contains(w, StringComparison.OrdinalIgnoreCase))));
        Assert.Contains(UiFixture.Find<TextBlock>(window), x => x.Text == "Confiança indica a força das evidências, não garantia de segurança.");
        Assert.Contains(UiFixture.Find<TextBlock>(window), x => x.Text.StartsWith("Nada sai do lugar sem", StringComparison.Ordinal));
        Assert.Contains(UiFixture.Find<Button>(window), b => b.Content is "Revisar…" && b.IsEnabled);
        window.Close();
    });

    /// <summary>Do botão Revisar até desfazer, com os controles reais.</summary>
    [Fact]
    public Task Review_starts_on_the_safe_button_and_leads_to_the_result() => ui.Run(async () =>
    {
        var shell = new TestShell();
        await shell.Analysis.StartCommand.ExecuteAsync(null);
        shell.Selection.MarkGroupCommand.Execute(shell.Selection.Groups.First(g => g.HasItems));
        shell.Selection.ToggleCommand.Execute(shell.Results.Items.First(i => i.CanMark && i.Confidence == Confidence.Low && i.Item.DuplicateGroup is null));
        var window = shell.Open();
        await GoTo(window, PageKey.Results);
        await shell.Results.ReviewCommand.ExecuteAsync(null);
        await UiFixture.Settle();
        var page = Assert.Single(UiFixture.Find<RemovalPage>(window));
        Assert.Same(((Button)page.FindName("BackButton")), FocusManager.GetFocusedElement(window));
        Assert.All(UiFixture.Find<Button>(page), b => Assert.False(b.IsDefault));
        Assert.False(((Button)page.FindName("ConfirmButton")).IsEnabled);

        // O leitor de tela marca a caixa sem clicar.
        ((IToggleProvider)new CheckBoxAutomationPeer((CheckBox)page.FindName("LowConfidence")).GetPattern(PatternInterface.Toggle)).Toggle();
        await UiFixture.Settle();
        Assert.True(((Button)page.FindName("ConfirmButton")).IsEnabled);
        Assert.Empty(shell.System.Operations);
        await shell.Removal.ConfirmCommand.ExecuteAsync(null);
        await UiFixture.Settle();
        Assert.Equal(RemovalStage.Result, shell.Removal.Stage);
        Assert.Same(((Button)page.FindName("BackButton")), FocusManager.GetFocusedElement(window));
        Assert.False(((Button)page.FindName("ConfirmButton")).IsVisible);
        var rows = UiFixture.Find<ListBoxItem>(page).ToList();
        Assert.All(rows, r => Assert.True(AutomationProperties.GetName(r).Length > 0));
        window.Close();
    });

    /// <summary>Da quarentena até a exclusão, com os controles reais e a janela no menor tamanho.</summary>
    [Fact]
    public Task Purge_starts_on_the_safe_button_and_needs_the_box() => ui.Run(async () =>
    {
        var shell = await WithQuarantine(3);
        var window = shell.Open(900, 560);
        await GoTo(window, PageKey.History);
        await UiFixture.Until(() => shell.Quarantine.HasItems);
        await UiFixture.Settle();
        var box = UiFixture.Find<CheckBox>(window).First(c => c.DataContext is QuarantineItemViewModel);
        ((IToggleProvider)new CheckBoxAutomationPeer(box).GetPattern(PatternInterface.Toggle)).Toggle();
        await UiFixture.Settle();
        Assert.True(UiFixture.Find<ListBox>(window).Single(l => l.IsVisible).ActualHeight >= 90);
        await shell.Quarantine.ReviewPurgeCommand.ExecuteAsync(null);
        await UiFixture.Settle();

        var page = Assert.Single(UiFixture.Find<PurgePage>(window));
        var (back, confirm) = ((Button)page.FindName("BackButton"), (Button)page.FindName("ConfirmButton"));
        Assert.Same(back, FocusManager.GetFocusedElement(window));
        Assert.All(UiFixture.Find<Button>(page), b => Assert.False(b.IsDefault));
        Assert.False(confirm.IsEnabled);
        ((IToggleProvider)new CheckBoxAutomationPeer((CheckBox)page.FindName("Permanent")).GetPattern(PatternInterface.Toggle)).Toggle();
        await UiFixture.Settle();
        Assert.True(confirm.IsEnabled);
        Assert.Equal(0, shell.System.Deletions);
        await shell.Purge.ConfirmCommand.ExecuteAsync(null);
        await UiFixture.Settle();
        Assert.Equal((1, false), (shell.System.Deletions, confirm.IsVisible));
        Assert.Same(back, FocusManager.GetFocusedElement(window));
        window.Close();
    });

    [Fact]
    [Trait("Category", "Timing")]
    public Task Large_quarantine_is_virtualized_and_marks_at_once() => ui.Run(async () =>
    {
        var shell = await WithQuarantine(10_000);
        var window = shell.Open();
        await GoTo(window, PageKey.History);
        await UiFixture.Until(() => shell.Quarantine.Items.Count == 10_000);
        await UiFixture.Settle();
        Assert.InRange(UiFixture.Find<ListBoxItem>(window).Count(r => r.IsVisible), 5, 60);
        var best = Enumerable.Range(0, 3).Min(_ =>
        {
            shell.Quarantine.ClearMarksCommand.Execute(null);
            var watch = Stopwatch.StartNew();
            shell.Quarantine.MarkListedCommand.Execute(null);
            return watch.ElapsedMilliseconds;
        });
        Assert.Equal(10_000, shell.Quarantine.Marked.Count);
        Assert.True(best < 100, $"{best} ms");
        window.Close();
    });

    private static Task<TestShell> WithQuarantine(int count)
    {
        var shell = new TestShell();
        const string id = "20260601-120000-abcdef";
        using (var log = ((IOperationJournal)shell.System).Create(id, shell.System.Clock.UtcNow))
        {
            for (var i = 1; i <= count; i++)
            {
                var path = $@"C:\.withk\quarantine\S-1\{id}\{i:D6}.withk";
                shell.System.Add(path, 100 + i);
                var date = shell.System.Clock.UtcNow.AddDays(-500);
                log.Write(new OperationEntry(i, $@"C:\pasta\{i}.log", $@"C:\pasta\{i}.log", path, new string('0', 64), new FileStamp(100 + i, date, date), EntryState.Moved, Copies: []));
            }
            log.Write(OperationStatus.Completed);
        }
        return Task.FromResult(shell);
    }

    [Fact]
    public Task Closing_during_a_removal_waits_for_the_current_file() => ui.Run(async () =>
    {
        var shell = new TestShell();
        await shell.Analysis.StartCommand.ExecuteAsync(null);
        foreach (var group in shell.Selection.Groups)
            shell.Selection.MarkGroupCommand.Execute(group);
        var window = shell.Open();
        await shell.Results.ReviewCommand.ExecuteAsync(null);
        shell.System.OnMove = () => Thread.Sleep(150);
        _ = shell.Removal.ConfirmCommand.ExecuteAsync(null);
        await UiFixture.Until(() => shell.System.Moves > 0);
        var closed = false;
        window.Closed += (_, _) => closed = true;
        window.Close();
        Assert.False(closed);
        await UiFixture.Until(() => closed);
        var record = shell.System.Load(shell.System.Operations.Single())!;
        Assert.Equal(OperationStatus.Cancelled, record.Status);
        Assert.DoesNotContain(record.Entries, e => e.State == EntryState.Moving);
    });

    [Fact]
    public Task Space_marks_the_focused_row_and_a_refused_click_unchecks() => ui.Run(async () =>
    {
        var shell = new TestShell();
        await shell.Analysis.StartCommand.ExecuteAsync(null);
        shell.Results.ShowProtected = true;
        // Cabe em qualquer tela: o Windows limita a janela ao tamanho dela, e a lista só cria as linhas visíveis.
        var window = shell.Open(height: 700);
        await GoTo(window, PageKey.Results);
        ListBoxItem Row(ResultItemViewModel item)
        {
            UiFixture.Find<ListBox>(window).Single(l => l.Items.Contains(item)).ScrollIntoView(item);
            window.UpdateLayout();
            return UiFixture.Find<ListBoxItem>(window).Single(r => ReferenceEquals(r.DataContext, item));
        }
        void Space(ResultItemViewModel item) => Row(item).RaiseEvent(
            new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(window)!, 0, Key.Space) { RoutedEvent = Keyboard.PreviewKeyDownEvent });

        var free = shell.Results.Items.First(i => i.CanMark && i.Item.DuplicateGroup is null);
        Space(free);
        Assert.True(free.IsMarked);
        Space(free);
        Assert.False(free.IsMarked);
        Space(shell.Results.Items.First(i => i.IsBlocked));
        Assert.False(shell.Selection.HasMarks);
        Assert.True(shell.Selection.HasMessage);

        var copies = shell.Results.Items.First(i => i.Copies.Count > 0).Copies;
        shell.Selection.ToggleCommand.Execute(copies[0]);
        var box = UiFixture.Find<CheckBox>(Row(copies[1])).Single();
        ((IToggleProvider)new CheckBoxAutomationPeer(box).GetPattern(PatternInterface.Toggle)).Toggle();
        await UiFixture.Settle();
        Assert.False(copies[1].IsMarked);
        Assert.False(box.IsChecked);
        // A mesma caixa continua ligada ao item.
        shell.Selection.ToggleCommand.Execute(copies[0]);
        shell.Selection.ToggleCommand.Execute(copies[1]);
        Assert.True(box.IsChecked);
        window.Close();
    });

    /// <summary>Leitores de tela mudam o estado pela automação, sem gerar um clique.</summary>
    [Fact]
    public Task Menu_and_filters_answer_to_screen_readers() => ui.Run(async () =>
    {
        static void Select(RadioButton button) =>
            ((ISelectionItemProvider)new RadioButtonAutomationPeer(button).GetPattern(PatternInterface.SelectionItem)).Select();
        var shell = new TestShell();
        await shell.Analysis.StartCommand.ExecuteAsync(null);
        var window = shell.Open();
        await UiFixture.Settle();
        Select(UiFixture.Find<RadioButton>(window).Single(r => r.DataContext == shell.Results));
        await UiFixture.Settle();
        Assert.Same(shell.Results, Shell(window).Current);
        Assert.Single(Shell(window).Pages, p => p.IsCurrent);

        var category = shell.Results.Categories[1];
        Select(UiFixture.Find<RadioButton>(window).Single(r => r.DataContext == category));
        Assert.All(shell.Results.Items, i => Assert.Equal(category.Value, i.Item.Category));
        Assert.Single(shell.Results.Categories, c => c.IsSelected);
        shell.Results.ClearFiltersCommand.Execute(null);
        await UiFixture.Settle();

        var box = UiFixture.Find<CheckBox>(window).First(c => c.DataContext is ResultItemViewModel { CanMark: true });
        ((IToggleProvider)new CheckBoxAutomationPeer(box).GetPattern(PatternInterface.Toggle)).Toggle();
        Assert.Equal([(ResultItemViewModel)box.DataContext], shell.Selection.Marked);
        window.Close();
    });

    [Fact]
    public Task Controls_without_text_have_an_accessible_name() => ui.Run(async () =>
    {
        var shell = new TestShell();
        await shell.Analysis.StartCommand.ExecuteAsync(null);
        shell.Results.Selected = shell.Results.Items.First(i => i.Copies.Count > 0);
        shell.Selection.ToggleCommand.Execute(shell.Results.Selected);
        var window = shell.Open();
        foreach (var key in Enum.GetValues<PageKey>())
        {
            await GoTo(window, key);
            Assert.All(UiFixture.Find<Control>(window).Where(c => c is ButtonBase and not RepeatButton or TextBox or ListBox or ListBoxItem), c =>
                Assert.True(AutomationProperties.GetName(c).Length > 0 || UiFixture.Find<TextBlock>(c).Any(t => t.Text.Length > 0), $"{key}: {c}"));
        }
        window.Close();
    });

    [Fact]
    public Task Large_lists_are_virtualized() => ui.Run(async () =>
    {
        var shell = new TestShell();
        shell.Publish(SampleReport.WithItems(10_000));
        var window = shell.Open();
        await GoTo(window, PageKey.Results);
        Assert.InRange(UiFixture.Find<ListBoxItem>(window).Count(), 5, 60);
        shell.Results.Search = "arquivo";
        await UiFixture.Settle();
        Assert.InRange(UiFixture.Find<ListBoxItem>(window).Count(), 5, 60);
        window.Close();
    });

    [Fact]
    public Task Narrow_window_hides_columns_but_keeps_names_readable() => ui.Run(async () =>
    {
        var shell = new TestShell();
        await shell.Analysis.StartCommand.ExecuteAsync(null);
        var window = shell.Open(900, 560);
        await GoTo(window, PageKey.Results);
        shell.Results.Selected = shell.Results.Items[0];
        await UiFixture.Settle();
        var page = Assert.Single(UiFixture.Find<ResultsPage>(window));
        Assert.Equal(new GridLength(0), page.ReasonWidth);
        var mark = UiFixture.Find<ConfidenceMark>(page).First();
        Assert.True(mark.TranslatePoint(new Point(), page).X > 150, "sem espaço para o nome");
        window.Close();
    });

    /// <summary>Abrir um painel com a lista na tela não pode cortar colunas nem esconder a lista atrás da barra.</summary>
    [Theory]
    [InlineData(1240, 800)]
    [InlineData(1100, 640)]
    [InlineData(900, 560)]
    public Task Side_panel_and_marks_leave_whole_rows_visible(double width, double height) => ui.Run(async () =>
    {
        var shell = new TestShell();
        await shell.Analysis.StartCommand.ExecuteAsync(null);
        var window = shell.Open(width, height);
        await GoTo(window, PageKey.Results);
        var page = Assert.Single(UiFixture.Find<ResultsPage>(window));
        var list = UiFixture.Find<ListBox>(page).Single();
        shell.Results.OpenGroupsCommand.Execute(null);
        await UiFixture.Settle();
        Check("grupos, nada marcado");
        shell.Results.CloseDetailsCommand.Execute(null);
        foreach (var item in shell.Results.Items.Where(i => i.CanMark).Take(3))
            shell.Selection.ToggleCommand.Execute(item);
        await UiFixture.Settle();
        Check("lista");
        shell.Results.OpenGroupsCommand.Execute(null);
        await UiFixture.Settle();
        Check("grupos");
        shell.Results.Selected = shell.Results.Items[0];
        await UiFixture.Settle();
        Check("detalhes");
        shell.Results.CloseDetailsCommand.Execute(null);
        await UiFixture.Settle();
        Check("lista de novo");
        window.Close();

        void Check(string when)
        {
            Assert.True(list.ActualHeight >= 90, $"{when}: lista com {list.ActualHeight:0} de altura");
            var view = UiFixture.Find<ScrollContentPresenter>(list).Single();
            Assert.All(UiFixture.Find<ListBoxItem>(list), row => Assert.True(row.ActualWidth <= view.ActualWidth + 0.5, $"{when}: linha com {row.ActualWidth:0} em {view.ActualWidth:0}"));
            Assert.All(UiFixture.Find<ListBoxItem>(list).SelectMany(UiFixture.Find<TextBlock>), text =>
                Assert.True(text.TranslatePoint(new Point(text.ActualWidth, 0), view).X <= view.ActualWidth + 0.5, $"{when}: texto {text.Text} cortado"));
            Assert.All(UiFixture.Find<RadioButton>(page).Where(r => r.IsVisible), r =>
                Assert.True(r.TranslatePoint(new Point(r.ActualWidth, 0), page).X <= list.TranslatePoint(new Point(list.ActualWidth, 0), page).X + 0.5, $"{when}: filtro {r.Content} cortado"));
        }
    });

    [Fact]
    public Task Search_shortcut_opens_the_list_and_closing_waits_for_the_analysis() => ui.Run(async () =>
    {
        var shell = new TestShell();
        var window = shell.Open();
        Shell(window).SearchCommand.Execute(null);
        await UiFixture.Settle();
        Assert.Same(shell.Results, Shell(window).Current);
        Assert.False(shell.Results.WantsSearchFocus);

        shell.System.OnFile = () => Thread.Sleep(20);
        _ = shell.Analysis.StartCommand.ExecuteAsync(null);
        var closed = false;
        window.Closed += (_, _) => closed = true;
        await UiFixture.Until(() => shell.Analysis.Steps[1].State == StepState.Active);
        window.Close();
        Assert.False(closed);
        await UiFixture.Until(() => closed);
        Assert.False(shell.Analysis.IsRunning);
    });

    /// <summary>
    /// Atraso até a interface atender um evento durante uma análise de 50 mil arquivos. Desconta as pausas do coletor
    /// de memória, que aqui são dominadas pelo disco simulado em memória. O trabalho do thread da interface nunca passa
    /// de 100 ms; no relógio, que também inclui a espera por processador quando a máquina está ocupada, vale para 99%.
    /// </summary>
    [Fact]
    [Trait("Category", "Timing")]
    public async Task Interface_answers_within_100_ms_during_an_analysis()
    {
        var system = FakeSystem.Typical();
        for (var i = 0; i < 50_000; i++)
            system.Add($@"{SyntheticSystem.Profile}\Downloads\p{i % 500}\arquivo {i}.log", 1_000_000 + (i / 2), content: 100 + (i / 2));
        var shell = new TestShell(system);
        ShellWindow window = null!;
        await ui.Run(async () =>
        {
            window = shell.Open();
            // Primeira passagem: carrega as telas, como em qualquer uso.
            foreach (var key in Enum.GetValues<PageKey>())
                await GoTo(window, key);
            await GoTo(window, PageKey.Analysis);
        });

        var work = 0d;
        var waits = new List<double>();
        var thread = await ui.Dispatcher.InvokeAsync(() =>
        {
            var id = GetCurrentThreadId();
            return Process.GetCurrentProcess().Threads.Cast<ProcessThread>().Single(t => t.Id == id);
        });
        await ui.Run(async () =>
        {
            var run = shell.Analysis.StartCommand.ExecuteAsync(null);
            await Task.Run(async () =>
            {
                while (!run.IsCompleted)
                {
                    var sent = Stopwatch.GetTimestamp();
                    var paused = GC.GetTotalPauseDuration();
                    var busy = thread.TotalProcessorTime;
                    await ui.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.Input);
                    var wait = Stopwatch.GetElapsedTime(sent);
                    paused = GC.GetTotalPauseDuration() - paused;
                    waits.Add((wait - paused).TotalMilliseconds);
                    work = Math.Max(work, (thread.TotalProcessorTime - busy - paused).TotalMilliseconds);
                    await Task.Delay(5);
                }
            });
            await run;
            window.Close();
        });

        output.WriteLine($"TEMPO maior trabalho {work:0.0} ms; maior espera {waits.Max():0.0} ms; {waits.Count} amostras");
        Assert.True(waits.Count > 100, $"{waits.Count} amostras");
        Assert.True(work < 100, $"{work:0} ms de trabalho");
        waits.Sort();
        var usual = waits[(int)(waits.Count * 0.99)];
        Assert.True(usual < 100, $"{usual:0} ms em 99% dos casos, {waits[^1]:0} ms no pior");
        Assert.True(waits[^1] < 2000, $"{waits[^1]:0} ms parada");
    }

    [DllImport("kernel32.dll")]
    private static extern int GetCurrentThreadId();

    /// <summary>Desenha as telas nas escalas de 100% e 200%. Com WITHK_SCREENSHOTS definido, grava as imagens para revisão.</summary>
    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public Task Screens_render(int scale) => ui.Run(async () =>
    {
        var shell = new TestShell();
        var window = shell.Open();
        await GoTo(window, PageKey.Overview);
        Save("1-visao-geral-vazia");
        await GoTo(window, PageKey.Analysis);
        Save("2-analise-inicio");
        shell.System.OnFile = () => Thread.Sleep(40);
        var run = shell.Analysis.StartCommand.ExecuteAsync(null);
        await UiFixture.Until(() => shell.Analysis.CurrentPath.Length > 0);
        Save("3-analise-em-andamento");
        shell.System.OnFile = null;
        await run;
        await UiFixture.Settle();
        Save("4-analise-concluida");
        await GoTo(window, PageKey.Overview);
        await UiFixture.Until(() => shell.Dashboard.DriveList.Count > 0);
        Save("5-visao-geral");
        await GoTo(window, PageKey.Results);
        Save("6-resultados");
        shell.Results.OpenGroupsCommand.Execute(null);
        await UiFixture.Settle();
        Save("10-grupos-seguros");
        foreach (var group in shell.Selection.Groups)
            shell.Selection.MarkGroupCommand.Execute(group);
        shell.Selection.ToggleCommand.Execute(shell.Results.Items.First(i => i.Action == RecommendedAction.Keep && i.CanMark && i.Item.DuplicateGroup is null));
        shell.Results.CloseDetailsCommand.Execute(null);
        await UiFixture.Settle();
        Save("11-marcados");
        shell.Results.ShowProtected = true;
        shell.Results.Selected = shell.Results.Items.First(i => i.Item.DuplicateGroup is not null && i.Item.RecoverableBytes > 0);
        await UiFixture.Settle();
        Save("7-detalhes");
        foreach (var copy in shell.Results.Selected.Copies)
            shell.Selection.ToggleCommand.Execute(copy);
        window.Width = 900;
        window.Height = 640;
        await UiFixture.Settle();
        Save("12-ultima-copia-estreita", 1);
        (window.Width, window.Height) = (1240, 800);
        await UiFixture.Settle();
        shell.Results.Selected = shell.Results.Items.First(i => i.IsBlocked);
        await UiFixture.Settle();
        Save("8-protegido");
        await GoTo(window, PageKey.History);
        Save("9-historico");

        shell.Selection.ClearCommand.Execute(null);
        shell.Results.ClearFiltersCommand.Execute(null);
        foreach (var group in shell.Selection.Groups)
            shell.Selection.MarkGroupCommand.Execute(group);
        shell.Selection.ToggleCommand.Execute(shell.Results.Items.First(i => i.Action == RecommendedAction.Keep && i.CanMark && i.Item.DuplicateGroup is null));
        shell.Selection.ToggleCommand.Execute(shell.Results.Items.First(i => i.Copies.Count > 0 && !i.IsSuggestedCopy));
        var used = SyntheticSystem.Temp + @"\render_0042.tmp";
        shell.System.InUse.Add(used);
        await shell.Results.ReviewCommand.ExecuteAsync(null);
        await UiFixture.Settle();
        Save("13-revisao");
        (window.Width, window.Height) = (900, 560);
        await UiFixture.Settle();
        Save("14-revisao-estreita", 1);
        (window.Width, window.Height) = (1240, 800);
        shell.Removal.IsLowConfidenceAccepted = true;
        shell.System.OnMove = () => Thread.Sleep(250);
        var move = shell.Removal.ConfirmCommand.ExecuteAsync(null);
        shell.System.InUse.Add(shell.Selection.Marked.Single(i => i.Copies.Count > 0).Path);
        await UiFixture.Until(() => shell.Removal.Progress > 0);
        await UiFixture.Settle();
        Save("15-movendo");
        shell.System.OnMove = null;
        await move;
        await UiFixture.Settle();
        Save("16-resultado");
        await GoTo(window, PageKey.History);
        await UiFixture.Until(() => shell.Quarantine.HasItems);
        Save("17-quarentena");
        shell.Quarantine.Items[0].IsMarked = true;
        var occupied = shell.Quarantine.Items[0].Item.Entries[0].Source;
        shell.System.Add(occupied, 10);
        await shell.Quarantine.RestoreCommand.ExecuteAsync(null);
        await UiFixture.Until(() => shell.Quarantine.Items.Any(i => i.Problem.Length > 0));
        await UiFixture.Settle();
        Save("19-nome-ocupado");
        (window.Width, window.Height) = (900, 560);
        await UiFixture.Settle();
        Save("20-quarentena-estreita", 1);
        (window.Width, window.Height) = (1240, 800);
        shell.History.ShowOperations = true;
        await UiFixture.Settle();
        Save("21-operacoes");
        shell.History.ShowOperations = false;
        await GoTo(window, PageKey.Overview);
        Save("22-visao-geral-com-quarentena");
        await GoTo(window, PageKey.History);
        shell.Quarantine.MarkListedCommand.Execute(null);
        await shell.Quarantine.ReviewPurgeCommand.ExecuteAsync(null);
        await UiFixture.Settle();
        Save("23-revisao-de-exclusao");
        (window.Width, window.Height) = (900, 560);
        await UiFixture.Settle();
        Save("24-revisao-de-exclusao-estreita", 1);
        (window.Width, window.Height) = (1240, 800);
        shell.Purge.BackCommand.Execute(null);
        shell.Quarantine.ClearMarksCommand.Execute(null);
        shell.Quarantine.Items[0].IsMarked = shell.Quarantine.Items[1].IsMarked = true;
        await shell.Quarantine.ReviewPurgeCommand.ExecuteAsync(null);
        (shell.Purge.IsPermanentAccepted, shell.Purge.IsLastCopiesAccepted) = (true, true);
        shell.System.OnDelete = () => Thread.Sleep(250);
        var purge = shell.Purge.ConfirmCommand.ExecuteAsync(null);
        await UiFixture.Until(() => shell.Purge.ProgressText.Length > 0);
        await UiFixture.Settle();
        Save("25-excluindo");
        shell.System.OnDelete = null;
        await purge;
        await UiFixture.Settle();
        Save("26-exclusao-concluida");
        await shell.Quarantine.LoadAsync();
        shell.History.OpenCommand.Execute(shell.History.Operations[0]);
        await UiFixture.Settle();
        Save("27-detalhes-da-operacao");
        await GoTo(window, PageKey.Removal);
        await shell.Removal.UndoCommand.ExecuteAsync(null);
        await UiFixture.Settle();
        Save("18-desfeita");
        window.Close();

        void Save(string name, int minimum = 1000) => Render(window, name, scale, minimum);
    });

    internal static void Render(ShellWindow window, string name, int scale, int minimum)
    {
        var root = (FrameworkElement)window.Content;
        var bitmap = new RenderTargetBitmap((int)(root.ActualWidth * scale), (int)(root.ActualHeight * scale), 96 * scale, 96 * scale, PixelFormats.Pbgra32);
        bitmap.Render(root);
        Assert.True(bitmap.PixelWidth >= minimum * scale);
        if (Environment.GetEnvironmentVariable("WITHK_SCREENSHOTS") is not { Length: > 0 } folder)
            return;
        var encoder = new PngBitmapEncoder { Frames = { BitmapFrame.Create(bitmap) } };
        using var file = File.Create(Path.Combine(folder, string.Create(CultureInfo.InvariantCulture, $"{name}@{scale}x.png")));
        encoder.Save(file);
    }
}
