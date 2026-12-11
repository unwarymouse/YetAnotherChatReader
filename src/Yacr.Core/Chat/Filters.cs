using System.Buffers;
using System.Numerics;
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

    // Python's \b, not .NET's: a link typed straight after an emoji's
    // variation selector or a ZWJ still starts at a word boundary, and
    // one glued to a fancy-font letter does not. Python's \s also takes
    // U+001C..U+001F.
    private static readonly Regex Url = new(
        PyRegex.NotAfterWord +
        @"([a-z][a-z0-9+\-.]*://[^\s\x1C-\x1F]+|www\.[^\s\x1C-\x1F]+|[a-z0-9][a-z0-9-]*(?:\.[a-z0-9-]+)+/[^\s\x1C-\x1F]*)",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Compiled);

    /// <summary>scheme://..., www.host, or bare domain.tld/path.</summary>
    public static Regex UrlRegex() => Url;

    /// <summary>Built-in profanity list (lowercase).</summary>
    public static readonly HashSet<string> Swears = new(TextTables.Swears, StringComparer.Ordinal);

    /// <summary>Remove emoji and collapse the whitespace left behind.</summary>
    public static string StripEmoji(string text) =>
        PyText.CollapseWhitespace(EmojiStripper.RemoveEmoji(text));

    /// <summary>Lowercase, drop non-word characters, collapse whitespace:
    /// "Hi!", "hi!!" and "HI " all become "hi".</summary>
    public static string NormalizeForDedup(string s)
    {
        // Python's [^\w\s] by code point: a letter or digit outside the
        // BMP stays, a combining mark or a lone surrogate goes.
        string lower = s.ToLowerInvariant();
        var kept = new StringBuilder(lower.Length);
        for (int i = 0; i < lower.Length;)
        {
            if (Rune.DecodeFromUtf16(lower.AsSpan(i), out var rune, out int used) != OperationStatus.Done)
            {
                i += Math.Max(1, used);
                continue;
            }
            if (PyRegex.IsWord(rune) || (rune.IsBmp && PyText.IsSpace((char)rune.Value)))
                kept.Append(lower, i, used);
            i += used;
        }
        return PyText.CollapseWhitespace(kept.ToString());
    }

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
                // Python's int(): no size limit, so an end past int.MaxValue
                // still clears to the end of the message.
                if (!PyNumber.TryInt(range[..dash], out var start) || !PyNumber.TryInt(range[(dash + 1)..], out var end))
                    continue;
                int first = (int)BigInteger.Clamp(start, 0, chars.Count);
                int stop = (int)BigInteger.Clamp(end + 1, 0, chars.Count);
                for (int i = first; i < stop; i++)
                    chars[i] = "";
            }
        }
        var sb = new StringBuilder(message.Length);
        foreach (var c in chars) sb.Append(c);
        return PyText.CollapseWhitespace(sb.ToString());
    }
}
