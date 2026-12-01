using System.Net.WebSockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace PawnObserverServer;

// One captured frame plus the live data (camera and colonist positions) read at the same moment.
public sealed record VideoFrame(long Sequence, byte[] Jpeg, string MetaJson);

// Holds only the latest frame, so a slow viewer skips frames instead of falling behind.
public sealed class VideoHub
{
    private int _viewers;
    private long _sequence;

    public int Viewers => Volatile.Read(ref _viewers);
    public VideoFrame? Latest { get; private set; }
    public string? Source { get; set; }
    public bool Connected { get; set; }
    public string? Error { get; set; }

    public void Join() => Interlocked.Increment(ref _viewers);
    public void Leave() => Interlocked.Decrement(ref _viewers);

    public void Publish(byte[] jpeg, string metaJson) =>
        Latest = new VideoFrame(Interlocked.Increment(ref _sequence), jpeg, metaJson);

    // Sends frames to one browser until it disconnects: a text message (metadata), then the JPEG.
    public async Task ServeAsync(WebSocket socket, CancellationToken cancel)
    {
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(cancel);
        Task watchClose = Task.Run(async () =>
        {
            var buffer = new byte[256];
            try
            {
                while (socket.State == WebSocketState.Open)
                {
                    var result = await socket.ReceiveAsync(buffer, stop.Token);
                    if (result.MessageType == WebSocketMessageType.Close) break;
                }
            }
            catch (Exception e) when (e is WebSocketException or OperationCanceledException) { }
            stop.Cancel();
        });

        Join();
        try
        {
            long sent = Latest?.Sequence ?? 0; // do not show a stale frame to a new viewer
            while (socket.State == WebSocketState.Open && !stop.IsCancellationRequested)
            {
                VideoFrame? frame = Latest;
                if (frame is null || frame.Sequence == sent)
                {
                    await Task.Delay(10, stop.Token);
                    continue;
                }
                sent = frame.Sequence;
                await socket.SendAsync(Encoding.UTF8.GetBytes(frame.MetaJson),
                    WebSocketMessageType.Text, true, stop.Token);
                await socket.SendAsync(frame.Jpeg, WebSocketMessageType.Binary, true, stop.Token);
            }
        }
        catch (Exception e) when (e is WebSocketException or OperationCanceledException) { }
        finally
        {
            Leave();
            stop.Cancel();
            await watchClose;
        }
    }
}

// Asks OBS (obs-websocket 5) for screenshots of the game source while someone is watching.
// Settings come from environment variables:
//   PAWNOBSERVER_OBS_URL     default ws://127.0.0.1:4455
//   PAWNOBSERVER_OBS_SOURCE  source name; by default the first game, window or screen capture
//   OBS_WEBSOCKET_PASSWORD   only needed if authentication is enabled in OBS
public sealed class ObsVideoRelay : BackgroundService
{
    private const int FrameWidth = 1280;
    private const int JpegQuality = 70;
    private static readonly TimeSpan FrameInterval = TimeSpan.FromMilliseconds(66); // about 15 fps

    private readonly VideoHub _hub;
    private readonly ILogger<ObsVideoRelay> _log;
    private int _requestId;

    public ObsVideoRelay(VideoHub hub, ILogger<ObsVideoRelay> log)
    {
        _hub = hub;
        _log = log;
    }

    protected override async Task ExecuteAsync(CancellationToken cancel)
    {
        while (!cancel.IsCancellationRequested)
        {
            try
            {
                if (_hub.Viewers == 0)
                {
                    await Task.Delay(250, cancel);
                    continue;
                }
                await StreamAsync(cancel);
            }
            catch (OperationCanceledException) when (cancel.IsCancellationRequested)
            {
                break;
            }
            catch (Exception e)
            {
                if (_hub.Error != e.Message)
                    _log.LogWarning("OBS video unavailable: {Message}", e.Message);
                _hub.Error = e.Message;
                _hub.Connected = false;
                await Task.Delay(2000, cancel);
            }
        }
    }

    // One OBS connection; returns when the last viewer leaves.
    private async Task StreamAsync(CancellationToken cancel)
    {
        string url = Environment.GetEnvironmentVariable("PAWNOBSERVER_OBS_URL") ?? "ws://127.0.0.1:4455";
        using var obs = new ClientWebSocket();
        obs.Options.AddSubProtocol("obswebsocket.json");

        using (var timeout = Limit(cancel))
        {
            await obs.ConnectAsync(new Uri(url), timeout.Token);
            await IdentifyAsync(obs, timeout.Token);
        }

        string source;
        using (var timeout = Limit(cancel))
            source = await PickSourceAsync(obs, timeout.Token);

        _hub.Source = source;
        _hub.Connected = true;
        _log.LogInformation("Streaming OBS source '{Source}'", source);

        while (_hub.Viewers > 0 && !cancel.IsCancellationRequested)
        {
            long started = Environment.TickCount64;
            string live = ReadLive();

            using var timeout = Limit(cancel);
            JsonElement shot = await RequestAsync(obs, "GetSourceScreenshot", new
            {
                sourceName = source,
                imageFormat = "jpg",
                imageWidth = FrameWidth,
                imageCompressionQuality = JpegQuality,
            }, timeout.Token);

            string data = shot.GetProperty("imageData").GetString()!;
            byte[] jpeg = Convert.FromBase64String(data[(data.IndexOf(',') + 1)..]);
            _hub.Publish(jpeg, $"{{\"live\": {live}, \"source\": {JsonSerializer.Serialize(source)}}}");
            _hub.Error = null;

            var wait = FrameInterval - TimeSpan.FromMilliseconds(Environment.TickCount64 - started);
            if (wait > TimeSpan.Zero) await Task.Delay(wait, cancel);
        }

        _hub.Connected = false;
    }

    private static CancellationTokenSource Limit(CancellationToken cancel)
    {
        var source = CancellationTokenSource.CreateLinkedTokenSource(cancel);
        source.CancelAfter(TimeSpan.FromSeconds(5));
        return source;
    }

    private static async Task IdentifyAsync(ClientWebSocket obs, CancellationToken cancel)
    {
        JsonElement hello = (await ReceiveAsync(obs, cancel)).GetProperty("d");
        string? authentication = null;

        if (hello.TryGetProperty("authentication", out JsonElement auth))
        {
            string password = Environment.GetEnvironmentVariable("OBS_WEBSOCKET_PASSWORD")
                ?? throw new InvalidOperationException(
                    "O OBS exige senha: defina a variável OBS_WEBSOCKET_PASSWORD.");
            string secret = Hash(password + auth.GetProperty("salt").GetString());
            authentication = Hash(secret + auth.GetProperty("challenge").GetString());
        }

        object identify = authentication is null
            ? new { rpcVersion = 1, eventSubscriptions = 0 }
            : new { rpcVersion = 1, eventSubscriptions = 0, authentication };
        await SendAsync(obs, new { op = 1, d = identify }, cancel);

        if ((await ReceiveAsync(obs, cancel)).GetProperty("op").GetInt32() != 2)
            throw new InvalidOperationException("O OBS recusou a identificação.");
    }

    private static string Hash(string text) =>
        Convert.ToBase64String(SHA256.HashData(Encoding.UTF8.GetBytes(text)));

    private async Task<string> PickSourceAsync(ClientWebSocket obs, CancellationToken cancel)
    {
        string? chosen = Environment.GetEnvironmentVariable("PAWNOBSERVER_OBS_SOURCE");
        if (!string.IsNullOrWhiteSpace(chosen)) return chosen;

        JsonElement inputs = (await RequestAsync(obs, "GetInputList", new { }, cancel)).GetProperty("inputs");
        foreach (string kind in new[] { "game_capture", "window_capture", "monitor_capture" })
        {
            foreach (JsonElement input in inputs.EnumerateArray())
            {
                if (input.GetProperty("inputKind").GetString() == kind)
                    return input.GetProperty("inputName").GetString()!;
            }
        }

        throw new InvalidOperationException(
            "nenhuma captura de vídeo no OBS. Adicione uma fonte \"Captura de jogo\" apontando para o RimWorld.");
    }

    private async Task<JsonElement> RequestAsync(
        ClientWebSocket obs, string requestType, object requestData, CancellationToken cancel)
    {
        string requestId = (++_requestId).ToString();
        await SendAsync(obs, new { op = 6, d = new { requestType, requestId, requestData } }, cancel);

        while (true)
        {
            JsonElement message = await ReceiveAsync(obs, cancel);
            if (message.GetProperty("op").GetInt32() != 7) continue;

            JsonElement d = message.GetProperty("d");
            if (d.GetProperty("requestId").GetString() != requestId) continue;

            JsonElement status = d.GetProperty("requestStatus");
            if (!status.GetProperty("result").GetBoolean())
            {
                string comment = status.TryGetProperty("comment", out JsonElement c) ? c.GetString() ?? "" : "";
                throw new InvalidOperationException($"{requestType} falhou no OBS. {comment}".Trim());
            }
            return d.TryGetProperty("responseData", out JsonElement response) ? response : default;
        }
    }

    private static Task SendAsync(ClientWebSocket obs, object message, CancellationToken cancel) =>
        obs.SendAsync(JsonSerializer.SerializeToUtf8Bytes(message),
            WebSocketMessageType.Text, true, cancel);

    private static async Task<JsonElement> ReceiveAsync(ClientWebSocket obs, CancellationToken cancel)
    {
        using var message = new MemoryStream();
        var buffer = new byte[64 * 1024];
        WebSocketReceiveResult result;
        do
        {
            result = await obs.ReceiveAsync(new ArraySegment<byte>(buffer), cancel);
            if (result.MessageType == WebSocketMessageType.Close)
                throw new InvalidOperationException(
                    $"O OBS fechou a conexão. {result.CloseStatusDescription}".Trim());
            message.Write(buffer, 0, result.Count);
        } while (!result.EndOfMessage);

        using var document = JsonDocument.Parse(message.ToArray());
        return document.RootElement.Clone();
    }

    // Latest camera and positions from the mod, or "null" if missing or half written.
    private static string ReadLive()
    {
        string path = Path.Combine(SaveFolderWatcher.SaveFolder, "pawnobserver_live.json");
        try
        {
            // Share everything so the game can keep rewriting the file while it is read.
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read,
                FileShare.ReadWrite | FileShare.Delete);
            using var reader = new StreamReader(stream);
            string text = reader.ReadToEnd();
            using var _ = JsonDocument.Parse(text);
            return text;
        }
        catch (Exception e) when (e is IOException or JsonException or UnauthorizedAccessException)
        {
            return "null";
        }
    }
}
