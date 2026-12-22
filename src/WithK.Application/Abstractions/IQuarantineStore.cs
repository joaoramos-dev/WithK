using WithK.Domain.Cleanup;

namespace WithK.Application.Abstractions;

/// <summary>Pasta de quarentena de cada volume, com acesso só para o usuário, o sistema e administradores.</summary>
public interface IQuarantineStore
{
    /// <summary>Confere se a quarentena pode ser usada neste volume, sem criar nada. Null se pode.</summary>
    RemovalRefusal? Check(string volumeRoot);

    /// <exception cref="IOException">Não foi possível criar, ou o que existe não é seguro.</exception>
    /// <exception cref="UnauthorizedAccessException">Sem permissão.</exception>
    IQuarantineFolder Create(string volumeRoot, string operationId);

    /// <summary>Recria a pasta de origem para um arquivo voltar. Falso se não der, ou se o caminho agora passa por um link.</summary>
    bool PrepareReturn(string directory);

    /// <summary>
    /// As pastas de operação deste usuário no volume, sem alterar nada. Vazio se não há quarentena; null se o volume
    /// não está disponível ou a quarentena não é segura.
    /// </summary>
    IReadOnlyList<QuarantinedFolder>? List(string volumeRoot);

    /// <summary>O que o manifesto da operação diz. Vazio se não existe ou não pode ser lido.</summary>
    IReadOnlyList<OperationEntry> ReadManifest(string volumeRoot, string operationId);

    /// <summary>O caminho é o de um arquivo desta operação na quarentena deste usuário. Não olha o disco.</summary>
    bool IsOwn(string path, string operationId);

    /// <summary>A pasta onde o arquivo estaria existe agora. Sem isso, a ausência dele não quer dizer que foi apagado.</summary>
    bool IsReachable(string path);

    /// <summary>Remove a pasta da operação, só se dentro dela resta apenas o manifesto do WithK. Falhar não tem consequência.</summary>
    void RemoveIfEmpty(string volumeRoot, string operationId);
}

/// <param name="Files">Caminho e tamanho de cada arquivo guardado, sem o manifesto.</param>
public sealed record QuarantinedFolder(string OperationId, IReadOnlyDictionary<string, long> Files);

/// <summary>Pasta de uma operação, com o próprio manifesto: a origem dos arquivos não depende só do registro do WithK.</summary>
public interface IQuarantineFolder : IDisposable
{
    string PathFor(int number);

    /// <summary>Grava no manifesto, forçando a escrita no disco.</summary>
    void Record(OperationEntry entry);
}
