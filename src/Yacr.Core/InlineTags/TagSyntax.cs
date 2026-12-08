using System.Text.RegularExpressions;

namespace Yacr.Core.InlineTags;

/// <summary>The inline tag shape (<c>*name*</c>, <c>*name:value*</c>,
/// <c>*/name*</c>) and the stash/restore trick that keeps tags intact
/// while other text transforms run.</summary>
public static partial class TagSyntax
{
    /// <summary>Stand-in for a stashed tag. U+0001 can arrive in chat (a
    /// malformed IRC action), so <see cref="Stash"/> removes any first.</summary>
    public const char Placeholder = '\u0001';

    /// <summary>A single-asterisk pair on one line. <c>**bold**</c> and
    /// <c>***triple***</c> are deliberately not tags.</summary>
    [GeneratedRegex(@"(?<!\*)\*([^*\n]+?)\*(?!\*)")]
    public static partial Regex TagRegex();

    public static string StripTags(string text) => TagRegex().Replace(text, "");

    /// <summary>Replace every tag with <see cref="Placeholder"/>,
    /// appending the original tag text to <paramref name="stashed"/>.</summary>
    public static string Stash(string body, List<string> stashed) =>
        TagRegex().Replace(body.Replace(Placeholder.ToString(), ""), m =>
        {
            stashed.Add(m.Value);
            return Placeholder.ToString();
        });

    /// <summary>Put stashed tags back, one placeholder per tag in order.
    /// A tag whose placeholder no longer exists is dropped.</summary>
    public static string Restore(string body, IReadOnlyList<string> stashed)
    {
        foreach (var tag in stashed)
        {
            int index = body.IndexOf(Placeholder);
            if (index < 0) continue;
            body = string.Concat(body.AsSpan(0, index), tag, body.AsSpan(index + 1));
        }
        return body;
    }

    /// <summary>Run <paramref name="transform"/> on <paramref name="body"/>
    /// with every tag hidden behind a placeholder.</summary>
    public static string ApplyWithTagsPreserved(string body, Func<string, string> transform)
    {
        if (string.IsNullOrEmpty(body)) return body;
        var stashed = new List<string>();
        return Restore(transform(Stash(body, stashed)), stashed);
    }
}
