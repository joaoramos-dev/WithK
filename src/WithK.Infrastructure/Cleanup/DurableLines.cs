using System.Text.Json;
using System.Text.Json.Serialization;

namespace WithK.Infrastructure.Cleanup;

/// <summary>
/// Arquivo de linhas JSON que só cresce. Cada linha chega ao disco antes de a escrita voltar. Uma queda no meio pode
/// cortar a última linha: quem continua o arquivo começa uma nova, e quem lê ignora a cortada.
/// </summary>
internal sealed class DurableLines : IDisposable
{
    internal static readonly JsonSerializerOptions Options = new()
    {
        Converters = { new JsonStringEnumConverter(allowIntegerValues: false) },
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        RespectNullableAnnotations = true,
        IgnoreReadOnlyProperties = true,
    };

    private readonly FileStream _stream;

    public DurableLines(string path)
    {
        _stream = new FileStream(path, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.Read);
        if (_stream.Length == 0)
            return;
        _stream.Position = _stream.Length - 1;
        var last = _stream.ReadByte();
        _stream.Position = _stream.Length;
        if (last != '\n')
            _stream.WriteByte((byte)'\n');
    }

    public void Write<T>(T line)
    {
        _stream.Write([.. JsonSerializer.SerializeToUtf8Bytes(line, Options), (byte)'\n']);
        _stream.Flush(flushToDisk: true);
    }

    public void Dispose() => _stream.Dispose();
}
