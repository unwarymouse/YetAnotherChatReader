using System.Text.RegularExpressions;

namespace Yacr.Core.Chat;

/// <summary>Chat log line format and the pieces of the right-click menu
/// that do not depend on the UI.</summary>
public static partial class ChatLog
{
    /// <summary>Label and length of each quick-mute choice; null = forever.</summary>
    public static readonly (string Label, int? Seconds)[] MuteDurations =
    {
        ("1 minute", 60),
        ("5 minutes", 5 * 60),
        ("15 minutes", 15 * 60),
        ("1 hour", 60 * 60),
        ("6 hours", 6 * 60 * 60),
        ("Indefinitely", null),
    };

    /// <summary>Marks a log line that came from YouTube.</summary>
    public const string YouTubeTag = "YT";

    // "[HH:MM:SS] nick: message" or "[HH:MM:SS] * nick action text",
    // with an optional source tag such as "[YT]" after the time.
    [GeneratedRegex(@"^\[\d{2}:\d{2}:\d{2}\]\s+(?:\[[A-Z]+\]\s+)?(?:\*\s+)?(\S+?)(?::|\s)")]
    private static partial Regex LineNickRegex();

    /// <param name="sourceTag">"" for Twitch, <see cref="YouTubeTag"/> for YouTube.</param>
    public static string FormatLine(DateTime time, string nick, string text, bool isAction, string sourceTag = "")
    {
        string tag = sourceTag.Length == 0 ? "" : $"[{sourceTag}] ";
        return isAction ? $"[{time:HH':'mm':'ss}] {tag}* {nick} {text}" : $"[{time:HH':'mm':'ss}] {tag}{nick}: {text}";
    }

    /// <summary>The chatter's nick from a rendered log line, or null for
    /// system lines such as "--- joining #channel ---".</summary>
    public static string? ParseNickFromLine(string line)
    {
        var m = LineNickRegex().Match(line);
        if (!m.Success) return null;
        string nick = m.Groups[1].Value.Trim().TrimEnd(':');
        return nick.Length == 0 ? null : nick;
    }
}
