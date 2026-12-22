using Microsoft.Extensions.Logging;
using WithK.Domain.Cleanup;

namespace WithK.App;

/// <summary>Mensagens de log do shell, geradas em tempo de compilação (sem custo quando desabilitadas).</summary>
internal static partial class AppLog
{
    [LoggerMessage(EventId = 1, Level = LogLevel.Information, Message = "WithK {Version} iniciado (processo {Pid}, elevado: {Elevated})")]
    public static partial void Started(ILogger logger, string version, int pid, bool elevated);

    [LoggerMessage(EventId = 2, Level = LogLevel.Information, Message = "WithK encerrado (código {Code})")]
    public static partial void Stopped(ILogger logger, int code);

    [LoggerMessage(EventId = 10, Level = LogLevel.Critical, Message = "Exceção não tratada (terminando: {Terminating})")]
    public static partial void Unhandled(ILogger logger, Exception? exception, bool terminating);

    [LoggerMessage(EventId = 11, Level = LogLevel.Error, Message = "Exceção de tarefa não observada")]
    public static partial void UnobservedTask(ILogger logger, Exception exception);

    [LoggerMessage(EventId = 12, Level = LogLevel.Error, Message = "Exceção não tratada na interface")]
    public static partial void UiException(ILogger logger, Exception exception);

    [LoggerMessage(EventId = 20, Level = LogLevel.Error, Message = "A análise falhou")]
    public static partial void AnalysisFailed(ILogger logger, Exception exception);

    [LoggerMessage(EventId = 21, Level = LogLevel.Warning, Message = "O resumo da análise não foi gravado")]
    public static partial void SummaryNotSaved(ILogger logger, Exception exception);

    [LoggerMessage(EventId = 30, Level = LogLevel.Information, Message = "Remoção {Id} confirmada: {Files} arquivos, {Bytes} bytes")]
    public static partial void RemovalStarted(ILogger logger, string id, int files, long bytes);

    [LoggerMessage(EventId = 31, Level = LogLevel.Information, Message = "Remoção {Id} terminou ({Status}): {Moved} de {Files} arquivos na quarentena")]
    public static partial void RemovalFinished(ILogger logger, string id, OperationStatus status, int moved, int files);

    [LoggerMessage(EventId = 32, Level = LogLevel.Information, Message = "Remoção {Id} desfeita: {Restored} de {Files} arquivos no local de origem")]
    public static partial void RestoreFinished(ILogger logger, string id, int restored, int files);

    [LoggerMessage(EventId = 33, Level = LogLevel.Warning, Message = "{Count} operações interrompidas foram conferidas")]
    public static partial void OperationsRecovered(ILogger logger, int count);

    [LoggerMessage(EventId = 34, Level = LogLevel.Error, Message = "A operação falhou")]
    public static partial void OperationFailed(ILogger logger, Exception exception);

    [LoggerMessage(EventId = 35, Level = LogLevel.Information, Message = "Itens devolvidos da quarentena: {Restored} de {Files} arquivos")]
    public static partial void ItemsRestored(ILogger logger, int restored, int files);

    [LoggerMessage(EventId = 36, Level = LogLevel.Information, Message = "Exclusão definitiva confirmada: {Items} itens, {Files} arquivos, {Bytes} bytes")]
    public static partial void PurgeStarted(ILogger logger, int items, int files, long bytes);

    [LoggerMessage(EventId = 37, Level = LogLevel.Information, Message = "Exclusão definitiva terminou: {Deleted} de {Files} arquivos")]
    public static partial void PurgeFinished(ILogger logger, int deleted, int files);
}
