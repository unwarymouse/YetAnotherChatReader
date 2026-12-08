using System.Net;
using System.Net.WebSockets;
using System.Text;

namespace Yacr.Audio.Edge;

/// <summary>The network side of the Edge engine.</summary>
public interface IEdgeTransport : IDisposable
{
    /// <summary>The service's voice list, as the JSON it sends.</summary>
    Task<string> FetchVoiceListJsonAsync(CancellationToken ct);

    /// <summary>Speak one piece of already-escaped text; returns MP3 bytes.</summary>
    Task<byte[]> SynthesizeAsync(string serverVoiceName, string rate, string escapedText, CancellationToken ct);
}

/// <summary>Talks to Microsoft's read-aloud service the way the Edge
/// browser does: HTTPS for the voice list, one WebSocket per utterance.</summary>
public sealed class EdgeTransport : IEdgeTransport
{
    private static readonly TimeSpan ConnectTimeout = TimeSpan.FromSeconds(10);
    private static readonly TimeSpan ExchangeTimeout = TimeSpan.FromSeconds(60);

    private readonly HttpClient _http = new(new SocketsHttpHandler
    {
        AutomaticDecompression = DecompressionMethods.All,
        UseCookies = false,                       // the muid cookie is set by hand
    })
    {
        Timeout = TimeSpan.FromSeconds(15),
    };

    private static string TokenQuery() =>
        $"&Sec-MS-GEC={EdgeDrm.CurrentToken()}&Sec-MS-GEC-Version={EdgeProtocol.SecMsGecVersion}";

    public async Task<string> FetchVoiceListJsonAsync(CancellationToken ct)
    {
        for (int attempt = 0; ; attempt++)
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, EdgeProtocol.VoiceListUrl + TokenQuery());
            foreach (var (name, value) in EdgeProtocol.VoiceHeaders)
            {
                // The handler states what it can decompress itself.
                if (name != "Accept-Encoding") request.Headers.TryAddWithoutValidation(name, value);
            }
            request.Headers.TryAddWithoutValidation("Cookie", $"muid={EdgeDrm.NewMuid()};");

            using var response = await _http.SendAsync(request, ct).ConfigureAwait(false);
            if (response.StatusCode == HttpStatusCode.Forbidden && attempt == 0 && response.Headers.Date is { } serverDate)
            {
                EdgeDrm.AdjustClockSkew(serverDate);          // our clock is off: retry in the server's window
                continue;
            }
            response.EnsureSuccessStatusCode();
            return await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
        }
    }

    public async Task<byte[]> SynthesizeAsync(string serverVoiceName, string rate, string escapedText,
        CancellationToken ct)
    {
        for (int attempt = 0; ; attempt++)
        {
            using var socket = new ClientWebSocket();
            socket.Options.CollectHttpResponseDetails = true;
            foreach (var (name, value) in EdgeProtocol.WssHeaders) socket.Options.SetRequestHeader(name, value);
            socket.Options.SetRequestHeader("Cookie", $"muid={EdgeDrm.NewMuid()};");
            var uri = new Uri($"{EdgeProtocol.WssUrl}&ConnectionId={Guid.NewGuid():N}{TokenQuery()}");

            try
            {
                using var connect = CancellationTokenSource.CreateLinkedTokenSource(ct);
                connect.CancelAfter(ConnectTimeout);
                await socket.ConnectAsync(uri, connect.Token).ConfigureAwait(false);
            }
            catch (WebSocketException) when (attempt == 0 && socket.HttpStatusCode == HttpStatusCode.Forbidden
                                             && ServerDate(socket) is { } serverDate)
            {
                EdgeDrm.AdjustClockSkew(serverDate);
                continue;
            }

            using var exchange = CancellationTokenSource.CreateLinkedTokenSource(ct);
            exchange.CancelAfter(ExchangeTimeout);
            return await Exchange(socket, serverVoiceName, rate, escapedText, exchange.Token).ConfigureAwait(false);
        }
    }

    private static DateTimeOffset? ServerDate(ClientWebSocket socket)
    {
        if (socket.HttpResponseHeaders is { } headers
            && headers.TryGetValue("Date", out var values)
            && DateTimeOffset.TryParse(values.FirstOrDefault(), System.Globalization.CultureInfo.InvariantCulture,
                System.Globalization.DateTimeStyles.AssumeUniversal, out var date))
            return date;
        return null;
    }

    private static Task Send(ClientWebSocket socket, string message, CancellationToken ct) =>
        socket.SendAsync(Encoding.UTF8.GetBytes(message), WebSocketMessageType.Text, true, ct);

    private static async Task<byte[]> Exchange(ClientWebSocket socket, string serverVoiceName, string rate,
        string escapedText, CancellationToken ct)
    {
        await Send(socket, EdgeProtocol.SpeechConfigMessage(EdgeProtocol.DateToString(DateTime.UtcNow)), ct)
            .ConfigureAwait(false);
        await Send(socket, EdgeProtocol.SsmlMessage(Guid.NewGuid().ToString("N"),
            EdgeProtocol.DateToString(DateTime.UtcNow),
            EdgeProtocol.MakeSsml(serverVoiceName, rate, escapedText)), ct).ConfigureAwait(false);

        using var audio = new MemoryStream();
        using var message = new MemoryStream();
        var buffer = new byte[16 * 1024];
        while (true)
        {
            message.SetLength(0);
            WebSocketReceiveResult result;
            do
            {
                result = await socket.ReceiveAsync(buffer, ct).ConfigureAwait(false);
                message.Write(buffer, 0, result.Count);
            } while (!result.EndOfMessage);

            // Closed before turn.end: the speech is cut short, so fail
            // rather than play part of it.
            if (result.MessageType == WebSocketMessageType.Close)
                throw new IOException("The Edge service closed the connection before the speech was finished.");
            if (result.MessageType == WebSocketMessageType.Binary)
            {
                if (EdgeProtocol.AudioFromFrame(message.GetBuffer().AsSpan(0, (int)message.Length)) is { } data)
                    audio.Write(data);
                continue;
            }

            string text = Encoding.UTF8.GetString(message.GetBuffer(), 0, (int)message.Length);
            string path = EdgeProtocol.ParseHeaders(text).GetValueOrDefault("Path", "");
            if (path == "turn.end") break;
            if (path is not ("audio.metadata" or "response" or "turn.start"))
                throw new InvalidDataException($"Unknown message from the Edge service: {path}");
        }

        if (audio.Length == 0)
            throw new InvalidDataException("No audio was received from the Edge service.");
        return audio.ToArray();
    }

    public void Dispose() => _http.Dispose();
}
