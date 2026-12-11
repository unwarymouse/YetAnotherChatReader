using System.Text;

namespace Yacr.Core.Text;

/// <summary>A replacement string with Python <c>re.sub</c> template
/// semantics for a pattern that has no capture groups: backslash escapes
/// are processed, <c>\g&lt;0&gt;</c> is the whole match, any other group
/// reference or unknown letter escape is an error. (.NET's own
/// <c>$1</c> substitution syntax is treated as literal text.)</summary>
public sealed class PythonTemplate
{
    /// <summary>Literal pieces; a null entry stands for the whole match.</summary>
    private readonly List<string?> _parts;

    private PythonTemplate(List<string?> parts) => _parts = parts;

    public string Expand(string wholeMatch)
    {
        if (_parts.Count == 1 && _parts[0] is { } only) return only;
        var sb = new StringBuilder();
        foreach (var part in _parts) sb.Append(part ?? wholeMatch);
        return sb.ToString();
    }

    private static bool IsOctal(char c) => c is >= '0' and <= '7';

    public static bool TryParse(string template, out PythonTemplate? parsed, out string error)
    {
        parsed = null;
        error = "";
        var parts = new List<string?>();
        var literal = new StringBuilder();
        int i = 0;
        while (i < template.Length)
        {
            char c = template[i];
            if (c != '\\')
            {
                literal.Append(c);
                i++;
                continue;
            }
            if (i + 1 >= template.Length)
            {
                error = "bad escape (end of pattern)";
                return false;
            }
            char n = template[i + 1];
            if (n == 'g')
            {
                int close = i + 2 < template.Length && template[i + 2] == '<' ? template.IndexOf('>', i + 3) : -1;
                if (close < 0)
                {
                    error = "missing group name";
                    return false;
                }
                string name = template[(i + 3)..close];
                // Python reads ASCII digits as a number, so "00" is group 0 too.
                if (name.Length == 0 || !name.All(char.IsAsciiDigit) || name.TrimStart('0').Length > 0)
                {
                    error = $"invalid group reference {name}";
                    return false;
                }
                parts.Add(literal.ToString());
                literal.Clear();
                parts.Add(null);
                i = close + 1;
            }
            else if (n == '0')
            {
                // Octal escape: up to two more octal digits.
                int j = i + 2, value = 0;
                while (j < template.Length && j < i + 4 && IsOctal(template[j]))
                {
                    value = value * 8 + (template[j] - '0');
                    j++;
                }
                literal.Append((char)value);
                i = j;
            }
            else if (char.IsAsciiDigit(n))
            {
                // \NNN with three octal digits (first 0-3) is a character;
                // anything else is a group reference, and there are no groups.
                if (n <= '3' && i + 3 < template.Length && IsOctal(template[i + 2]) && IsOctal(template[i + 3]))
                {
                    int value = (n - '0') * 64 + (template[i + 2] - '0') * 8 + (template[i + 3] - '0');
                    literal.Append((char)value);
                    i += 4;
                }
                else
                {
                    error = $"invalid group reference {n}";
                    return false;
                }
            }
            else
            {
                switch (n)
                {
                    case '\\': literal.Append('\\'); break;
                    case 'a': literal.Append('\a'); break;
                    case 'b': literal.Append('\b'); break;
                    case 'f': literal.Append('\f'); break;
                    case 'n': literal.Append('\n'); break;
                    case 'r': literal.Append('\r'); break;
                    case 't': literal.Append('\t'); break;
                    case 'v': literal.Append('\v'); break;
                    default:
                        if (char.IsAsciiLetter(n))
                        {
                            error = $"bad escape \\{n}";
                            return false;
                        }
                        literal.Append('\\').Append(n);   // e.g. "\." stays as typed
                        break;
                }
                i += 2;
            }
        }
        parts.Add(literal.ToString());
        parsed = new PythonTemplate(parts);
        return true;
    }
}
