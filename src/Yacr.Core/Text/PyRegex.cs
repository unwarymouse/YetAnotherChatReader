using System.Globalization;
using System.Text;

namespace Yacr.Core.Text;

/// <summary>Regex pieces with the meaning Python's <c>re</c> gives
/// <c>\w</c>, <c>\d</c> and <c>\b</c> on str patterns. .NET's own classes
/// differ: they look at UTF-16 units, so a letter or digit outside the
/// BMP (the "fancy font" Mathematical Alphanumerics) is two non-word
/// units, and its <c>\w</c> counts combining marks, connector
/// punctuation and (for <c>\b</c>) ZWJ/ZWNJ as word characters, while
/// Python counts letters, all numbers (Nd, Nl, No) and "_".</summary>
public static class PyRegex
{
    /// <summary>One Python <c>\w</c> character: a BMP char or a surrogate pair.</summary>
    public static readonly string Word;

    /// <summary>One Python <c>\d</c> character (any decimal digit).</summary>
    public static readonly string Digit;

    /// <summary>Python's <c>\b</c> before a word character.</summary>
    public static readonly string NotAfterWord;

    /// <summary>Python's <c>\b</c> after a word character.</summary>
    public static readonly string NotBeforeWord;

    static PyRegex()
    {
        Word = @"(?:[\p{L}\p{N}_]|" + AstralClass(IsWordCategory) + ")";
        Digit = @"(?:\d|" + AstralClass(c => c == UnicodeCategory.DecimalDigitNumber) + ")";
        NotAfterWord = "(?<!" + Word + ")";
        NotBeforeWord = "(?!" + Word + ")";
    }

    private static bool IsWordCategory(UnicodeCategory c) => c is
        UnicodeCategory.UppercaseLetter or UnicodeCategory.LowercaseLetter or UnicodeCategory.TitlecaseLetter
        or UnicodeCategory.ModifierLetter or UnicodeCategory.OtherLetter
        or UnicodeCategory.DecimalDigitNumber or UnicodeCategory.LetterNumber or UnicodeCategory.OtherNumber;

    /// <summary>Python's <c>\w</c> for one code point.</summary>
    public static bool IsWord(Rune r) => r.Value == '_' || IsWordCategory(Rune.GetUnicodeCategory(r));

    /// <summary>An alternation matching the surrogate pairs of every
    /// supplementary code point in the given categories. Letters and
    /// numbers stop at plane 3; the planes above hold only tags,
    /// selectors and private use.</summary>
    private static string AstralClass(Func<UnicodeCategory, bool> include)
    {
        // high surrogate -> low-surrogate character class
        var byHigh = new List<(char High, string Lows)>();
        for (int high = 0xD800; high <= 0xD8BF; high++)
        {
            var lows = new StringBuilder();
            int runStart = -1;
            for (int low = 0xDC00; low <= 0xE000; low++)
            {
                bool hit = low < 0xE000 &&
                           include(Rune.GetUnicodeCategory(new Rune((char)high, (char)low)));
                if (hit && runStart < 0) runStart = low;
                else if (!hit && runStart >= 0)
                {
                    lows.Append(Escape(runStart));
                    if (low - 1 > runStart) lows.Append('-').Append(Escape(low - 1));
                    runStart = -1;
                }
            }
            if (lows.Length > 0) byHigh.Add(((char)high, "[" + lows + "]"));
        }

        // Neighbouring high surrogates with the same lows share a branch.
        var branches = new List<string>();
        for (int i = 0; i < byHigh.Count;)
        {
            int j = i;
            while (j + 1 < byHigh.Count && byHigh[j + 1].High == byHigh[j].High + 1 && byHigh[j + 1].Lows == byHigh[i].Lows)
                j++;
            string highs = i == j ? Escape(byHigh[i].High) : $"[{Escape(byHigh[i].High)}-{Escape(byHigh[j].High)}]";
            branches.Add(highs + byHigh[i].Lows);
            i = j + 1;
        }
        return string.Join("|", branches);
    }

    private static string Escape(int unit) => $@"\u{unit:X4}";
}
