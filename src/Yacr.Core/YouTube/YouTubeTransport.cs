using System.Net;
using System.Text;
using System.Text.Json.Nodes;

namespace Yacr.Core.YouTube;

/// <summary>The two requests the chat reader makes (tests pass a fake).</summary>
public interface IYouTubeTransport : IDisposable
{
    /// <summary>The HTML of a YouTube page.
    /// Throws <see cref="YouTubeNotFoundException"/> on a 404.</summary>
    Task<string> GetPageAsync(string url, CancellationToken cancel);

    /// <summary>One reply from the live chat endpoint, as JSON.</summary>
    Task<string> GetChatAsync(string clientVersion, string continuation, CancellationToken cancel);
}

public sealed class YouTubeNotFoundException : Exception
{
    public YouTubeNotFoundException(string url) : base($"YouTube has no page at {url}")
    {
    }
}

/// <summary>Talks to youtube.com as its own web page does. No account,
/// cookie jar or API key is involved.</summary>
public sealed class YouTubeTransport : IYouTubeTransport
{
    // YouTube serves the desktop page (the one with the chat data) to desktop browsers.
    private const string UserAgent =
        "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/143.0.0.0 Safari/537.36";

    private const string ChatUrl = "https://www.youtube.com/youtubei/v1/live_chat/get_live_chat?prettyPrint=false";

    private readonly HttpClient _http;

    public YouTubeTransport()
    {
        var handler = new SocketsHttpHandler
        {
            AutomaticDecompression = DecompressionMethods.All,
            UseCookies = false,
            PooledConnectionLifetime = TimeSpan.FromMinutes(5),
        };
        _http = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(20) };
        _http.DefaultRequestHeaders.TryAddWithoutValidation("User-Agent", UserAgent);
        _http.DefaultRequestHeaders.TryAddWithoutValidation("Accept-Language", "en-US,en;q=0.9");
    }

    public async Task<string> GetPageAsync(string url, CancellationToken cancel)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, url);
        // Answers the cookie-consent page some regions get instead of the video.
        request.Headers.TryAddWithoutValidation("Cookie", "SOCS=CAI");
        using var response = await _http.SendAsync(request, cancel).ConfigureAwait(false);
        if (response.StatusCode == HttpStatusCode.NotFound) throw new YouTubeNotFoundException(url);
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadAsStringAsync(cancel).ConfigureAwait(false);
    }

    public async Task<string> GetChatAsync(string clientVersion, string continuation, CancellationToken cancel)
    {
        var body = new JsonObject
        {
            ["context"] = new JsonObject
            {
                ["client"] = new JsonObject
                {
                    ["clientName"] = "WEB",
                    ["clientVersion"] = clientVersion,
                    ["hl"] = "en",
                    ["gl"] = "US",
                },
            },
            ["continuation"] = continuation,
        };
        using var content = new StringContent(body.ToJsonString(), Encoding.UTF8, "application/json");
        using var response = await _http.PostAsync(ChatUrl, content, cancel).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadAsStringAsync(cancel).ConfigureAwait(false);
    }

    public void Dispose() => _http.Dispose();
}
