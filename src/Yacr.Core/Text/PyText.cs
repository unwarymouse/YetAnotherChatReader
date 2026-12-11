namespace Yacr.Core.Text;

/// <summary>String helpers with Python's semantics, used where the port
/// must reproduce <c>str.split()</c>, <c>str.isupper()</c> or
/// <c>len()</c> exactly.</summary>
public static class PyText
{
    /// <summary>Python's <c>str.isspace()</c> for one char: .NET's
    /// whitespace plus the information separators U+001C..U+001F.</summary>
    public static bool IsSpace(char c) => char.IsWhiteSpace(c) || c is >= '\u001C' and <= '\u001F';

    private static readonly char[] SpaceChars =
        Enumerable.Range(0, 0x10000).Select(i => (char)i).Where(IsSpace).ToArray();

    /// <summary><c>s.split()</c>: split on runs of whitespace, no empties.</summary>
    public static string[] Split(string s) =>
        s.Split(SpaceChars, StringSplitOptions.RemoveEmptyEntries);

    /// <summary><c>s.split(maxsplit=n)</c> as parts: at most
    /// <paramref name="maxParts"/>, the last one holding the rest.</summary>
    public static string[] Split(string s, int maxParts) =>
        s.Split(SpaceChars, maxParts, StringSplitOptions.RemoveEmptyEntries);

    /// <summary><c>s.strip()</c>: Python's whitespace, not .NET's.</summary>
    public static string PyStrip(this string s) => s.Trim(SpaceChars);

    /// <summary><c>" ".join(s.split())</c></summary>
    public static string CollapseWhitespace(string s) => string.Join(" ", Split(s));

    /// <summary><c>s.isupper()</c>: at least one cased character and no
    /// lowercase or titlecase ones.</summary>
    public static bool IsUpper(string s)
    {
        bool anyUpper = false;
        foreach (var r in s.EnumerateRunes())   // code points, like Python (e.g. math bold capitals)
        {
            if (System.Text.Rune.IsLower(r) ||
                System.Text.Rune.GetUnicodeCategory(r) == System.Globalization.UnicodeCategory.TitlecaseLetter)
                return false;
            if (System.Text.Rune.IsUpper(r)) anyUpper = true;
        }
        return anyUpper;
    }

    /// <summary><c>len(s)</c>: number of code points.</summary>
    public static int Length(string s)
    {
        int n = 0;
        foreach (var _ in s.EnumerateRunes()) n++;
        return n;
    }

    /// <summary><c>s.count(sub)</c>: non-overlapping occurrences.</summary>
    public static int Count(string s, string sub)
    {
        if (sub.Length == 0) return 0;
        int count = 0, index = 0;
        while ((index = s.IndexOf(sub, index, StringComparison.Ordinal)) >= 0)
        {
            count++;
            index += sub.Length;
        }
        return count;
    }

    /// <summary><c>repr(s)</c> for ordinary text: single quotes, or
    /// double quotes when the text has a single quote and no double quote;
    /// backslashes and the chosen quote are escaped.</summary>
    public static string Repr(string s)
    {
        char quote = s.Contains('\'') && !s.Contains('"') ? '"' : '\'';
        var sb = new System.Text.StringBuilder(s.Length + 2);
        sb.Append(quote);
        foreach (char c in s)
        {
            switch (c)
            {
                case '\\': sb.Append(@"\\"); break;
                case '\n': sb.Append(@"\n"); break;
                case '\r': sb.Append(@"\r"); break;
                case '\t': sb.Append(@"\t"); break;
                default:
                    if (c == quote) sb.Append('\\');
                    sb.Append(c);
                    break;
            }
        }
        sb.Append(quote);
        return sb.ToString();
    }
}
