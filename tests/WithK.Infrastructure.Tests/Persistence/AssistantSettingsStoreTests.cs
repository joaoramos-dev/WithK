using WithK.Application.Abstractions;
using WithK.Application.Assistant;
using WithK.Infrastructure.Persistence;
using WithK.TestKit;

namespace WithK.Infrastructure.Tests.Persistence;

public sealed class AssistantSettingsStoreTests : IDisposable
{
    private readonly SandboxBuilder _sandbox = new();
    private readonly AssistantSettingsStore _store;

    public AssistantSettingsStoreTests() => _store = new AssistantSettingsStore(new Paths(_sandbox.Root));

    public void Dispose() => _sandbox.Dispose();

    [Fact]
    public void Choices_come_back_and_nothing_else_is_written()
    {
        var settings = new AssistantSettings(true, AssistantService.Compatible, "modelo", "https://exemplo.com/v1");
        _store.Save(AssistantSettings.Off);
        _store.Save(settings);
        Assert.Equal(settings, _store.Load());
        Assert.Equal([_sandbox.PathOf("assistant.json")], Directory.GetFiles(_sandbox.Root));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("{}")]
    [InlineData("""{"Version":2,"Enabled":true,"Service":"Claude","Model":"m","Address":""}""")]
    [InlineData("""{"Version":1,"Enabled":true,"Service":"Desconhecido","Model":"m","Address":""}""")]
    [InlineData("""{"Version":1,"Enabled":true,"Service":"Claude","Model":null,"Address":""}""")]
    public void Missing_or_invalid_file_means_off(string? content)
    {
        if (content is not null)
            File.WriteAllText(_sandbox.PathOf("assistant.json"), content);
        Assert.Equal(AssistantSettings.Off, _store.Load());
    }

    private sealed record Paths(string Data) : IAppDataPaths
    {
        public string Root => Data;

        public string Logs => Data;

        public void EnsureCreated()
        {
        }
    }
}
