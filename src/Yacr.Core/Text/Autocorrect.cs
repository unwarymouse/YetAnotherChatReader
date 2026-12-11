using System.Text.RegularExpressions;

namespace Yacr.Core.Text;

/// <summary>Common-typo correction with casing preserved (port of
/// <c>controllers/autocorrect.py</c>).</summary>
public static class Autocorrect
{
    private static readonly Dictionary<string, string> Typos =
        TextTables.Typos.ToDictionary(kv => kv.Key, kv => kv.Value, StringComparer.Ordinal);

    // Python's \b (see PyRegex).
    private static readonly Regex TypoPattern = new(
        PyRegex.NotAfterWord + "(" + string.Join("|", TextTables.Typos.Select(kv => Regex.Escape(kv.Key))) + ")" +
        PyRegex.NotBeforeWord,
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Compiled);

    /// <summary>ALL CAPS in gives ALL CAPS out; Title-case gives
    /// Title-case; anything else gets the dictionary's own casing.</summary>
    private static string PreserveCase(string original, string replacement)
    {
        if (original.Length == 0) return replacement;
        if (original.Length > 1 && PyText.IsUpper(original)) return replacement.ToUpperInvariant();
        if (char.IsUpper(original[0]))
        {
            return string.Join(" ", replacement.Split(' ').Select(w =>
                w.Length == 0 ? w : char.ToUpperInvariant(w[0]) + w[1..]));
        }
        return replacement;
    }

    public static string Apply(string text)
    {
        if (string.IsNullOrEmpty(text)) return text;
        var tokens = text.Split(' ');
        for (int i = 0; i < tokens.Length; i++)
        {
            string tok = tokens[i];
            // Asterisk-wrapped tokens are inline tags: leave them alone.
            if (tok.Length > 2 && tok.StartsWith('*') && tok.EndsWith('*')) continue;
            tokens[i] = TypoPattern.Replace(tok, m =>
                PreserveCase(m.Value, Typos.GetValueOrDefault(m.Value.ToLowerInvariant(), m.Value)));
        }
        return string.Join(" ", tokens);
    }
}
