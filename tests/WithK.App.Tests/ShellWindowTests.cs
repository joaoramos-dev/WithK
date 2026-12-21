using System.Diagnostics;
using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using WithK.App.Design.Controls;
using WithK.App.Shell;
using WithK.App.ViewModels;
using WithK.App.Views;
using WithK.TestKit;

namespace WithK.App.Tests;

/// <summary>Telas reais. O fixture falha em qualquer erro de binding.</summary>
[Collection("ui")]
public class ShellWindowTests(UiFixture ui)
{
    private static readonly string[] RemovalWords = ["excluir", "remover", "limpar", "apagar"];

    private static ShellViewModel Shell(ShellWindow window) => (ShellViewModel)window.DataContext;

    private static async Task GoTo(ShellWindow window, PageKey key)
    {
        var shell = Shell(window);
        shell.NavigateCommand.Execute(shell.Pages.Single(p => p.Key == key));
        await UiFixture.Settle();
    }

    [Fact]
    public Task Every_page_loads_empty_and_with_data() => ui.Run(async () =>
    {
        var shell = new TestShell();
        var window = shell.Open();
        foreach (var key in Enum.GetValues<PageKey>())
            await GoTo(window, key);
        Assert.Single(UiFixture.Find<HistoryPage>(window));

        await shell.Analysis.StartCommand.ExecuteAsync(null);
        shell.Results.ShowProtected = true;
        foreach (var key in Enum.GetValues<PageKey>())
        {
            await GoTo(window, key);
            var current = Assert.Single(UiFixture.Find<RadioButton>(window), r => r.GroupName == "nav" && r.IsChecked == true);
            Assert.Equal(key, ((PageViewModel)current.DataContext).Key);
        }

        await GoTo(window, PageKey.Results);
        foreach (var item in shell.Results.Items)
        {
            shell.Results.Selected = item;
            await UiFixture.Settle();
        }
        window.Close();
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
    public Task Results_offer_no_selection_or_removal() => ui.Run(async () =>
    {
        var shell = new TestShell();
        await shell.Analysis.StartCommand.ExecuteAsync(null);
        shell.Results.ShowProtected = true;
        shell.Results.Selected = shell.Results.Items.First(i => i.IsBlocked);
        var window = shell.Open();
        await GoTo(window, PageKey.Results);

        Assert.NotEmpty(UiFixture.Find<ListBoxItem>(window));
        Assert.All(UiFixture.Find<ListBoxItem>(window), row => Assert.Empty(UiFixture.Find<ButtonBase>(row)));
        Assert.DoesNotContain(UiFixture.Find<TextBlock>(window), t =>
            RemovalWords.Any(w => t.Text.Contains(w, StringComparison.OrdinalIgnoreCase)));
        Assert.Contains(UiFixture.Find<TextBlock>(window), t => t.Text == "Confiança indica a força das evidências, não garantia de segurança.");
        window.Close();
    });

    [Fact]
    public Task Controls_without_text_have_an_accessible_name() => ui.Run(async () =>
    {
        var shell = new TestShell();
        await shell.Analysis.StartCommand.ExecuteAsync(null);
        shell.Results.Selected = shell.Results.Items[0];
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
    /// de memória, que aqui são dominadas pelo disco simulado em memória.
    /// </summary>
    [Fact]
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

        var worst = 0d;
        var samples = 0;
        await ui.Run(async () =>
        {
            var run = shell.Analysis.StartCommand.ExecuteAsync(null);
            await Task.Run(async () =>
            {
                while (!run.IsCompleted)
                {
                    var sent = Stopwatch.GetTimestamp();
                    var paused = GC.GetTotalPauseDuration();
                    await ui.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.Input);
                    worst = Math.Max(worst, (Stopwatch.GetElapsedTime(sent) - (GC.GetTotalPauseDuration() - paused)).TotalMilliseconds);
                    samples++;
                    await Task.Delay(5);
                }
            });
            await run;
            window.Close();
        });

        Assert.True(samples > 10, $"{samples} amostras");
        Assert.True(worst < 100, $"{worst:0} ms");
    }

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
        shell.Results.ShowProtected = true;
        shell.Results.Selected = shell.Results.Items.First(i => i.Item.DuplicateGroup is not null && i.Item.RecoverableBytes > 0);
        await UiFixture.Settle();
        Save("7-detalhes");
        shell.Results.Selected = shell.Results.Items.First(i => i.IsBlocked);
        await UiFixture.Settle();
        Save("8-protegido");
        await GoTo(window, PageKey.History);
        Save("9-historico");
        window.Close();

        void Save(string name)
        {
            var root = (FrameworkElement)window.Content;
            var bitmap = new RenderTargetBitmap((int)(root.ActualWidth * scale), (int)(root.ActualHeight * scale), 96 * scale, 96 * scale, PixelFormats.Pbgra32);
            bitmap.Render(root);
            Assert.True(bitmap.PixelWidth > 1000 * scale);
            if (Environment.GetEnvironmentVariable("WITHK_SCREENSHOTS") is not { Length: > 0 } folder)
                return;
            var encoder = new PngBitmapEncoder { Frames = { BitmapFrame.Create(bitmap) } };
            using var file = File.Create(Path.Combine(folder, string.Create(CultureInfo.InvariantCulture, $"{name}@{scale}x.png")));
            encoder.Save(file);
        }
    });
}
