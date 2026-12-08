using System.Text;
using System.Text.RegularExpressions;
using Yacr.Core.Text;

namespace Yacr.Core.Chat;

/// <summary>Pure text-filtering helpers (port of the Python
/// <c>filters.py</c>).</summary>
public static partial class Filters
{
    /// <summary>Punctuation stripped from word edges before comparing
    /// against emote sets and blocked words.</summary>
    public const string EmotePunct = ".,!?;:\"'(){}[]<>";

    public static readonly char[] EmotePunctChars = EmotePunct.ToCharArray();

    /// <summary>scheme://..., www.host, or bare domain.tld/path.</summary>
    [GeneratedRegex(
        @"\b([a-z][a-z0-9+\-.]*://[^\s]+|www\.[^\s]+|[a-z0-9][a-z0-9-]*(?:\.[a-z0-9-]+)+/[^\s]*)",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    public static partial Regex UrlRegex();

    [GeneratedRegex(@"[^\w\s]")]
    private static partial Regex NonWordRegex();

    /// <summary>Built-in profanity list (lowercase).</summary>
    public static readonly HashSet<string> Swears = new(TextTables.Swears, StringComparer.Ordinal);

    /// <summary>Remove emoji and collapse the whitespace left behind.</summary>
    public static string StripEmoji(string text) =>
        PyText.CollapseWhitespace(EmojiStripper.RemoveEmoji(text));

    /// <summary>Lowercase, drop non-word characters, collapse whitespace:
    /// "Hi!", "hi!!" and "HI " all become "hi".</summary>
    public static string NormalizeForDedup(string s) =>
        PyText.CollapseWhitespace(NonWordRegex().Replace(s.ToLowerInvariant(), ""));

    /// <summary>True when any word repeats <paramref name="threshold"/>+
    /// times in a row (case-insensitive, edge punctuation ignored).</summary>
    public static bool HasRepetitiveWords(string text, int threshold = 4)
    {
        var words = PyText.Split(text);
        if (words.Length < threshold) return false;
        int consecutive = 1;
        string? last = null;
        foreach (var w in words)
        {
            var normalized = w.ToLowerInvariant().Trim(EmotePunctChars);
            if (normalized.Length == 0)
            {
                consecutive = 1;
                last = null;
                continue;
            }
            if (normalized == last)
            {
                consecutive++;
                if (consecutive >= threshold) return true;
            }
            else
            {
                consecutive = 1;
                last = normalized;
            }
        }
        return false;
    }

    /// <summary>Remove native Twitch emotes using the IRC <c>emotes</c>
    /// tag, e.g. <c>25:0-4,12-16/1902:6-10</c>. Positions are code-point
    /// indexes into the original message.</summary>
    public static string StripNativeEmoteRanges(string message, string emotesTag)
    {
        if (string.IsNullOrEmpty(emotesTag)) return message;
        var chars = new List<string>(message.Length);
        foreach (var rune in message.EnumerateRunes()) chars.Add(rune.ToString());

        foreach (var group in emotesTag.Split('/'))
        {
            int colon = group.IndexOf(':');
            if (colon < 0) continue;
            foreach (var range in group[(colon + 1)..].Split(','))
            {
                int dash = range.IndexOf('-');
                if (dash < 0) continue;
                if (!int.TryParse(range[..dash], out int start) || !int.TryParse(range[(dash + 1)..], out int end))
                    continue;
                for (int i = Math.Max(0, start); i < Math.Min(end + 1, chars.Count); i++)
                    chars[i] = "";
            }
        }
        var sb = new StringBuilder(message.Length);
        foreach (var c in chars) sb.Append(c);
        return PyText.CollapseWhitespace(sb.ToString());
    }
}
