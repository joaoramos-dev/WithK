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
}

/// <summary>Pasta de uma operação, com o próprio manifesto: a origem dos arquivos não depende só do registro do WithK.</summary>
public interface IQuarantineFolder : IDisposable
{
    string PathFor(int number);

    /// <summary>Grava no manifesto, forçando a escrita no disco.</summary>
    void Record(OperationEntry entry);
}
