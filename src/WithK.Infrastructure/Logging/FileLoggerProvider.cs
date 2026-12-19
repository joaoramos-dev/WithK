using System.Globalization;
using System.Text;
using Microsoft.Extensions.Logging;
using WithK.Application.Abstractions;

namespace WithK.Infrastructure.Logging;

/// <summary>
/// Log de diagnóstico em arquivo texto, um arquivo por dia (withk-yyyyMMdd.log).
/// Mantém os <see cref="RetainedFiles"/> mais recentes e limita o tamanho diário.
/// Não substitui o histórico auditável de operações (Fase 10).
/// </summary>
public sealed class FileLoggerProvider : ILoggerProvider
{
    public const int RetainedFiles = 14;
    public const long MaxBytesPerDay = 20L * 1024 * 1024;
    private const string Prefix = "withk-";

    private readonly string _directory;
    private readonly IClock _clock;
    private readonly LogLevel _minLevel;
    private readonly Lock _gate = new();
    private StreamWriter? _writer;
    private DateOnly _currentDay;
    private bool _capNoticeWritten;
    private bool _disposed;

    public FileLoggerProvider(IAppDataPaths paths, IClock clock, LogLevel minLevel = LogLevel.Information)
    {
        ArgumentNullException.ThrowIfNull(paths);
        _directory = paths.Logs;
        _clock = clock;
        _minLevel = minLevel;
    }

    public ILogger CreateLogger(string categoryName) => new FileLogger(this, categoryName);

    internal bool IsEnabled(LogLevel level) => level != LogLevel.None && level >= _minLevel && !_disposed;

    internal void Write(LogLevel level, string category, string message, Exception? exception)
    {
        var now = _clock.UtcNow.ToLocalTime();
        var sb = new StringBuilder(128)
            .Append(now.ToString("yyyy-MM-ddTHH:mm:ss.fffzzz", CultureInfo.InvariantCulture))
            .Append(" [").Append(Abbrev(level)).Append("] ")
            .Append(category).Append(": ")
            .Append(message.ReplaceLineEndings(" "));
        if (exception != null)
            sb.Append(Environment.NewLine).Append(exception);

        lock (_gate)
        {
            if (_disposed)
                return;
            try
            {
                var writer = EnsureWriter(DateOnly.FromDateTime(now.DateTime));
                if (writer.BaseStream.Length >= MaxBytesPerDay)
                {
                    if (!_capNoticeWritten)
                    {
                        writer.WriteLine(now.ToString("yyyy-MM-ddTHH:mm:ss.fffzzz", CultureInfo.InvariantCulture) +
                                         " [WRN] WithK.Logging: limite diário de log atingido; novas entradas descartadas até amanhã.");
                        _capNoticeWritten = true;
                    }
                    return;
                }
                writer.WriteLine(sb.ToString());
            }
            catch (IOException)
            {
                // Log é melhor esforço: falha de disco não pode derrubar a aplicação.
            }
            catch (UnauthorizedAccessException)
            {
                // Idem: sem permissão na pasta de logs, segue sem log em arquivo.
            }
        }
    }

    private StreamWriter EnsureWriter(DateOnly day)
    {
        if (_writer != null && day == _currentDay)
            return _writer;

        _writer?.Dispose();
        Directory.CreateDirectory(_directory);
        var path = Path.Combine(_directory, string.Create(CultureInfo.InvariantCulture, $"{Prefix}{day:yyyyMMdd}.log"));
        var stream = new FileStream(path, FileMode.Append, FileAccess.Write, FileShare.ReadWrite | FileShare.Delete);
        _writer = new StreamWriter(stream, new UTF8Encoding(false)) { AutoFlush = true };
        _currentDay = day;
        _capNoticeWritten = false;
        PruneOldFiles();
        return _writer;
    }

    /// <summary>Remove apenas arquivos withk-*.log antigos desta pasta de logs; nunca segue links.</summary>
    private void PruneOldFiles()
    {
        try
        {
            var old = new DirectoryInfo(_directory)
                .EnumerateFiles(Prefix + "*.log", SearchOption.TopDirectoryOnly)
                .Where(f => (f.Attributes & FileAttributes.ReparsePoint) == 0)
                .OrderByDescending(f => f.Name, StringComparer.Ordinal)
                .Skip(RetainedFiles)
                .ToList();
            foreach (var f in old)
                f.Delete();
        }
        catch (IOException)
        {
            // Limpeza de logs antigos é melhor esforço.
        }
        catch (UnauthorizedAccessException)
        {
            // Idem.
        }
    }

    private static string Abbrev(LogLevel level) => level switch
    {
        LogLevel.Trace => "TRC",
        LogLevel.Debug => "DBG",
        LogLevel.Information => "INF",
        LogLevel.Warning => "WRN",
        LogLevel.Error => "ERR",
        LogLevel.Critical => "CRT",
        _ => "???",
    };

    public void Dispose()
    {
        lock (_gate)
        {
            _disposed = true;
            _writer?.Dispose();
            _writer = null;
        }
    }

    private sealed class FileLogger(FileLoggerProvider provider, string category) : ILogger
    {
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => provider.IsEnabled(logLevel);

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception,
            Func<TState, Exception?, string> formatter)
        {
            ArgumentNullException.ThrowIfNull(formatter);
            if (!IsEnabled(logLevel))
                return;
            provider.Write(logLevel, category, formatter(state, exception), exception);
        }
    }
}
