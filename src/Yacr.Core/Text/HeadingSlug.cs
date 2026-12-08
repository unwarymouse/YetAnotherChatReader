using System.Text;

namespace Yacr.Core.Text;

/// <summary>Link anchors for Markdown headings, by GitHub's rule: lower
/// case, drop everything except letters, digits, hyphens, underscores
/// and spaces, then turn each space into a hyphen.</summary>
public static class HeadingSlug
{
    public static string Make(string heading)
    {
        var sb = new StringBuilder(heading.Length);
        foreach (char c in heading.Trim().ToLowerInvariant())
        {
            if (char.IsLetterOrDigit(c) || c == '-' || c == '_') sb.Append(c);
            else if (c == ' ') sb.Append('-');
        }
        return sb.ToString();
    }

    /// <summary>The first use of a slug is the slug itself; repeats get
    /// <c>-1</c>, <c>-2</c>, ... appended.</summary>
    public static string Unique(string slug, ISet<string> used)
    {
        string candidate = slug;
        for (int n = 1; !used.Add(candidate); n++) candidate = $"{slug}-{n}";
        return candidate;
    }
}
