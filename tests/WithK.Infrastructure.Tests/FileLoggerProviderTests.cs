using System.Text.RegularExpressions;
using Microsoft.Extensions.Logging;
using WithK.Infrastructure;
using WithK.Infrastructure.Logging;
using WithK.TestKit;

namespace WithK.Infrastructure.Tests;

public partial class FileLoggerProviderTests
{
    [GeneratedRegex(@"^\d{4}-\d{2}-\d{2}T\d{2}:\d{2}:\d{2}\.\d{3}[+-]\d{2}:\d{2} \[INF\] Teste\.Categoria: olá mundo$")]
    private static partial Regex LinePattern();

    private static string Today(FakeClock clock) => $"withk-{clock.UtcNow.ToLocalTime():yyyyMMdd}.log";

    [Fact]
    public void Writes_formatted_line_to_daily_file()
    {
        using var s = new SandboxBuilder();
        var paths = new AppDataPaths(s.PathOf("app"));
        var clock = new FakeClock();
        using (var provider = new FileLoggerProvider(paths, clock))
            provider.CreateLogger("Teste.Categoria").Log(LogLevel.Information, "olá {Alvo}", "mundo");

        var lines = File.ReadAllLines(Path.Combine(paths.Logs, Today(clock)));
        Assert.Single(lines);
        Assert.Matches(LinePattern(), lines[0]);
    }

    [Fact]
    public void Respects_minimum_level()
    {
        using var s = new SandboxBuilder();
        var paths = new AppDataPaths(s.PathOf("app"));
        var clock = new FakeClock();
        using (var provider = new FileLoggerProvider(paths, clock, LogLevel.Warning))
        {
            var logger = provider.CreateLogger("X");
            logger.Log(LogLevel.Information, "ignorada");
            logger.Log(LogLevel.Error, "registrada");
        }

        var text = File.ReadAllText(Path.Combine(paths.Logs, Today(clock)));
        Assert.DoesNotContain("ignorada", text);
        Assert.Contains("[ERR] X: registrada", text);
    }

    [Fact]
    public void Rotates_daily_and_keeps_only_recent_files_without_touching_others()
    {
        using var s = new SandboxBuilder();
        var paths = new AppDataPaths(s.PathOf("app"));
        paths.EnsureCreated();
        var foreign = Path.Combine(paths.Logs, "nao-apagar.txt");
        File.WriteAllText(foreign, "x");

        var clock = new FakeClock();
        using (var provider = new FileLoggerProvider(paths, clock))
        {
            var logger = provider.CreateLogger("X");
            for (int day = 0; day < FileLoggerProvider.RetainedFiles + 5; day++)
            {
                logger.Log(LogLevel.Information, "dia {Dia}", day);
                clock.Advance(TimeSpan.FromDays(1));
            }
        }

        var logs = Directory.GetFiles(paths.Logs, "withk-*.log");
        Assert.Equal(FileLoggerProvider.RetainedFiles, logs.Length);
        Assert.True(File.Exists(foreign));
    }

    [Fact]
    public void Logging_after_dispose_does_not_throw()
    {
        using var s = new SandboxBuilder();
        var provider = new FileLoggerProvider(new AppDataPaths(s.PathOf("app")), new FakeClock());
        var logger = provider.CreateLogger("X");
        provider.Dispose();
        logger.Log(LogLevel.Error, "depois do dispose");
    }

    [Fact]
    public void Infrastructure_registration_resolves()
    {
        var services = new Microsoft.Extensions.DependencyInjection.ServiceCollection().AddWithKInfrastructure();
        using var sp = Microsoft.Extensions.DependencyInjection.ServiceCollectionContainerBuilderExtensions
            .BuildServiceProvider(services, new Microsoft.Extensions.DependencyInjection.ServiceProviderOptions { ValidateOnBuild = true });
        Assert.NotNull(Microsoft.Extensions.DependencyInjection.ServiceProviderServiceExtensions
            .GetRequiredService<ILogger<FileLoggerProviderTests>>(sp));
    }
}
