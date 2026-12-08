using System.Text.Json;
using Xunit;

namespace Yacr.Tests;

/// <summary>Access to Data/chat_golden.json (produced from the Python app
/// by tools/gen_chat_golden.py).</summary>
internal static class GoldenData
{
    public static readonly JsonElement Chat = Load("chat_golden.json");

    private static JsonElement Load(string name)
    {
        var path = Path.Combine(AppContext.BaseDirectory, "Data", name);
        using var doc = JsonDocument.Parse(File.ReadAllText(path));
        return doc.RootElement.Clone();
    }

    /// <summary>JSON-escaped form so invisible characters show in failures.</summary>
    public static string Show(string s) => JsonSerializer.Serialize(s);

    /// <summary>Run <paramref name="fn"/> over every [input, expected] pair
    /// in <paramref name="section"/> and report all mismatches at once.</summary>
    public static void CheckPairs(string section, Func<string, string> fn)
    {
        var failures = new List<string>();
        int count = 0;
        foreach (var pair in Chat.GetProperty(section).EnumerateArray())
        {
            count++;
            string input = pair[0].GetString()!;
            string expected = pair[1].GetString()!;
            string actual = fn(input);
            if (actual != expected)
                failures.Add($"{Show(input)} => {Show(actual)}, expected {Show(expected)}");
        }
        Assert.True(count > 0, $"no golden cases in section '{section}'");
        Assert.True(failures.Count == 0, $"{section}: {failures.Count} mismatch(es)\n" + string.Join("\n", failures));
    }
}
