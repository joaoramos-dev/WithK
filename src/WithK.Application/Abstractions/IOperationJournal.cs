using WithK.Domain.Cleanup;

namespace WithK.Application.Abstractions;

/// <summary>
/// Registro das operações, na pasta do WithK. Cada arquivo tem a intenção gravada antes de ser movido e o resultado
/// gravado depois: uma queda no meio deixa rastro suficiente para saber o que aconteceu.
/// </summary>
public interface IOperationJournal
{
    /// <summary>Garante uma operação por vez, mesmo com duas janelas do WithK abertas. Null se já há outra.</summary>
    IDisposable? TryLock();

    IOperationLog Create(string id, DateTimeOffset startedUtc);

    /// <summary>
    /// Grava de uma vez um registro reconstruído. Ou ele existe inteiro, ou não existe: pela metade, os arquivos que
    /// faltassem nele deixariam de poder ser devolvidos.
    /// </summary>
    void Import(OperationRecord record);

    /// <summary>Continua o registro de uma operação existente.</summary>
    IOperationLog Append(string id);

    /// <summary>Da mais recente para a mais antiga.</summary>
    IReadOnlyList<string> List();

    /// <summary>Null se o registro não existe ou não pode ser lido.</summary>
    OperationRecord? Load(string id);
}

/// <summary>Toda escrita é forçada no disco antes de voltar. Lança <see cref="IOException"/> se não puder garantir.</summary>
public interface IOperationLog : IDisposable
{
    void Write(OperationEntry entry);

    void Write(OperationStatus status);
}
