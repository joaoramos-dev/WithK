using WithK.Domain.Classification;

namespace WithK.Application.Abstractions;

/// <summary>
/// Diz se algum processo mantém o arquivo aberto. Somente leitura: não abre o conteúdo, não bloqueia outros
/// programas e não altera nada no Windows. O resultado é uma foto; a remoção precisa verificar de novo.
/// </summary>
public interface IFileUsageProbe
{
    FileUsage Check(string path);
}
