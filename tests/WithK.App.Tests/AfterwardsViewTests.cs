using System.IO;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using WithK.App.Services;
using WithK.App.ViewModels;
using WithK.App.Views;
using WithK.Domain.Protection;
using WithK.Domain.Recommendations;
using WithK.TestKit;

namespace WithK.App.Tests;

[Collection("ui")]
public class AfterwardsViewTests(UiFixture ui)
{
    private const long MB = 1024 * 1024;

    /// <summary>Um navegador aberto por uma ferramenta, perfis novos e antigos, um programa aberto e cópias minúsculas.</summary>
    private static async Task<TestShell> Analyzed()
    {
        var system = FakeSystem.Typical();
        for (var i = 0; i < 6; i++)
            system.Add($@"{SyntheticSystem.Temp}\puppeteer_dev_chrome_profile-AbCdE{i}\Default\Cache\d", 430 * MB, i < 3 ? 0 : i);
        for (var i = 0; i < 4; i++)
            system.Add($@"{SyntheticSystem.Profile}\Documents\copia-{i}.txt", 900_000, 100 + i, content: 99);
        system.Computer = system.Computer with
        {
            Processes =
            [
                new RunningProcess("app", null) { ArgumentsRead = true },
                new RunningProcess("msedge", null) { ArgumentsRead = true, DataDirectory = SyntheticSystem.Temp + @"\puppeteer_dev_chrome_profile-AbCdE0", OpenedBy = "ferramenta-3d" },
            ],
        };
        var shell = new TestShell(system);
        shell.Publish(await system.CreateRunner().RunAsync(new([SyntheticSystem.Profile])));
        return shell;
    }

    [Fact]
    public async Task Small_duplicates_become_one_line_until_asked_or_searched()
    {
        var results = (await Analyzed()).Results;
        var before = results.Items.Count;
        Assert.True(results.HasSmallDuplicates);
        Assert.DoesNotContain(results.Items, i => i.IsSmallDuplicate);
        Assert.StartsWith("4 duplicados com menos de 1 MB cada", results.SmallDuplicatesText, StringComparison.Ordinal);

        results.ToggleSmallDuplicatesCommand.Execute(null);
        Assert.Equal(before + 4, results.Items.Count);
        Assert.Equal("Recolher", results.SmallDuplicatesAction);
        results.ToggleSmallDuplicatesCommand.Execute(null);
        Assert.Equal(before, results.Items.Count);

        results.Search = "copia-";
        Assert.Equal(4, results.Items.Count);
        Assert.False(results.HasSmallDuplicates);
        var item = results.Items[0];
        results.ShowItem(item);
        Assert.Same(item, results.Selected);
    }

    [Fact]
    public async Task Filter_shows_only_what_does_not_come_back()
    {
        var results = (await Analyzed()).Results;
        results.OnlyGoneForGood = true;
        Assert.NotEmpty(results.Items);
        Assert.All(results.Items, i => Assert.Equal("Não volta", i.ComebackText));
        Assert.All(results.Items, i => Assert.True(i.Action is RecommendedAction.CanGo or RecommendedAction.Review));
        results.ClearFiltersCommand.Execute(null);
        Assert.False(results.OnlyGoneForGood);
        Assert.Contains(results.Items, i => i.ComebackText.Length == 0);
    }

    [Fact]
    public async Task Almost_free_and_growth_inform_without_marking()
    {
        var shell = await Analyzed();
        shell.Results.OpenAlmostFreeCommand.Execute(null);
        Assert.True(shell.Results.ShowAlmostFree);
        Assert.Equal(["Feche App e analise de novo", "Espere os perfis recentes ficarem parados"], shell.Results.AlmostFree.Select(a => a.Title));
        var notes = shell.Selection.Groups.SelectMany(g => g.Notes).ToList();
        Assert.StartsWith("Ao todo há 6 perfis", notes[0], StringComparison.Ordinal);
        Assert.StartsWith("3 surgiram nas últimas 24 horas e 6 nos últimos 7 dias", notes[1], StringComparison.Ordinal);
        Assert.Equal("1 está aberto agora. Quem abriu: ferramenta-3d.", notes[2]);
        Assert.False(shell.Selection.HasMarks);
    }

    [Fact]
    public async Task Copy_needs_a_click_and_copies_what_is_shown()
    {
        var shell = await Analyzed();
        var copy = shell.Results.CopyList;
        Assert.Null(copy.Listing);
        shell.Results.OpenCopyListCommand.Execute(null);
        Assert.Empty(shell.Copied);
        var shown = copy.Listing!.Text;

        shell.ClipboardWorks = false;
        copy.CopyCommand.Execute(null);
        Assert.StartsWith("Outro programa", copy.Status, StringComparison.Ordinal);
        shell.ClipboardWorks = true;
        copy.CopyCommand.Execute(null);
        Assert.Equal([shown], shell.Copied);
        Assert.StartsWith("Copiado", copy.Status, StringComparison.Ordinal);
        Assert.False(shell.Selection.HasMarks);
        Assert.Equal(0, shell.Ai.Calls);

        // Um painel por vez, e o texto não fica guardado depois de fechar.
        shell.Results.OpenGroupsCommand.Execute(null);
        Assert.True(shell.Results is { ShowGroups: true, ShowCopyList: false });
        Assert.Null(copy.Listing);
    }

    [Fact]
    public Task Copied_text_asks_windows_not_to_keep_or_upload_it() => ui.Run(() =>
    {
        var data = ClipboardWriter.CreateData("linha 1\nlinha 2");
        Assert.Equal("linha 1\r\nlinha 2", data.GetText(TextDataFormat.UnicodeText));
        foreach (var format in new[] { ClipboardWriter.History, ClipboardWriter.Cloud, ClipboardWriter.Monitors })
        {
            // Pede o dado como o Windows pede, sem usar a área de transferência de verdade: um DWORD zero.
            var request = new FORMATETC { cfFormat = (short)DataFormats.GetDataFormat(format).Id, dwAspect = DVASPECT.DVASPECT_CONTENT, lindex = -1, tymed = TYMED.TYMED_HGLOBAL };
            ((System.Runtime.InteropServices.ComTypes.IDataObject)data).GetData(ref request, out var medium);
            Assert.Equal(TYMED.TYMED_HGLOBAL, medium.tymed);
            Assert.True(GlobalSize(medium.unionmember) >= 4);
            Assert.Equal(0, Marshal.ReadInt32(GlobalLock(medium.unionmember)));
            GlobalUnlock(medium.unionmember);
            Marshal.FreeHGlobal(medium.unionmember);
        }
        return Task.CompletedTask;
    });

    [DllImport("kernel32.dll")]
    private static extern nint GlobalLock(nint memory);

    [DllImport("kernel32.dll")]
    private static extern bool GlobalUnlock(nint memory);

    [DllImport("kernel32.dll")]
    private static extern nuint GlobalSize(nint memory);

    [Theory]
    [InlineData(1240, 800, "")]
    [InlineData(900, 560, "-estreita")]
    public Task Panels_fit_the_window(int width, int height, string suffix) => ui.Run(async () =>
    {
        var shell = await Analyzed();
        var window = shell.Open(width, height);
        ((ShellViewModel)window.DataContext).NavigateCommand.Execute(shell.Results);
        await UiFixture.Settle();
        Save("30-resultados");
        foreach (var (command, name) in new[] { (shell.Results.OpenAlmostFreeCommand, "31-quase-liberado"), (shell.Results.OpenGroupsCommand, "32-grupos-com-ritmo"), (shell.Results.OpenCopyListCommand, "33-copiar") })
        {
            command.Execute(null);
            await UiFixture.Settle();
            if (name == "32-grupos-com-ritmo")
                UiFixture.Find<TextBlock>(window).Single(t => t.IsVisible && t.Text.StartsWith("Ao todo há", StringComparison.Ordinal)).BringIntoView();
            await UiFixture.Settle();
            Save(name);
        }
        var page = Assert.Single(UiFixture.Find<ResultsPage>(window));
        var box = UiFixture.Find<TextBox>(page).Single(t => t.IsVisible && t.IsReadOnly);
        Assert.Equal(shell.Results.CopyList.Listing!.Text, box.Text);
        Assert.True(box.ActualHeight > 100, $"prévia com {box.ActualHeight:0}");

        // Leitor de tela: todo controle à vista tem nome. Teclado: Esc fecha o painel.
        foreach (var control in UiFixture.Find<Control>(page).Where(c => c is { IsVisible: true, Focusable: true } and (ButtonBase or TextBox)))
            Assert.False(string.IsNullOrWhiteSpace(UIElementAutomationPeer.CreatePeerForElement(control).GetName()), $"{control.GetType().Name} sem nome");
        box.Focus();
        box.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(box)!, 0, Key.Escape) { RoutedEvent = Keyboard.KeyDownEvent });
        await UiFixture.Settle();
        Assert.Equal(ResultsPanel.None, shell.Results.Panel);

        shell.Results.Selected = shell.Results.Items[0];
        await UiFixture.Settle();
        Save("34-detalhes");
        window.Close();

        void Save(string name) => ShellWindowTests.Render(window, name + suffix, 1, 1);
    });
}
