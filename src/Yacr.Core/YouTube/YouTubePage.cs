using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Yacr.Core.YouTube;

/// <summary>What a YouTube watch or channel page says about live chat.
/// <see cref="Continuation"/> is null when the page has no live chat
/// (the channel is not live, chat is off, or it is a replay).
/// <see cref="HasPageData"/> is false when the page is not a normal
/// YouTube page at all (a consent or sign-in wall).</summary>
public sealed record YouTubePageInfo(string? VideoId, string Title, string ClientVersion, string? Continuation,
    bool HasPageData);

public static partial class YouTubePage
{
    /// <summary>Used when a page does not state its client version.</summary>
    public const string FallbackClientVersion = "2.20261125.00.00";

    private const string ChatMarker = "\"liveChatRenderer\":";

    [GeneratedRegex(@"<title>(.*?)</title>", RegexOptions.Singleline)]
    private static partial Regex TitleRegex();

    [GeneratedRegex(@"<link rel=""canonical"" href=""https://www\.youtube\.com/watch\?v=([A-Za-z0-9_-]{11})""")]
    private static partial Regex CanonicalVideoRegex();

    [GeneratedRegex(@"""INNERTUBE_CLIENT_VERSION"":""([^""]+)""")]
    private static partial Regex ClientVersionRegex();

    public static YouTubePageInfo Parse(string html)
    {
        string title = "";
        if (TitleRegex().Match(html) is { Success: true } t)
        {
            title = WebUtility.HtmlDecode(t.Groups[1].Value).Trim();
            const string suffix = " - YouTube";
            if (title.EndsWith(suffix, StringComparison.Ordinal)) title = title[..^suffix.Length].TrimEnd();
        }

        string? videoId = CanonicalVideoRegex().Match(html) is { Success: true } v ? v.Groups[1].Value : null;
        string version = ClientVersionRegex().Match(html) is { Success: true } c
            ? c.Groups[1].Value
            : FallbackClientVersion;
        return new YouTubePageInfo(videoId, title, version, FindChatContinuation(html),
            html.Contains("ytInitialData", StringComparison.Ordinal));
    }

    /// <summary>The continuation token of the page's live chat, or null.</summary>
    private static string? FindChatContinuation(string html)
    {
        int at = 0;
        while ((at = html.IndexOf(ChatMarker, at, StringComparison.Ordinal)) >= 0)
        {
            at += ChatMarker.Length;
            // "" means "this is the chat and it cannot be read live".
            if (ReadChatRenderer(html, at) is { } found) return found.Length == 0 ? null : found;
        }
        return null;
    }

    /// <summary>Read the JSON object that starts at <paramref name="start"/>.
    /// Null when there is no JSON object there.</summary>
    private static string? ReadChatRenderer(string html, int start)
    {
        try
        {
            // The reader stops at the end of the object; the rest of the page is ignored.
            var reader = new Utf8JsonReader(Encoding.UTF8.GetBytes(html, start, html.Length - start));
            using var doc = JsonDocument.ParseValue(ref reader);
            var renderer = doc.RootElement;
            if (renderer.ValueKind != JsonValueKind.Object) return null;
            if (renderer.TryGetProperty("isReplay", out var replay) && replay.ValueKind == JsonValueKind.True)
                return "";
            return YouTubeChatParser.ReadContinuation(renderer).Continuation ?? "";
        }
        catch (JsonException)
        {
            return null;
        }
    }
}
