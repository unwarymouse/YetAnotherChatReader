using Yacr.Core.Text;

namespace Yacr.Core.InlineTags;

/// <summary>Splits a chat message into text and tag segments (port of
/// <c>split_message</c> and its classifiers).</summary>
public static class TagParser
{
    /// <summary>Hard ceiling on tags acted on in one message.</summary>
    public const int MaxTagsPerMessage = 20;

    public const int DefaultMaxTagsPerMessage = 10;

    /// <summary>Most sub-tags honoured inside one compound tag.</summary>
    public const int MaxSubDirectivesPerTag = 8;

    private static TagPart? ClassifySingle(string captured)
    {
        if (captured.StartsWith('/'))
        {
            string name = captured[1..].PyStrip();
            if (name.Length == 0) return null;
            int colon = name.IndexOf(':');
            if (colon >= 0)
            {
                name = name[..colon].PyStrip();
                if (name.Length == 0) return null;
            }
            return new ClosePart(name);
        }

        int sep = captured.IndexOf(':');
        if (sep >= 0)
        {
            string name = captured[..sep].PyStrip();
            string value = captured[(sep + 1)..].PyStrip();
            return name.Length == 0 ? null : new DirectivePart(name, value);
        }

        string lower = captured.ToLowerInvariant();
        if (EffectCatalog.ReservedBareDirectives.Contains(lower)) return new DirectivePart(lower, "");
        return new SoundPart(captured);
    }

    private static List<TagPart> ClassifyTag(string captured)
    {
        var parts = new List<TagPart>();
        if (!captured.Contains(','))
        {
            if (ClassifySingle(captured) is { } single) parts.Add(single);
            return parts;
        }
        foreach (var raw in captured.Split(','))
        {
            if (parts.Count >= MaxSubDirectivesPerTag) break;
            string piece = raw.PyStrip();
            if (piece.Length == 0) continue;
            if (ClassifySingle(piece) is { } part) parts.Add(part);
        }
        return parts;
    }

    /// <summary>Text segments alternate with tag segments; the list always
    /// ends with a text segment. Tags beyond <paramref name="maxTags"/>
    /// are stripped from the trailing text rather than spoken.</summary>
    public static List<Segment> SplitMessage(string text, int maxTags = MaxTagsPerMessage)
    {
        var parts = new List<Segment>();
        if (string.IsNullOrEmpty(text))
        {
            parts.Add(new TextSegment(""));
            return parts;
        }

        int cap = Math.Max(1, Math.Min(MaxTagsPerMessage, maxTags));
        int lastEnd = 0;
        int consumed = 0;
        bool capHit = false;
        foreach (System.Text.RegularExpressions.Match m in TagSyntax.TagRegex().Matches(text))
        {
            if (consumed >= cap)
            {
                capHit = true;
                break;
            }
            string captured = m.Groups[1].Value.PyStrip();
            if (captured.Length == 0) continue;
            var subTags = ClassifyTag(captured);
            if (subTags.Count == 0) continue;

            parts.Add(new TextSegment(text[lastEnd..m.Index]));
            parts.Add(subTags.Count == 1 ? new TagSegment(subTags[0]) : new CompoundSegment(subTags));
            lastEnd = m.Index + m.Length;
            consumed++;
        }

        string trailing = text[lastEnd..];
        if (capHit) trailing = TagSyntax.StripTags(trailing);
        parts.Add(new TextSegment(trailing));
        return parts;
    }
}
