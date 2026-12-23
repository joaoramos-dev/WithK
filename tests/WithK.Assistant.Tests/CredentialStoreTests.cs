using WithK.Application.Assistant;

namespace WithK.Assistant.Tests;

/// <summary>Gerenciador de Credenciais real, com um nome próprio de cada teste, removido no fim.</summary>
public sealed class CredentialStoreTests : IDisposable
{
    private readonly string _name = "WithK/Teste/" + Guid.NewGuid().ToString("N");
    private readonly CredentialStore _store = new();

    public void Dispose() => _store.Remove(_name);

    [Fact]
    public void Key_is_saved_replaced_and_removed()
    {
        Assert.False(_store.Has(_name));
        _store.Save(_name, "chave-1");
        Assert.Equal("chave-1", _store.Read(_name));
        _store.Save(_name, "chave-2");
        Assert.Equal("chave-2", _store.Read(_name));
        _store.Remove(_name);
        Assert.Null(_store.Read(_name));
        _store.Remove(_name); // remover de novo não é erro
    }

    [Theory]
    [InlineData("")]
    [InlineData("com espaço")]
    [InlineData("quebra\r\nX-Outro: 1")]
    [InlineData("acentuação")]
    public void Badly_copied_key_is_refused(string key)
    {
        Assert.Equal(AssistantFailure.InvalidKey, Assert.Throws<AssistantException>(() => _store.Save(_name, key)).Failure);
        Assert.False(_store.Has(_name));
    }

    [Theory]
    [InlineData("Outro/programa")]
    [InlineData("WithK/")]
    public void Credentials_of_other_programs_are_out_of_reach(string name)
    {
        Assert.Throws<ArgumentException>(() => _store.Read(name));
        Assert.Throws<ArgumentException>(() => _store.Remove(name));
        Assert.Throws<ArgumentException>(() => _store.Save(name, "x"));
    }
}
