namespace WithK.Application.Abstractions;

public interface IFileRevealer
{
    /// <summary>
    /// Mostra o item selecionado na pasta dele, no Explorer. Nunca abre nem executa o item.
    /// Devolve falso se ele não existe mais ou se o Windows recusou.
    /// </summary>
    Task<bool> RevealAsync(string path);
}
