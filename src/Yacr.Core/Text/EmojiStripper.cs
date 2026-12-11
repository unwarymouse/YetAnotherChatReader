using System.Text;

namespace Yacr.Core.Text;

/// <summary>Removes emoji exactly as Python's
/// <c>emoji.replace_emoji(text, replace="")</c> does (emoji 2.15.0).
/// This is a line-for-line port of that library's <c>tokenize</c>
/// (with <c>keep_zwj=False</c>), including its quirks: a walk down the
/// search tree that ends on a non-emoji node does not fall back to a
/// shorter match, stray variation selectors are dropped, and a ZWJ that
/// joins two emoji splits them into separate matches.</summary>
public static class EmojiStripper
{
    private const int Zwj = 0x200D;
    private const int VariationText = 0xFE0E;
    private const int VariationEmoji = 0xFE0F;

    private sealed class Node
    {
        public readonly Dictionary<int, Node> Next = new();
        public bool HasData;
    }

    /// <param name="Components">emoji string -> is a "component"
    /// (skin tone / hair modifier).</param>
    private sealed record Table(Node Root, Dictionary<string, bool> Components);

    private static readonly Lazy<Table> Data = new(Load);

    private static Table Load()
    {
        var root = new Node();
        var known = new Dictionary<string, bool>(StringComparer.Ordinal);
        using var stream = typeof(EmojiStripper).Assembly.GetManifestResourceStream("Yacr.Core.Text.emoji.txt")
                           ?? throw new InvalidOperationException("Embedded emoji table is missing.");
        using var reader = new StreamReader(stream);
        while (reader.ReadLine() is { } line)
        {
            if (line.Length == 0 || line[0] == '#') continue;
            var parts = line.Split(' ');
            bool component = parts[^1] == "C";
            int count = component ? parts.Length - 1 : parts.Length;
            var node = root;
            var text = new StringBuilder();
            for (int k = 0; k < count; k++)
            {
                int cp = Convert.ToInt32(parts[k], 16);
                text.Append(char.ConvertFromUtf32(cp));
                if (!node.Next.TryGetValue(cp, out var next))
                {
                    next = new Node();
                    node.Next[cp] = next;
                }
                node = next;
            }
            node.HasData = true;
            known[text.ToString()] = component;
        }
        return new Table(root, known);
    }

    public static string RemoveEmoji(string text)
    {
        if (text.Length == 0) return text;
        var table = Data.Value;

        // Code points as Python sees them: a lone surrogate stays itself
        // (EnumerateRunes would turn it into U+FFFD).
        var s = new List<int>(text.Length);
        for (int k = 0; k < text.Length; k++)
        {
            if (char.IsHighSurrogate(text[k]) && k + 1 < text.Length && char.IsLowSurrogate(text[k + 1]))
            {
                s.Add(char.ConvertToUtf32(text[k], text[k + 1]));
                k++;
            }
            else s.Add(text[k]);
        }
        int length = s.Count;

        var output = new StringBuilder(text.Length);
        // Tokens since the last flush, as slices of s.
        var result = new List<(int Start, int Len, bool IsEmoji)>();
        var ignore = new HashSet<int>();

        string TokenText((int Start, int Len, bool IsEmoji) token)
        {
            var sb = new StringBuilder(token.Len * 2);
            for (int k = 0; k < token.Len; k++)
            {
                int cp = s[token.Start + k];
                if (cp is >= 0xD800 and <= 0xDFFF) sb.Append((char)cp);
                else sb.Append(char.ConvertFromUtf32(cp));
            }
            return sb.ToString();
        }

        void Flush()
        {
            foreach (var token in result)
            {
                if (!token.IsEmoji) output.Append(TokenText(token));
            }
            result.Clear();
        }

        int i = 0;
        while (i < length)
        {
            bool consumed = false;
            int ch = s[i];
            bool isComponent = false;

            if (ignore.Contains(i))
            {
                i++;            // a ZWJ between emoji; dropped (keep_zwj=False)
                continue;
            }

            if (table.Root.Next.TryGetValue(ch, out var sub))
            {
                int j = i + 1;
                while (j < length && sub.Next.TryGetValue(s[j], out var deeper))
                {
                    if (ignore.Contains(j)) break;
                    sub = deeper;
                    j++;
                }
                if (sub.HasData)
                {
                    result.Add((i, j - i, true));
                    i = j - 1;
                    consumed = true;
                }
            }
            else if (ch == Zwj && result.Count > 0 && i > 0
                     && table.Root.Next.ContainsKey(s[i - 1])
                     && table.Components.TryGetValue(TokenText(result[^1]), out isComponent))
            {
                // The ZWJ joins emoji that are not one known sequence:
                // mark it ignored and re-tokenize from the emoji before it.
                ignore.Add(i);
                if (isComponent)
                {
                    int back = result[^1].Len + (result.Count >= 2 ? result[^2].Len : 0);
                    i -= back;
                    if (s[i] == Zwj)
                    {
                        i++;
                        result.RemoveAt(result.Count - 1);
                    }
                    else
                    {
                        int remove = Math.Min(2, result.Count);
                        result.RemoveRange(result.Count - remove, remove);
                    }
                }
                else
                {
                    i -= result[^1].Len;
                    result.RemoveAt(result.Count - 1);
                }
                continue;
            }
            else if (result.Count > 0)
            {
                Flush();
            }

            if (!consumed && ch != VariationText && ch != VariationEmoji)
                result.Add((i, 1, false));
            i++;
        }
        Flush();
        return output.ToString();
    }
}
