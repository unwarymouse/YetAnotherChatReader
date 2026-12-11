using System.Text.RegularExpressions;

namespace Yacr.Core.YouTube;

public enum YouTubeTargetKind
{
    Handle,
    Channel,
    Video,
}

/// <summary>What the user typed in the YouTube box: a channel handle
/// ("@name" or "name"), a channel id or link, or a video link.</summary>
public sealed partial record YouTubeTarget(YouTubeTargetKind Kind, string Id)
{
    // The host is case-insensitive ("Youtu.be/..."); the id is not.
    [GeneratedRegex(@"(?:(?i:youtu\.be)/|[?&]v=|/(?:live|shorts|embed)/)([A-Za-z0-9_-]{11})(?![A-Za-z0-9_-])")]
    private static partial Regex VideoRegex();

    [GeneratedRegex(@"/channel/(UC[A-Za-z0-9_-]{22})(?![A-Za-z0-9_-])")]
    private static partial Regex ChannelUrlRegex();

    [GeneratedRegex(@"youtube\.com/@([^/?#\s]+)", RegexOptions.IgnoreCase)]
    private static partial Regex HandleUrlRegex();

    [GeneratedRegex(@"^UC[A-Za-z0-9_-]{22}$")]
    private static partial Regex ChannelIdRegex();

    [GeneratedRegex(@"^[^\s/?#@:]+$")]
    private static partial Regex HandleRegex();

    /// <summary>The page that shows this target's live stream.</summary>
    public string Url => Kind switch
    {
        YouTubeTargetKind.Handle => $"https://www.youtube.com/@{Uri.EscapeDataString(Id)}/live",
        YouTubeTargetKind.Channel => $"https://www.youtube.com/channel/{Id}/live",
        _ => $"https://www.youtube.com/watch?v={Id}",
    };

    /// <summary>The target as status messages name it.</summary>
    public string Label => Kind switch
    {
        YouTubeTargetKind.Handle => "@" + Id,
        YouTubeTargetKind.Channel => "channel " + Id,
        _ => "video " + Id,
    };

    /// <summary>True for a channel: the reader waits for it to go live
    /// and follows it from one stream to the next. A video link is one
    /// stream only.</summary>
    public bool FollowsChannel => Kind != YouTubeTargetKind.Video;

    /// <summary>Null when the text is not a handle, channel or video.</summary>
    public static YouTubeTarget? Parse(string? input)
    {
        string text = (input ?? "").Trim();
        if (text.Length == 0) return null;

        bool isUrl = text.Contains("youtube.com/", StringComparison.OrdinalIgnoreCase)
                     || text.Contains("youtu.be/", StringComparison.OrdinalIgnoreCase);
        if (isUrl)
        {
            if (VideoRegex().Match(text) is { Success: true } video)
                return new YouTubeTarget(YouTubeTargetKind.Video, video.Groups[1].Value);
            if (ChannelUrlRegex().Match(text) is { Success: true } channel)
                return new YouTubeTarget(YouTubeTargetKind.Channel, channel.Groups[1].Value);
            if (HandleUrlRegex().Match(text) is { Success: true } handleUrl)
                return new YouTubeTarget(YouTubeTargetKind.Handle, Uri.UnescapeDataString(handleUrl.Groups[1].Value));
            return null;
        }

        if (ChannelIdRegex().IsMatch(text)) return new YouTubeTarget(YouTubeTargetKind.Channel, text);
        string handle = text.TrimStart('@');
        return HandleRegex().IsMatch(handle) ? new YouTubeTarget(YouTubeTargetKind.Handle, handle) : null;
    }
}
