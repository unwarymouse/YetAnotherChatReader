using System.Text.RegularExpressions;

namespace Yacr.Core.Text;

/// <summary>Phonetic respelling of words TTS engines mispronounce (port
/// of <c>controllers/pronunciation.py</c>). User entries always apply
/// and win over built-ins on the same word.</summary>
public static class Pronunciation
{
    private static readonly object Gate = new();
    private static string _cacheKey = "\0";
    private static Dictionary<string, string> _cacheLookup = new();
    private static Regex? _cachePattern;

    private static (Dictionary<string, string> Lookup, Regex? Pattern) Merged(
        IReadOnlyList<(string Word, string Spoken)> extra, bool includeBuiltins)
    {
        var norm = extra
            .Select(e => (Word: (e.Word ?? "").Trim().ToLowerInvariant(), e.Spoken))
            .Where(e => e.Word.Length > 0 && !string.IsNullOrEmpty(e.Spoken))
            .ToList();
        string key = (includeBuiltins ? "1" : "0") + "\u0002" +
                     string.Join("\u0002", norm.Select(e => e.Word + "\u0003" + e.Spoken));
        lock (Gate)
        {
            if (key == _cacheKey) return (_cacheLookup, _cachePattern);

            // Insertion-ordered like a Python dict: built-ins first, then
            // new user words; a user value replaces a built-in in place.
            var order = new List<string>();
            var merged = new Dictionary<string, string>(StringComparer.Ordinal);
            void Put(string word, string spoken)
            {
                if (!merged.ContainsKey(word)) order.Add(word);
                merged[word] = spoken;
            }
            if (includeBuiltins)
            {
                foreach (var kv in TextTables.Pronunciations) Put(kv.Key, kv.Value);
            }
            foreach (var e in norm) Put(e.Word, e.Spoken);

            Regex? pattern = null;
            if (merged.Count > 0)
            {
                pattern = new Regex(
                    // Not \b: it needs a letter at the edge, so "c++" would never match.
                    @"(?<!\w)(" + string.Join("|", order.OrderByDescending(k => k.Length).Select(Regex.Escape)) + @")(?!\w)",
                    RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
            }
            _cacheKey = key;
            _cacheLookup = merged;
            _cachePattern = pattern;
            return (merged, pattern);
        }
    }

    /// <summary>Tag protection is the caller's job (wrap in
    /// <c>TagSyntax.ApplyWithTagsPreserved</c>).</summary>
    public static string Apply(string text, IReadOnlyList<(string Word, string Spoken)> extra,
        bool includeBuiltins = true)
    {
        if (string.IsNullOrEmpty(text)) return text;
        var (lookup, pattern) = Merged(extra, includeBuiltins);
        if (pattern is null) return text;
        return pattern.Replace(text, m => lookup.GetValueOrDefault(m.Value.ToLowerInvariant(), m.Value));
    }
}
