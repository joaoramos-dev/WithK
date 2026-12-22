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

    /// <summary>Lê mesmo enquanto outra janela do WithK escreve. Uma linha cortada por uma queda é ignorada.</summary>
    public static IEnumerable<T> Read<T>(string path)
        where T : class
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 0, FileOptions.SequentialScan);
        var buffer = new byte[1 << 17];
        var used = 0;
        while (true)
        {
            var read = stream.Read(buffer, used, buffer.Length - used);
            used += read;
            var start = 0;
            // A última linha pode não ter o fim gravado: também é tentada, e ignorada se estiver cortada.
            while (start < used)
            {
                var end = Array.IndexOf(buffer, (byte)'\n', start, used - start);
                if (end < 0 && read > 0)
                    break;
                if (end < 0)
                    end = used;
                if (Parse<T>(buffer.AsSpan(start, end - start)) is { } line)
                    yield return line;
                start = Math.Min(end + 1, used);
            }
            if (read == 0)
                yield break;
            Buffer.BlockCopy(buffer, start, buffer, 0, used - start);
            used -= start;
            if (used == buffer.Length)
                Array.Resize(ref buffer, buffer.Length * 2);
        }
    }

    private static T? Parse<T>(ReadOnlySpan<byte> line)
        where T : class
    {
        try
        {
            return line.IsEmpty ? null : JsonSerializer.Deserialize<T>(line, Options);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    public void Dispose() => _stream.Dispose();
}
