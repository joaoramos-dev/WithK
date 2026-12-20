namespace WithK.Application.Abstractions;

/// <summary>
/// Etapa 1 do pipeline (Discovery). Somente leitura por construção: a porta não expõe nenhuma operação de escrita.
/// Nunca segue junctions, links simbólicos ou pontos de montagem e não abre o conteúdo dos arquivos.
/// </summary>
public interface IFileSystemScanner
{
    /// <summary>
    /// Enumera as raízes. Cancelar encerra a enumeração com <see cref="OperationCanceledException"/>
    /// depois de liberar todos os handles.
    /// </summary>
    IAsyncEnumerable<ScanEvent> ScanAsync(ScanRequest request, CancellationToken cancellationToken = default);
}
