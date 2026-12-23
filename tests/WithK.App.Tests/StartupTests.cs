using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using WithK.App.Services;
using WithK.App.Shell;
using WithK.App.ViewModels;
using WithK.Application.Abstractions;
using WithK.Infrastructure;
using WithK.TestKit;

namespace WithK.App.Tests;

/// <summary>A composição real do aplicativo, com os dados do WithK numa pasta de teste e nenhuma unidade de disco.</summary>
[Collection("ui")]
public sealed class StartupTests(UiFixture ui) : IDisposable
{
    private readonly SandboxBuilder _box = new();

    public void Dispose() => _box.Dispose();

    private ServiceProvider Build() => CompositionRoot.Build(s =>
    {
        s.Replace(ServiceDescriptor.Singleton<IAppDataPaths>(new AppDataPaths(_box.Root)));
        s.Replace(ServiceDescriptor.Singleton<IDriveSpaceProvider>(new NoDrives()));
    });

    [Theory]
    [InlineData(null)]
    [InlineData("lixo")]
    [InlineData("""{"Version":1,"Summary":{"FileCount":-1}}""")]
    public Task Opens_with_no_data_or_damaged_data(string? summary) => ui.Run(async () =>
    {
        _box.Dir(@"data\operations");
        if (summary is not null)
        {
            await File.WriteAllTextAsync(_box.PathOf(@"data\last-analysis.json"), summary);
            await File.WriteAllTextAsync(_box.PathOf(@"data\operations\20260101-000000-aaaa.jsonl"), summary);
        }
        await using var services = Build();
        Assert.Null(services.GetRequiredService<ILastAnalysisStore>().Load());
        var window = services.GetRequiredService<ShellWindow>();
        window.WindowStartupLocation = System.Windows.WindowStartupLocation.Manual;
        window.Left = window.Top = -20_000;
        window.ShowActivated = window.ShowInTaskbar = false;
        window.Show();
        await services.GetRequiredService<RemovalViewModel>().RecoverAsync();
        await UiFixture.Settle();
        Assert.True(window.IsVisible);
        window.Close();
        Assert.Null(services.GetRequiredService<AnalysisSession>().Report);
    });

    [Fact]
    public void Damaged_folder_for_data_is_the_only_thing_that_prevents_opening()
    {
        File.WriteAllText(_box.PathOf("data"), "um arquivo no lugar da pasta");
        Assert.ThrowsAny<IOException>(() => Build().Dispose());
    }

    private sealed class NoDrives : IDriveSpaceProvider
    {
        public IReadOnlyList<DriveSpace> FixedDrives() => [];
    }
}
