using System.Text;

namespace Yacr.Core.Text;

/// <summary>Python's <c>str.upper()</c>, <c>str.lower()</c> and
/// <c>str.capitalize()</c>. .NET's invariant casing maps one code unit to
/// one, so it misses the full mappings ("ß" -> "SS"), titlecase letters
/// ("ǆ" capitalizes to "ǅ"), a final sigma, and any letter outside the BMP
/// when the string is cased char by char.</summary>
public static partial class PyCase
{
    public static string Upper(string s)
    {
        var sb = new StringBuilder(s.Length);
        foreach (int cp in CodePoints(s))
        {
            if (UpperFull.TryGetValue(cp, out var full)) sb.Append(full);
            else AppendSimple(sb, cp, upper: true);
        }
        return sb.ToString();
    }

    public static string Lower(string s)
    {
        var cps = CodePoints(s);
        var sb = new StringBuilder(s.Length);
        AppendLower(sb, cps, 0);
        return sb.ToString();
    }

    /// <summary>First character in titlecase, the rest lower case.</summary>
    public static string Capitalize(string s)
    {
        if (s.Length == 0) return s;
        var cps = CodePoints(s);
        var sb = new StringBuilder(s.Length);
        // Not in the table: the titlecase is the one-to-one uppercase.
        if (TitleFull.TryGetValue(cps[0], out var title)) sb.Append(title);
        else AppendSimple(sb, cps[0], upper: true);
        AppendLower(sb, cps, 1);
        return sb.ToString();
    }

    private static void AppendLower(StringBuilder sb, List<int> cps, int start)
    {
        for (int i = start; i < cps.Count; i++)
        {
            int cp = cps[i];
            if (cp == 0x03A3) sb.Append(IsFinalSigma(cps, i) ? 'ς' : 'σ');
            else if (LowerFull.TryGetValue(cp, out var full)) sb.Append(full);
            else AppendSimple(sb, cp, upper: false);
        }
    }

    /// <summary>CPython's Final_Sigma test: a cased letter before (case-
    /// ignorable characters skipped) and none after.</summary>
    private static bool IsFinalSigma(List<int> cps, int i)
    {
        int j = i - 1;
        while (j >= 0 && InRanges(CaseIgnorableRanges, cps[j])) j--;
        if (j < 0 || !InRanges(CasedRanges, cps[j])) return false;
        int k = i + 1;
        while (k < cps.Count && InRanges(CaseIgnorableRanges, cps[k])) k++;
        return k == cps.Count || !InRanges(CasedRanges, cps[k]);
    }

    private static bool InRanges(int[] ranges, int cp)
    {
        // Binary search over the start of each [start, end] pair.
        int lo = 0, hi = ranges.Length / 2 - 1;
        while (lo <= hi)
        {
            int mid = (lo + hi) / 2;
            if (cp < ranges[2 * mid]) hi = mid - 1;
            else if (cp > ranges[2 * mid + 1]) lo = mid + 1;
            else return true;
        }
        return false;
    }

    private static void AppendSimple(StringBuilder sb, int cp, bool upper)
    {
        if (cp is >= 0xD800 and <= 0xDFFF)
        {
            sb.Append((char)cp);   // a lone surrogate has no case
            return;
        }
        var rune = new Rune(cp);
        sb.Append((upper ? Rune.ToUpperInvariant(rune) : Rune.ToLowerInvariant(rune)).ToString());
    }

    /// <summary>Code points; a lone surrogate stays as its own unit, as
    /// in a Python str.</summary>
    private static List<int> CodePoints(string s)
    {
        var cps = new List<int>(s.Length);
        for (int i = 0; i < s.Length; i++)
        {
            char c = s[i];
            if (char.IsHighSurrogate(c) && i + 1 < s.Length && char.IsLowSurrogate(s[i + 1]))
            {
                cps.Add(char.ConvertToUtf32(c, s[i + 1]));
                i++;
            }
            else cps.Add(c);
        }
        return cps;
    }
}
