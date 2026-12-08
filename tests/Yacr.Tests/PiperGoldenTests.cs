using System.Text.Json;
using Xunit;
using Yacr.Audio.Piper;

namespace Yacr.Tests;

public class PiperGoldenTests
{
    [NativeFact]
    public void Phonemes_and_ids_match_python_piper()
    {
        var path = Path.Combine(AppContext.BaseDirectory, "Data", "piper_golden.json");
        using var doc = JsonDocument.Parse(File.ReadAllText(path));
        var root = doc.RootElement;
        var voice = root.GetProperty("espeak_voice").GetString()!;
        var idMap = root.GetProperty("phoneme_id_map").EnumerateObject()
            .ToDictionary(p => p.Name, p => p.Value.EnumerateArray().Select(e => e.GetInt64()).ToArray());

        int checkedSentences = 0;
        foreach (var testCase in root.GetProperty("cases").EnumerateArray())
        {
            var text = testCase.GetProperty("text").GetString()!;
            var expected = testCase.GetProperty("sentences").EnumerateArray().ToList();

            var actual = EspeakPhonemizer.Phonemize(voice, text);

            Assert.True(expected.Count == actual.Count, $"sentence count for: {text}");
            for (int i = 0; i < expected.Count; i++)
            {
                Assert.Equal(expected[i].GetProperty("phonemes").GetString(), string.Concat(actual[i]));
                var expectedIds = expected[i].GetProperty("ids").EnumerateArray().Select(e => e.GetInt64()).ToArray();
                Assert.Equal(expectedIds, PhonemeIds.ToIds(actual[i], idMap));
                checkedSentences++;
            }
        }
        Assert.True(checkedSentences >= 12);
    }

    [NativeFact]
    public void Unknown_espeak_voice_throws()
    {
        Assert.Throws<InvalidOperationException>(() => EspeakPhonemizer.Phonemize("no-such-voice-xyz", "hi"));
    }
}
