using System.Text;

namespace Yacr.Core.Chat;

/// <summary>The setVoice pool as a spreadsheet-friendly CSV
/// (shorthand, voice label).</summary>
public static class VoicePoolCsv
{
    private static readonly char[] NeedsQuoting = { ',', '"', '\r', '\n' };

    public static string Build(IEnumerable<(string Shorthand, string Label)> rows)
    {
        var sb = new StringBuilder("shorthand,voice_label\r\n");
        foreach (var (shorthand, label) in rows)
            sb.Append(Field(shorthand)).Append(',').Append(Field(label)).Append("\r\n");
        return sb.ToString();
    }

    private static string Field(string value) =>
        value.IndexOfAny(NeedsQuoting) >= 0 ? "\"" + value.Replace("\"", "\"\"") + "\"" : value;
}
