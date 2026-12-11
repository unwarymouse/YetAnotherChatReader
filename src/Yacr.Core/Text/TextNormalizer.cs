using System.Numerics;
using System.Text;
using System.Text.RegularExpressions;

namespace Yacr.Core.Text;

/// <summary>Expands abbreviations, Roman numerals in name context,
/// ordinals and digit runs so TTS reads chat naturally (port of
/// <c>controllers/text_normalize.py</c>).</summary>
public static partial class TextNormalizer
{
    /// <summary>Digit runs longer than this are left alone (anti-spam).</summary>
    private const int MaxDigitRun = 30;

    private static readonly string[] Ones =
    {
        "zero", "one", "two", "three", "four", "five", "six", "seven", "eight", "nine",
        "ten", "eleven", "twelve", "thirteen", "fourteen", "fifteen", "sixteen",
        "seventeen", "eighteen", "nineteen",
    };

    private static readonly string[] Tens =
    {
        "", "", "twenty", "thirty", "forty", "fifty", "sixty", "seventy", "eighty", "ninety",
    };

    private static readonly Dictionary<string, string> OrdinalIrregular = new()
    {
        ["one"] = "first", ["two"] = "second", ["three"] = "third", ["five"] = "fifth",
        ["eight"] = "eighth", ["nine"] = "ninth", ["twelve"] = "twelfth",
    };

    private static readonly Dictionary<string, string> WordExpansions =
        TextTables.WordExpansions.ToDictionary(kv => kv.Key, kv => kv.Value, StringComparer.Ordinal);

    // Python's \b, \d and \s throughout (see PyRegex): digits and
    // letters outside the BMP count, combining marks and ZWJ do not.
    private static readonly string W0 = PyRegex.NotAfterWord, W1 = PyRegex.NotBeforeWord, D = PyRegex.Digit;
    private const string S = @"[\s\x1C-\x1F]";

    private static readonly Regex WordPattern = new(
        W0 + "(" + string.Join("|", TextTables.WordExpansions.Select(kv => Regex.Escape(kv.Key))) + ")" + W1,
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Compiled);

    private static readonly Dictionary<string, int> RomanToInt =
        Enumerable.Range(2, 38).ToDictionary(IntToRoman, n => n, StringComparer.Ordinal);

    // Longest first so "VIII" wins over "VI". Only after a capitalized word.
    private static readonly Regex RomanPattern = new(
        W0 + "([A-Z][A-Za-z]*)" + S + "+(" +
        string.Join("|", RomanToInt.Keys.OrderByDescending(k => k.Length)) + ")" + W1,
        RegexOptions.Compiled);

    private static readonly Regex Ordinal = new(
        W0 + "(" + D + "+)(st|nd|rd|th)" + W1,
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Compiled);

    private static readonly Regex Number = new(D + "+", RegexOptions.Compiled);

    // A number with thousands separators and/or a decimal part. A
    // separator only joins digits: "3.50." and "1,000, 2" still match,
    // "1.2.3" and "1,234,56" do not.
    private static readonly Regex SeparatedNumber = new(
        $@"(?<!{D}[.,]?)({D}{{1,3}}(?:,{D}{{3}})+|{D}+)(?:\.({D}+))?(?![.,]?{D})",
        RegexOptions.Compiled);

    private static string IntToRoman(int n)
    {
        var sb = new StringBuilder();
        foreach (var (value, symbol) in new[] { (10, "X"), (9, "IX"), (5, "V"), (4, "IV"), (1, "I") })
        {
            while (n >= value)
            {
                sb.Append(symbol);
                n -= value;
            }
        }
        return sb.ToString();
    }

    private static string ChunkUnderThousand(int n)
    {
        if (n == 0) return "";
        if (n < 20) return Ones[n];
        if (n < 100)
        {
            int ones = n % 10;
            return ones == 0 ? Tens[n / 10] : $"{Tens[n / 10]}-{Ones[ones]}";
        }
        string hundreds = $"{Ones[n / 100]} hundred";
        int rest = n % 100;
        return rest == 0 ? hundreds : $"{hundreds} {ChunkUnderThousand(rest)}";
    }

    /// <summary>Spoken form of an integer. Values of 10^15 and above are
    /// read digit by digit.</summary>
    public static string NumberToWords(BigInteger n)
    {
        if (n.IsZero) return "zero";
        if (n.Sign < 0) return "negative " + NumberToWords(BigInteger.Negate(n));
        if (n >= BigInteger.Pow(10, 15))
            return string.Join(" ", n.ToString().Select(c => Ones[c - '0']));

        long value = (long)n;
        var parts = new List<string>();
        foreach (var (scale, name) in new[]
                 {
                     (1_000_000_000_000L, "trillion"), (1_000_000_000L, "billion"),
                     (1_000_000L, "million"), (1_000L, "thousand"),
                 })
        {
            if (value >= scale)
            {
                long chunk = value / scale;
                value %= scale;
                parts.Add($"{ChunkUnderThousand((int)chunk)} {name}");
            }
        }
        if (value > 0) parts.Add(ChunkUnderThousand((int)value));
        return string.Join(" ", parts);
    }

    private static string OrdinalizeWord(string word)
    {
        if (OrdinalIrregular.TryGetValue(word, out var irregular)) return irregular;
        if (word.EndsWith('y')) return word[..^1] + "ieth";
        return word + "th";
    }

    /// <summary>3 -> "third", 21 -> "twenty-first": only the final word
    /// of the cardinal form changes.</summary>
    public static string OrdinalToWords(BigInteger n)
    {
        string words = NumberToWords(n);
        int space = words.LastIndexOf(' ');
        string head = space < 0 ? "" : words[..(space + 1)];
        string last = space < 0 ? words : words[(space + 1)..];
        int hyphen = last.LastIndexOf('-');
        last = hyphen >= 0
            ? $"{last[..hyphen]}-{OrdinalizeWord(last[(hyphen + 1)..])}"
            : OrdinalizeWord(last);
        return head + last;
    }

    /// <summary>Python's <c>int()</c> accepts any Unicode decimal digit,
    /// inside the BMP or not.</summary>
    private static BigInteger ParseDigits(string digits)
    {
        var value = BigInteger.Zero;
        foreach (var r in digits.EnumerateRunes()) value = value * 10 + (int)Rune.GetNumericValue(r);
        return value;
    }

    public static string Normalize(string text)
    {
        if (string.IsNullOrEmpty(text)) return text;

        // Roman numerals first: the spelled-out abbreviations ("thx" ->
        // "T H X") would otherwise read as a name plus a numeral.
        text = RomanPattern.Replace(text,
            m => $"{m.Groups[1].Value} {NumberToWords(RomanToInt[m.Groups[2].Value])}");
        text = WordPattern.Replace(text, m => WordExpansions[m.Value.ToLowerInvariant()]);
        // Run lengths are in code points, like Python's len().
        text = Ordinal.Replace(text, m =>
        {
            string digits = m.Groups[1].Value;
            return PyText.Length(digits) > MaxDigitRun ? m.Value : OrdinalToWords(ParseDigits(digits));
        });
        // "1,000" is one number; "3.05" is "three point zero five".
        text = SeparatedNumber.Replace(text, m =>
        {
            string whole = m.Groups[1].Value.Replace(",", "");
            var fraction = m.Groups[2];
            if (!fraction.Success && whole.Length == m.Groups[1].Length) return m.Value;   // plain: below
            if (PyText.Length(whole) > MaxDigitRun || PyText.Length(fraction.Value) > MaxDigitRun) return m.Value;
            string words = NumberToWords(ParseDigits(whole));
            if (fraction.Success)
                words += " point " + string.Join(" ", fraction.Value.EnumerateRunes().Select(r => NumberToWords((int)Rune.GetNumericValue(r))));
            return " " + words + " ";
        });
        text = Number.Replace(text, m =>
            PyText.Length(m.Value) > MaxDigitRun ? m.Value : " " + NumberToWords(ParseDigits(m.Value)) + " ");

        // Collapse the padding added around numbers.
        return PyText.CollapseWhitespace(text);
    }
}
