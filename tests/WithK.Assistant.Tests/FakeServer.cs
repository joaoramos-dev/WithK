using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using System.Text;

namespace WithK.Assistant.Tests;

internal sealed record Received(string Method, string Path, IReadOnlyDictionary<string, string> Headers, string Body);

internal sealed record Reply(int Status, string Body, string? Location = null);

/// <summary>Servidor HTTP mínimo em 127.0.0.1, em uma porta livre. Nenhum teste fala com um serviço real.</summary>
internal sealed class FakeServer : IDisposable
{
    private readonly TcpListener _listener = new(IPAddress.Loopback, 0);
    private readonly Func<Received, Reply> _answer;
    private readonly CancellationTokenSource _stop = new();

    public FakeServer(Func<Received, Reply> answer)
    {
        _answer = answer;
        _listener.Start();
        _ = AcceptAsync();
    }

    public string Address => $"http://127.0.0.1:{((IPEndPoint)_listener.LocalEndpoint).Port}";

    public ConcurrentQueue<Received> Requests { get; } = new();

    public void Dispose()
    {
        _stop.Cancel();
        _listener.Stop();
        _stop.Dispose();
    }

    private async Task AcceptAsync()
    {
        try
        {
            while (true)
                {
                var client = await _listener.AcceptTcpClientAsync(_stop.Token);
                _ = Task.Run(() => ServeAsync(client));
            }
        }
        catch (Exception ex) when (ex is OperationCanceledException or SocketException or ObjectDisposedException)
        {
            // Fim do teste.
        }
    }

    private async Task ServeAsync(TcpClient client)
    {
        using (client)
        {
            try
            {
                var stream = client.GetStream();
                var bytes = new List<byte>();
                var buffer = new byte[8192];
                int end;
                while ((end = HeaderEnd(bytes)) < 0)
                {
                    var read = await stream.ReadAsync(buffer);
                    if (read == 0)
                        return;
                    bytes.AddRange(buffer.AsSpan(0, read));
                }
                var lines = Encoding.ASCII.GetString([.. bytes.Take(end)]).Split("\r\n");
                var headers = lines.Skip(1).Select(l => l.Split(':', 2)).ToDictionary(p => p[0].Trim(), p => p[1].Trim(), StringComparer.OrdinalIgnoreCase);
                var length = headers.TryGetValue("Content-Length", out var l) ? int.Parse(l, System.Globalization.CultureInfo.InvariantCulture) : 0;
                while (bytes.Count < end + 4 + length)
                {
                    var read = await stream.ReadAsync(buffer);
                    if (read == 0)
                        return;
                    bytes.AddRange(buffer.AsSpan(0, read));
                }
                var first = lines[0].Split(' ');
                var received = new Received(first[0], first[1], headers, Encoding.UTF8.GetString([.. bytes.Skip(end + 4).Take(length)]));
                Requests.Enqueue(received);
                var reply = _answer(received);
                var body = Encoding.UTF8.GetBytes(reply.Body);
                var head = $"HTTP/1.1 {reply.Status} X\r\nContent-Type: application/json\r\nContent-Length: {body.Length}\r\nConnection: close\r\n{(reply.Location is null ? "" : $"Location: {reply.Location}\r\n")}\r\n";
                await stream.WriteAsync(Encoding.ASCII.GetBytes(head));
                await stream.WriteAsync(body);
            }
            catch (Exception ex) when (ex is IOException or SocketException or ObjectDisposedException)
            {
                // O cliente desistiu, como no teste de cancelamento.
            }
        }
    }

    private static int HeaderEnd(List<byte> bytes)
    {
        for (var i = 0; i + 3 < bytes.Count; i++)
        {
            if (bytes[i] == 13 && bytes[i + 1] == 10 && bytes[i + 2] == 13 && bytes[i + 3] == 10)
                return i;
        }
        return -1;
    }
}
