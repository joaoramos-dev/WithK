using System.Diagnostics;
using WithK.App.ViewModels;
using WithK.TestKit;

namespace WithK.App.Tests;

/// <summary>Uso prolongado: repetir a análise na mesma janela não pode acumular memória nem recursos do Windows.</summary>
[Collection("ui")]
public sealed class EnduranceTests(UiFixture ui, Xunit.Abstractions.ITestOutputHelper output)
{
    [Fact]
    [Trait("Category", "Timing")]
    public async Task Twenty_analyses_in_a_row_do_not_accumulate()
    {
        var system = FakeSystem.Typical();
        for (var i = 0; i < 20_000; i++)
            system.Add($@"{SyntheticSystem.Profile}\Downloads\p{i % 200}\arquivo {i}.log", 1_000_000 + (i / 2), content: 100 + (i / 2));
        var shell = new TestShell(system);
        var used = new List<(double Memory, int Handles)>();
        await ui.Run(async () =>
        {
            var window = shell.Open();
            for (var i = 0; i < 20; i++)
            {
                await shell.Analysis.StartCommand.ExecuteAsync(null);
                Assert.False(shell.Analysis.HasMessage, shell.Analysis.Message);
                foreach (var page in new[] { PageKey.Results, PageKey.Overview, PageKey.Analysis })
                {
                    var model = (ShellViewModel)window.DataContext;
                    model.NavigateCommand.Execute(model.PageOf(page));
                    await UiFixture.Settle();
                }
                GC.Collect();
                GC.WaitForPendingFinalizers();
                using var process = Process.GetCurrentProcess();
                used.Add((GC.GetTotalMemory(forceFullCollection: true) / 1048576.0, process.HandleCount));
            }
            window.Close();
        });
        output.WriteLine("TEMPO memória (MB) e recursos: " + string.Join("; ", used.Select(u => $"{u.Memory:0.0}/{u.Handles}")));
        // As cinco primeiras aquecem o .NET e o WPF. Depois, o uso tem de ficar parado.
        Assert.True(used[^1].Memory <= used[4].Memory * 1.1, $"{used[4].Memory:0.0} MB na 5ª, {used[^1].Memory:0.0} MB na 20ª");
        Assert.True(used[^1].Handles <= used[4].Handles * 1.1 + 20, $"{used[4].Handles} recursos na 5ª, {used[^1].Handles} na 20ª");
    }
}
