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

    /// <summary><c>float(text)</c>; false where Python raises ValueError.</summary>
    public static bool TryFloat(string? text, out double value)
    {
        value = 0;
        if (text is null) return false;
        string s = text.Trim();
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
