using Microsoft.Extensions.Logging;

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
}
