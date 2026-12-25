using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;

// An HTTP feed of the local session for an agent on this PC, off unless Game_POE2_AGENT_FEED_PORT is set:
//   GET /health             the server's name and whether a player is in the world
//   GET /state?radius=100   the player, monsters, ground items, exits, objects, chests and quests
//   GET /map?radius=40      the walkable cells round the player
//   GET /areas              the areas the server has and which are next to each
//   POST /act               the headless player's input (Game_POE2_HEADLESS=1, Program.Poe2Headless.cs); no other session has it
// It listens on 127.0.0.1 only, and a session with a client is read-only here. A plain TcpListener, as the Gateway's
// own: HttpListener can need a URL reservation on Windows.
internal sealed class Poe2AgentFeed : IAsyncDisposable
{
    internal sealed record Source(Func<double, AgentSnapshot?> State, Func<int, AgentMap?> Map, Func<Poe2AgentCommand, string?>? Act = null);

    const int RequestCap = 8 * 1024;
    public const int DefaultRadius = 100, MaximumRadius = 1000, DefaultMapRadius = 40, MaximumMapRadius = 150;
    static readonly TimeSpan RequestTimeout = TimeSpan.FromSeconds(5);
    static readonly JsonSerializerOptions Json = new() { PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower };

    // The newest session: an area change opens the next connection before the last one has finished its saves.
    static Source? _current;
    public static void Attach(Source source) => Volatile.Write(ref _current, source);
    public static void Detach(Source source) => Interlocked.CompareExchange(ref _current, null, source);

    readonly TcpListener _listener;
    readonly CancellationTokenSource _stop;
    readonly SemaphoreSlim _slots = new(8);
    readonly Task _loop;

    public int Port { get; }

    public static Poe2AgentFeed? StartFromEnvironment(CancellationToken stop)
    {
        if (Environment.GetEnvironmentVariable("Game_POE2_AGENT_FEED_PORT") is not { Length: > 0 } text) return null;
        if (!int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out int port) || port is < 1 or > 65535)
        {
            Console.Error.WriteLine($"[gateway] agent feed: Game_POE2_AGENT_FEED_PORT '{text}' is not a port, feed off");
            return null;
        }
        try
        {
            var feed = new Poe2AgentFeed(port, stop);
            Console.WriteLine($"[gateway] agent feed: http://127.0.0.1:{feed.Port}/state");
            return feed;
        }
        catch (SocketException e)
        {
            Console.Error.WriteLine($"[gateway] agent feed: port {port} not opened ({e.Message}), feed off");
            return null;
        }
    }

    internal Poe2AgentFeed(int port, CancellationToken stop)
    {
        _listener = new(IPAddress.Loopback, port);
        _listener.Start();
        Port = ((IPEndPoint)_listener.LocalEndpoint).Port;
        _stop = CancellationTokenSource.CreateLinkedTokenSource(stop);
        _loop = Task.Run(Accept);
    }

    async Task Accept()
    {
        while (!_stop.IsCancellationRequested)
        {
            try
            {
                await _slots.WaitAsync(_stop.Token);
                TcpClient client;
                try { client = await _listener.AcceptTcpClientAsync(_stop.Token); }
                catch { _slots.Release(); throw; }
                _ = Serve(client);
            }
            catch (OperationCanceledException) { return; }
            catch (SocketException) { }
        }
    }

    async Task Serve(TcpClient client)
    {
        try
        {
            using (client)
            {
                using var time = CancellationTokenSource.CreateLinkedTokenSource(_stop.Token);
                time.CancelAfter(RequestTimeout);
                var stream = client.GetStream();
                var (status, body) = await ReadRequest(stream, time.Token) is var (head, content) ? Answer(head, content) : (400, Error("bad request"));
                string reason = status switch { 200 => "OK", 400 => "Bad Request", 403 => "Forbidden", 404 => "Not Found", 405 => "Method Not Allowed", 415 => "Unsupported Media Type", 503 => "Service Unavailable", _ => "Internal Server Error" };
                var headers = $"HTTP/1.1 {status} {reason}\r\nContent-Type: application/json\r\nContent-Length: {body.Length}\r\nCache-Control: no-store\r\nConnection: close\r\n\r\n";
                await stream.WriteAsync((byte[])[.. Encoding.ASCII.GetBytes(headers), .. body], time.Token);
            }
        }
        catch (Exception e) when (e is IOException or SocketException or OperationCanceledException or ObjectDisposedException) { }
        finally { _slots.Release(); }
    }

    static async Task<(string Head, byte[] Content)?> ReadRequest(NetworkStream stream, CancellationToken stop)
    {
        var buffer = new byte[RequestCap];
        int length = 0;
        while (length < buffer.Length)
        {
            int n = await stream.ReadAsync(buffer.AsMemory(length), stop);
            if (n == 0) return null;
            length += n;
            int end = buffer.AsSpan(0, length).IndexOf("\r\n\r\n"u8);
            if (end < 0) continue;
            string head = Encoding.ASCII.GetString(buffer, 0, end);
            int start = end + 4;
            if (Header(head, "Content-Length") is not { } size) return (head, []);
            if (!int.TryParse(size, NumberStyles.None, CultureInfo.InvariantCulture, out int content) || content > buffer.Length - start) return null;
            while (length < start + content)
            {
                n = await stream.ReadAsync(buffer.AsMemory(length), stop);
                if (n == 0) return null;
                length += n;
            }
            return (head, buffer[start..(start + content)]);
        }
        return null;
    }

    static string? Header(string head, string name) =>
        head.Split("\r\n").Skip(1).FirstOrDefault(l => l.StartsWith(name + ":", StringComparison.OrdinalIgnoreCase))?[(name.Length + 1)..].Trim();

    static byte[] Error(string text) => JsonSerializer.SerializeToUtf8Bytes(new { error = text }, Json);

    internal static (int Status, byte[] Body) Answer(string head, byte[]? content = null)
    {
        if (head.Split("\r\n")[0].Split(' ') is not [var method, var target, _]) return (400, Error("bad request"));
        // A web page can reach a loopback port under its own host name (DNS rebinding): only a local name is served.
        if (Header(head, "Host")?.Split(':')[0].ToLowerInvariant() is not ("127.0.0.1" or "localhost")) return (403, Error("local requests only"));
        var source = Volatile.Read(ref _current);
        if (method == "POST" && target == "/act" && source?.Act is { } act) return Do(act, head, content ?? []);
        if (method != "GET") return (405, Error("read-only: GET"));

        var parts = target.Split('?', 2);
        int? asked = null;
        foreach (string pair in parts.Length > 1 ? parts[1].Split('&') : [])
            if (pair.StartsWith("radius=", StringComparison.Ordinal))
            {
                if (!int.TryParse(pair[7..], NumberStyles.None, CultureInfo.InvariantCulture, out int r)) return (400, Error("radius: a whole number of cells"));
                asked = r;
            }

        try
        {
            object? answer;
            switch (parts[0])
            {
                case "/health":
                    answer = new { server = "LocalExile2", in_world = source?.State(0) is not null };
                    break;
                case "/state":
                    answer = source?.State(Math.Min(asked ?? DefaultRadius, MaximumRadius));
                    break;
                case "/map":
                    answer = source?.Map(Math.Min(asked ?? DefaultMapRadius, MaximumMapRadius));
                    break;
                case "/areas":
                    answer = Poe2Areas.Act1.Concat(Poe2Areas.LaterActs).Select(a => new { a.Id, a.Act, a.Level, a.Town, connections = a.Connections.Distinct().ToArray() }).ToArray();
                    break;
                default:
                    return (404, Error("GET /health, /state, /map or /areas"));
            }
            return answer is null ? (503, Error(parts[0] == "/map" ? "no player in the world, or no walk map for the area" : "no player in the world")) : (200, JsonSerializer.SerializeToUtf8Bytes(answer, answer.GetType(), Json));
        }
        catch (Exception e)
        {
            // A feed bug must not reach the game's session.
            Console.WriteLine($"[gateway] agent feed {parts[0]}: {e.GetType().Name}: {e.Message}");
            return (500, Error(e.GetType().Name));
        }
    }

    static (int Status, byte[] Body) Do(Func<Poe2AgentCommand, string?> act, string head, byte[] content)
    {
        // A web page cannot send this type to another origin without asking first, and OPTIONS is refused.
        if (Header(head, "Content-Type")?.Split(';')[0].Trim().ToLowerInvariant() != "application/json") return (415, Error("application/json only"));
        try
        {
            var command = JsonSerializer.Deserialize<Poe2AgentCommand>(content, Json);
            string? problem = command is null ? "no command" : act(command);
            return problem is null ? (200, "{}"u8.ToArray()) : (400, Error(problem));
        }
        catch (JsonException e) { return (400, Error(e.Message)); }
    }

    public async ValueTask DisposeAsync()
    {
        _stop.Cancel();
        _listener.Stop();
        await _loop;
        _stop.Dispose();
    }
}
