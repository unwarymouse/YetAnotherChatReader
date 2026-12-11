using System.Globalization;
using System.Text.RegularExpressions;

namespace Yacr.Core.Text;

/// <summary>Python numeric semantics the inline-tag port depends on.</summary>
public static partial class PyNumber
{
    // Digits may be separated by single underscores; a mantissa needs at
    // least one digit; an exponent is optional.
    [GeneratedRegex(@"^[+-]?(?:[0-9](?:_?[0-9])*\.?(?:[0-9](?:_?[0-9])*)?|\.[0-9](?:_?[0-9])*)(?:[eE][+-]?[0-9](?:_?[0-9])*)?$")]
    private static partial Regex FloatRegex();

    /// <summary>What Python's <c>int()</c> and <c>float()</c> do to their
    /// input first: any Unicode decimal digit ("\uFF12", "\U0001D7D0")
    /// becomes its ASCII digit and any whitespace a space. Other text is
    /// left for the parser to reject.</summary>
    public static string ToAsciiDigits(string text)
    {
        bool plain = true;
        foreach (char c in text)
        {
            if (c >= 0x7F || PyText.IsSpace(c)) { plain = false; break; }
        }
        if (plain) return text;
        var sb = new System.Text.StringBuilder(text.Length);
        foreach (var r in text.EnumerateRunes())
        {
            if (System.Text.Rune.GetUnicodeCategory(r) == UnicodeCategory.DecimalDigitNumber)
                sb.Append((char)('0' + (int)System.Text.Rune.GetNumericValue(r)));
            else if (r.IsBmp && PyText.IsSpace((char)r.Value))
                sb.Append(' ');
            else
                sb.Append(r.ToString());
        }
        return sb.ToString();
    }

    [GeneratedRegex(@"^[+-]?[0-9](?:_?[0-9])*$")]
    private static partial Regex IntRegex();

    /// <summary><c>int(text)</c> for a str; false where Python raises
    /// ValueError ("1.0", "1e3", "nan", "").</summary>
    public static bool TryInt(string? text, out System.Numerics.BigInteger value)
    {
        value = default;
        if (text is null) return false;
        string s = ToAsciiDigits(text).Trim();
        if (!IntRegex().IsMatch(s)) return false;
        value = System.Numerics.BigInteger.Parse(s.Replace("_", ""), NumberStyles.AllowLeadingSign,
            CultureInfo.InvariantCulture);
        return true;
    }

    /// <summary><c>float(text)</c>; false where Python raises ValueError.</summary>
    public static bool TryFloat(string? text, out double value)
    {
        value = 0;
        if (text is null) return false;
        string s = ToAsciiDigits(text).Trim();
        if (s.Length == 0) return false;

        string unsigned = s.TrimStart('+', '-');
        if (s.Length - unsigned.Length <= 1)
        {
            bool negative = s[0] == '-';
            switch (unsigned.ToLowerInvariant())
            {
                case "inf":
                case "infinity":
                    value = negative ? double.NegativeInfinity : double.PositiveInfinity;
                    return true;
                case "nan":
                    value = double.NaN;
                    return true;
            }
        }
        if (!FloatRegex().IsMatch(s)) return false;
        return double.TryParse(s.Replace("_", ""), NumberStyles.Float, CultureInfo.InvariantCulture, out value);
    }

    /// <summary><c>round(x)</c>: half to even.</summary>
    public static double Round(double x) => Math.Round(x, MidpointRounding.ToEven);

    /// <summary><c>min(a, b)</c>: b only when b &lt; a (so NaN in b is ignored).</summary>
    public static double Min(double a, double b) => b < a ? b : a;

    /// <summary><c>max(a, b)</c>: b only when b &gt; a (so NaN in b is ignored).</summary>
    public static double Max(double a, double b) => b > a ? b : a;
}
