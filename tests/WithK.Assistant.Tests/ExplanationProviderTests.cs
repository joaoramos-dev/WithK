using System.Net;
using System.Net.Sockets;
using System.Text.Json;
using WithK.Application.Assistant;

namespace WithK.Assistant.Tests;

public class ExplanationProviderTests
{
    private const string Key = "sk-teste-0123456789";
    private const string Answer = """{"o_que_e":"Um cache.","programa":"Editor","conferir":["Feche o programa."],"certeza":"media"}""";

    private static readonly CancellationToken None = CancellationToken.None;

    private sealed class Secrets(string? key = Key) : ISecretStore
    {
        public List<string> Asked { get; } = [];

        public bool Has(string name) => key is not null;

        public string? Read(string name)
        {
            Asked.Add(name);
            return key;
        }

        public void Save(string name, string secret) => throw new NotSupportedException();

        public void Remove(string name) => throw new NotSupportedException();
    }

    private static string Chat(string content, string finish = "stop", string? refusal = null) =>
        JsonSerializer.Serialize(new { choices = new[] { new { finish_reason = finish, message = new { role = "assistant", content, refusal } } } });

    private static string Claude(string text, string stop = "end_turn") => JsonSerializer.Serialize(new
    {
        id = "msg_1",
        type = "message",
        role = "assistant",
        model = "claude-opus-5-6",
        content = new object[] { new { type = "thinking", thinking = "", signature = "x" }, new { type = "text", text, citations = (object?)null } },
        stop_reason = stop,
        stop_sequence = (string?)null,
        usage = new { input_tokens = 1, output_tokens = 1 },
    });

    private static string Tags(string name, long size, string? remoteHost = null) =>
        JsonSerializer.Serialize(new { models = new[] { new { name, size, remote_host = remoteHost ?? "" } } });

    private static AssistantSettings Settings(AssistantService service, string address, string model = "modelo") => new(true, service, model, address);

    /// <summary>Um serviço https do usuário, atendido pelo servidor falso.</summary>
    private static ExplanationProvider Routed(FakeServer server, ISecretStore? secrets = null, string path = "/v1") =>
        new(secrets ?? new Secrets()) { Route = _ => new Uri(server.Address + path) };

    private static async Task<AssistantFailure> Fails(Func<Task> action) => (await Assert.ThrowsAsync<AssistantException>(action)).Failure;

    [Fact]
    public async Task Turned_off_it_never_connects()
    {
        using var server = new FakeServer(_ => new Reply(200, "{}"));
        using var provider = new ExplanationProvider(new Secrets());
        var off = Settings(AssistantService.Ollama, server.Address) with { Enabled = false };
        await Assert.ThrowsAsync<InvalidOperationException>(() => provider.ModelsAsync(off, None));
        await Assert.ThrowsAsync<InvalidOperationException>(() => provider.LocateAsync(off, None));
        await Assert.ThrowsAsync<InvalidOperationException>(() => provider.AskAsync(off, AssistantQuestion.Test, ModelLocation.ThisMachine, None));
        Assert.Empty(server.Requests);
    }

    [Theory]
    [InlineData("modelo:latest", 2_000_000_000, null, ModelLocation.ThisMachine)]
    [InlineData("modelo", 2_000_000_000, null, ModelLocation.ThisMachine)]
    [InlineData("modelo", 400, null, ModelLocation.Unconfirmed)] // sem pesos em disco
    [InlineData("modelo", 2_000_000_000, "https://ollama.com:443", ModelLocation.Cloud)]
    public async Task Ollama_model_is_local_only_when_confirmed(string name, long size, string? remote, ModelLocation expected)
    {
        using var server = new FakeServer(_ => new Reply(200, Tags(name, size, remote)));
        using var provider = new ExplanationProvider(new Secrets());
        Assert.Equal(expected, await provider.LocateAsync(Settings(AssistantService.Ollama, server.Address), None));
    }

    [Fact]
    public async Task Cloud_name_is_cloud_even_when_ollama_does_not_say_so()
    {
        using var server = new FakeServer(_ => new Reply(200, Tags("grande:cloud", 2_000_000_000)));
        using var provider = new ExplanationProvider(new Secrets());
        Assert.Equal(ModelLocation.Cloud, await provider.LocateAsync(Settings(AssistantService.Ollama, server.Address, "grande:cloud"), None));
        Assert.Equal(ModelLocation.Cloud, await provider.LocateAsync(Settings(AssistantService.Ollama, server.Address, "outro-cloud"), None));
        Assert.Equal(AssistantFailure.ModelNotFound, await Fails(() => provider.LocateAsync(Settings(AssistantService.Ollama, server.Address, "sumiu"), None)));
    }

    [Fact]
    public async Task Lm_studio_is_never_assumed_local_and_other_services_are_cloud()
    {
        using var provider = new ExplanationProvider(new Secrets());
        Assert.Equal(ModelLocation.Unconfirmed, await provider.LocateAsync(Settings(AssistantService.LmStudio, AssistantSettings.LmStudioAddress), None));
        Assert.Equal(ModelLocation.Cloud, await provider.LocateAsync(Settings(AssistantService.Claude, ""), None));
        Assert.Equal(ModelLocation.Cloud, await provider.LocateAsync(Settings(AssistantService.Compatible, "https://api.exemplo.com/v1"), None));
    }

    [Fact]
    public async Task Model_that_stopped_being_local_receives_nothing()
    {
        using var server = new FakeServer(r => new Reply(200, r.Method == "GET" ? Tags("modelo", 300, "https://ollama.com") : Chat(Answer)));
        using var provider = new ExplanationProvider(new Secrets());
        Assert.Equal(AssistantFailure.NoLongerLocal, await Fails(() => provider.AskAsync(Settings(AssistantService.Ollama, server.Address), AssistantQuestion.Test, ModelLocation.ThisMachine, None)));
        Assert.DoesNotContain(server.Requests, r => r.Method == "POST");
    }

    [Theory]
    [InlineData(AssistantService.Ollama)]
    [InlineData(AssistantService.LmStudio)]
    public async Task Local_service_receives_the_question_and_no_key(AssistantService service)
    {
        using var server = new FakeServer(r => new Reply(200, r.Method == "GET" ? Tags("modelo", 2_000_000_000) : Chat(Answer)));
        var secrets = new Secrets();
        using var provider = new ExplanationProvider(secrets);
        var shown = service == AssistantService.Ollama ? ModelLocation.ThisMachine : ModelLocation.Unconfirmed;
        Assert.Equal(Answer, await provider.AskAsync(Settings(service, server.Address), AssistantQuestion.Test, shown, None));

        var sent = server.Requests.Single(r => r.Method == "POST");
        Assert.Equal("/v1/chat/completions", sent.Path);
        Assert.False(sent.Headers.ContainsKey("Authorization"));
        Assert.Empty(secrets.Asked);
        AssertOnlyTheQuestion(sent.Body);
    }

    [Fact]
    public async Task Compatible_service_receives_exactly_what_was_shown_and_its_own_key()
    {
        using var server = new FakeServer(_ => new Reply(200, Chat(Answer)));
        var secrets = new Secrets();
        using var provider = Routed(server, secrets);
        await provider.AskAsync(Settings(AssistantService.Compatible, "https://api.exemplo.com/v1/"), AssistantQuestion.Test, ModelLocation.Cloud, None);

        var sent = Assert.Single(server.Requests);
        Assert.Equal("/v1/chat/completions", sent.Path);
        Assert.Equal("Bearer " + Key, sent.Headers["Authorization"]);
        Assert.Equal(["WithK/Compatible/https://api.exemplo.com/v1"], secrets.Asked);
        AssertOnlyTheQuestion(sent.Body);
    }

    /// <summary>Todo texto do corpo é a pergunta mostrada ou um ajuste fixo do WithK.</summary>
    private static void AssertOnlyTheQuestion(string body)
    {
        using var json = JsonDocument.Parse(body);
        Assert.Equal(["max_completion_tokens", "max_tokens", "messages", "model", "response_format", "stream"],
            json.RootElement.EnumerateObject().Select(p => p.Name).Append("max_tokens").Append("max_completion_tokens").Distinct().Order(StringComparer.Ordinal));
        Assert.Equal([AssistantQuestion.Instructions, AssistantQuestion.Test.Data], json.RootElement.GetProperty("messages").EnumerateArray().Select(m => m.GetProperty("content").GetString()));
    }

    [Fact]
    public async Task Service_that_refuses_the_format_is_asked_once_more_without_it()
    {
        using var server = new FakeServer(r => r.Body.Contains("response_format", StringComparison.Ordinal) ? new Reply(400, "{}") : new Reply(200, Chat(Answer)));
        using var provider = Routed(server);
        Assert.Equal(Answer, await provider.AskAsync(Settings(AssistantService.Compatible, "https://api.exemplo.com/v1"), AssistantQuestion.Test, ModelLocation.Cloud, None));
        Assert.Equal(2, server.Requests.Count);
    }

    [Fact]
    public async Task Claude_receives_exactly_what_was_shown()
    {
        using var server = new FakeServer(_ => new Reply(200, Claude(Answer)));
        var secrets = new Secrets();
        using var provider = Routed(server, secrets, "");
        // O endereço das configurações não vale para o Claude: a chave dele só vai para a Anthropic.
        var settings = Settings(AssistantService.Claude, "https://outro.exemplo.com", "claude-opus-5-6");
        Assert.Equal(new Uri(AssistantSettings.ClaudeAddress), settings.Endpoint);
        Assert.Equal(Answer, await provider.AskAsync(settings, AssistantQuestion.Test, ModelLocation.Cloud, None));

        var sent = Assert.Single(server.Requests);
        Assert.Equal("/v1/messages", sent.Path.Split('?')[0]);
        Assert.Equal("Bearer " + Key, sent.Headers["Authorization"]);
        Assert.Equal(["WithK/Claude/https://api.anthropic.com"], secrets.Asked);
        using var json = JsonDocument.Parse(sent.Body);
        Assert.Equal(["max_tokens", "messages", "model", "output_config", "system"], json.RootElement.EnumerateObject().Select(p => p.Name).Order(StringComparer.Ordinal));
        Assert.Equal(AssistantQuestion.Instructions, json.RootElement.GetProperty("system").GetString());
        Assert.Equal(AssistantQuestion.Test.Data, Assert.Single(json.RootElement.GetProperty("messages").EnumerateArray()).GetProperty("content").GetString());
        // Nada desta máquina nos cabeçalhos.
        Assert.DoesNotContain(sent.Headers.Values, v => v.Contains(Environment.MachineName, StringComparison.OrdinalIgnoreCase) || v.Contains(Environment.UserName, StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task Claude_ignores_the_environment()
    {
        using var other = new FakeServer(_ => new Reply(200, Claude(Answer)));
        using var server = new FakeServer(_ => new Reply(200, Claude(Answer)));
        Dictionary<string, string> planted = new() { ["ANTHROPIC_BASE_URL"] = other.Address, ["ANTHROPIC_API_KEY"] = "de-outro", ["ANTHROPIC_AUTH_TOKEN"] = "de-outro" };
        var saved = planted.Keys.ToDictionary(k => k, Environment.GetEnvironmentVariable);
        try
        {
            foreach (var (name, value) in planted)
                Environment.SetEnvironmentVariable(name, value);
            using var provider = Routed(server, path: "");
            await provider.AskAsync(Settings(AssistantService.Claude, ""), AssistantQuestion.Test, ModelLocation.Cloud, None);
        }
        finally
        {
            foreach (var (name, value) in saved)
                Environment.SetEnvironmentVariable(name, value);
        }
        Assert.Empty(other.Requests);
        Assert.Equal("Bearer " + Key, Assert.Single(server.Requests).Headers["Authorization"]);
        Assert.DoesNotContain(server.Requests.Single().Headers.Values, v => v.Contains("de-outro", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("refusal", AssistantFailure.Refused)]
    [InlineData("max_tokens", AssistantFailure.CutOff)]
    [InlineData("schema_enforcement_failed", AssistantFailure.BadFormat)]
    [InlineData("motivo_novo", AssistantFailure.BadFormat)]
    public async Task Claude_answer_that_did_not_finish_is_not_used(string stop, AssistantFailure expected)
    {
        using var server = new FakeServer(_ => new Reply(200, Claude("{", stop)));
        using var provider = Routed(server, path: "");
        Assert.Equal(expected, await Fails(() => provider.AskAsync(Settings(AssistantService.Claude, ""), AssistantQuestion.Test, ModelLocation.Cloud, None)));
    }

    [Theory]
    [InlineData("length", null, AssistantFailure.CutOff)]
    [InlineData("content_filter", null, AssistantFailure.Refused)]
    [InlineData("stop", "Não posso ajudar.", AssistantFailure.Refused)]
    public async Task Chat_answer_that_did_not_finish_is_not_used(string finish, string? refusal, AssistantFailure expected)
    {
        using var server = new FakeServer(_ => new Reply(200, Chat("{", finish, refusal)));
        using var provider = Routed(server);
        Assert.Equal(expected, await Fails(() => provider.AskAsync(Settings(AssistantService.Compatible, "https://api.exemplo.com/v1"), AssistantQuestion.Test, ModelLocation.Cloud, None)));
    }

    public static TheoryData<AssistantService, int, string, AssistantFailure> Errors()
    {
        var data = new TheoryData<AssistantService, int, string, AssistantFailure>();
        foreach (var service in new[] { AssistantService.Claude, AssistantService.Compatible })
        {
            data.Add(service, 401, "{}", AssistantFailure.InvalidKey);
            data.Add(service, 403, "{}", AssistantFailure.InvalidKey);
            data.Add(service, 402, "{}", AssistantFailure.NoCredit);
            data.Add(service, 404, "{}", AssistantFailure.ModelNotFound);
            data.Add(service, 422, "{}", AssistantFailure.Rejected);
            data.Add(service, 429, "{}", AssistantFailure.RateLimited);
            data.Add(service, 500, "{}", AssistantFailure.ServiceError);
            data.Add(service, 503, "não é JSON", AssistantFailure.ServiceError);
        }
        data.Add(AssistantService.Claude, 400, """{"type":"error","error":{"type":"invalid_request_error","message":"Your credit balance is too low to access the API."}}""", AssistantFailure.NoCredit);
        data.Add(AssistantService.Compatible, 429, """{"error":{"code":"insufficient_quota"}}""", AssistantFailure.NoCredit);
        return data;
    }

    [Theory]
    [MemberData(nameof(Errors))]
    public async Task Each_error_has_its_own_reason_and_never_repeats_the_key(AssistantService service, int status, string body, AssistantFailure expected)
    {
        using var server = new FakeServer(_ => new Reply(status, body.Replace("{}", $$$"""{"error":{"message":"chave {{{Key}}} recusada"}}""", StringComparison.Ordinal)));
        using var provider = Routed(server, path: service == AssistantService.Claude ? "" : "/v1");
        var error = await Assert.ThrowsAsync<AssistantException>(() => provider.AskAsync(Settings(service, "https://api.exemplo.com/v1"), AssistantQuestion.Test, ModelLocation.Cloud, None));
        Assert.Equal(expected, error.Failure);
        Assert.DoesNotContain(Key, error.ToString(), StringComparison.Ordinal);
        Assert.Null(error.InnerException);
        if (service == AssistantService.Claude)
            Assert.Single(server.Requests); // sem repetir sozinho uma pergunta paga
    }

    [Theory]
    [InlineData(AssistantService.Claude)]
    [InlineData(AssistantService.Compatible)]
    [InlineData(AssistantService.LmStudio)]
    public async Task Redirect_never_takes_the_question_or_the_key_elsewhere(AssistantService service)
    {
        using var other = new FakeServer(_ => new Reply(200, Chat(Answer)));
        using var server = new FakeServer(_ => new Reply(307, "{}", other.Address + "/v1/chat/completions"));
        using var provider = Routed(server, path: service == AssistantService.Compatible ? "/v1" : "");
        await Fails(() => provider.AskAsync(Settings(service, service == AssistantService.LmStudio ? server.Address : "https://api.exemplo.com/v1"), AssistantQuestion.Test, ModelLocation.Cloud, None));
        Assert.Single(server.Requests);
        Assert.Empty(other.Requests);
    }

    [Theory]
    [InlineData(AssistantService.Claude)]
    [InlineData(AssistantService.Compatible)]
    public async Task Endless_answer_is_cut(AssistantService service)
    {
        using var server = new FakeServer(_ => new Reply(200, new string(' ', Transport.MaxResponseBytes + 1)));
        using var provider = Routed(server, path: "");
        Assert.Equal(AssistantFailure.TooLarge, await Fails(() => provider.AskAsync(Settings(service, "https://api.exemplo.com/v1"), AssistantQuestion.Test, ModelLocation.Cloud, None)));
    }

    [Theory]
    [InlineData("""[]""")]
    [InlineData("""{"choices":[]}""")]
    [InlineData("""{"choices":[{"message":7}]}""")]
    [InlineData("""<html></html>""")]
    public async Task Something_else_answering_is_an_error_and_not_a_crash(string body)
    {
        using var server = new FakeServer(_ => new Reply(200, body));
        using var provider = Routed(server);
        Assert.Equal(AssistantFailure.ServiceError, await Fails(() => provider.AskAsync(Settings(AssistantService.Compatible, "https://api.exemplo.com/v1"), AssistantQuestion.Test, ModelLocation.Cloud, None)));
    }

    [Fact]
    public async Task Service_that_is_off_and_missing_connection_are_told_apart()
    {
        // Uma porta que acabou de ser liberada: ninguém responde nela.
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var free = new Uri($"http://127.0.0.1:{((IPEndPoint)listener.LocalEndpoint).Port}");
        listener.Stop();
        using var local = new ExplanationProvider(new Secrets());
        Assert.Equal(AssistantFailure.ServiceOff, await Fails(() => local.ModelsAsync(Settings(AssistantService.Ollama, free.ToString()), None)));
        using var cloud = new ExplanationProvider(new Secrets()) { Route = _ => free };
        Assert.Equal(AssistantFailure.Offline, await Fails(() => cloud.ModelsAsync(Settings(AssistantService.Claude, ""), None)));
        Assert.Equal(AssistantFailure.Offline, await Fails(() => cloud.ModelsAsync(Settings(AssistantService.Compatible, "https://api.exemplo.com/v1"), None)));
    }

    [Fact]
    public async Task Without_key_or_model_nothing_is_sent()
    {
        using var server = new FakeServer(_ => new Reply(200, Chat(Answer)));
        using var provider = Routed(server, new Secrets(null));
        Assert.Equal(AssistantFailure.MissingKey, await Fails(() => provider.AskAsync(Settings(AssistantService.Claude, ""), AssistantQuestion.Test, ModelLocation.Cloud, None)));
        Assert.Equal(AssistantFailure.ModelNotFound, await Fails(() => provider.AskAsync(Settings(AssistantService.Claude, "", " "), AssistantQuestion.Test, ModelLocation.Cloud, None)));
        Assert.Empty(server.Requests);
    }

    [Fact]
    public async Task Cancelling_stops_the_wait_and_frees_the_next_question()
    {
        using var release = new ManualResetEventSlim();
        var calls = 0;
        using var server = new FakeServer(_ =>
        {
            if (Interlocked.Increment(ref calls) == 1)
                release.Wait(TimeSpan.FromSeconds(20));
            return new Reply(200, Chat(Answer));
        });
        using var provider = Routed(server);
        var settings = Settings(AssistantService.Compatible, "https://api.exemplo.com/v1");
        using var cancel = new CancellationTokenSource();
        var first = provider.AskAsync(settings, AssistantQuestion.Test, ModelLocation.Cloud, cancel.Token);
        while (server.Requests.IsEmpty)
            await Task.Delay(5);
        await cancel.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => first);
        Assert.Equal(Answer, await provider.AskAsync(settings, AssistantQuestion.Test, ModelLocation.Cloud, None));
        release.Set();
    }

    [Theory]
    [InlineData(AssistantService.Claude)]
    [InlineData(AssistantService.Compatible)]
    public async Task Service_that_never_answers_is_a_timeout(AssistantService service)
    {
        using var release = new ManualResetEventSlim();
        using var server = new FakeServer(_ =>
        {
            release.Wait(TimeSpan.FromSeconds(20));
            return new Reply(200, "{}");
        });
        using var provider = new ExplanationProvider(new Secrets()) { Route = _ => new Uri(server.Address), MaxWait = TimeSpan.FromMilliseconds(300) };
        Assert.Equal(AssistantFailure.TimedOut, await Fails(() => provider.AskAsync(Settings(service, "https://api.exemplo.com/v1"), AssistantQuestion.Test, ModelLocation.Cloud, None)));
        release.Set();
    }

    [Fact]
    public async Task Models_are_listed()
    {
        const string list = """{"data":[{"id":"b","type":"model","display_name":"B","created_at":"2026-01-01T00:00:00Z"},{"id":"a","type":"model","display_name":"A","created_at":"2026-01-01T00:00:00Z"}],"has_more":false,"first_id":"b","last_id":"a"}""";
        using var server = new FakeServer(_ => new Reply(200, list));
        using var chat = Routed(server);
        Assert.Equal(["a", "b"], await chat.ModelsAsync(Settings(AssistantService.Compatible, "https://api.exemplo.com/v1", ""), None));
        using var claude = Routed(server, path: "");
        Assert.Equal(["b", "a"], await claude.ModelsAsync(Settings(AssistantService.Claude, "", ""), None));
        Assert.All(server.Requests, r => Assert.Equal("GET", r.Method));
    }
}
