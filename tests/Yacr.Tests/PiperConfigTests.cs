using Xunit;
using Yacr.Audio.Piper;

namespace Yacr.Tests;

public class PiperConfigTests
{
    private const string Json = """
    {
      "audio": { "sample_rate": 22050, "quality": "medium" },
      "espeak": { "voice": "en-us" },
      "phoneme_type": "espeak",
      "num_symbols": 256,
      "num_speakers": 1,
      "inference": { "noise_scale": 0.667, "length_scale": 1.0, "noise_w": 0.8 },
      "phoneme_id_map": { "_": [0], "^": [1], "$": [2], " ": [3], "a": [14] },
      "language": { "code": "en_US", "name_english": "English" }
    }
    """;

    [Fact]
    public void Parse_reads_all_fields()
    {
        var c = PiperConfig.Parse(Json);

        Assert.Equal(22050, c.SampleRate);
        Assert.Equal("en-us", c.EspeakVoice);
        Assert.Equal("espeak", c.PhonemeType);
        Assert.Equal(1, c.NumSpeakers);
        Assert.Equal(0.667f, c.NoiseScale, 3);
        Assert.Equal(1.0f, c.LengthScale, 3);
        Assert.Equal(0.8f, c.NoiseW, 3);
        Assert.Equal(new long[] { 14 }, c.PhonemeIdMap["a"]);
        Assert.Equal("English", c.LanguageName);
    }

    [Fact]
    public void Parse_uses_piper_defaults_when_inference_block_is_absent()
    {
        var c = PiperConfig.Parse("""
        { "audio": {"sample_rate": 16000}, "espeak": {"voice": "de"},
          "num_symbols": 1, "num_speakers": 1, "phoneme_id_map": {"_": [0]} }
        """);

        Assert.Equal(0.667f, c.NoiseScale, 3);
        Assert.Equal(1.0f, c.LengthScale, 3);
        Assert.Equal(0.8f, c.NoiseW, 3);
        Assert.Equal("espeak", c.PhonemeType);
        Assert.Null(c.LanguageName);
    }

    [Fact]
    public void Parse_throws_on_missing_required_field()
    {
        Assert.Throws<InvalidDataException>(() => PiperConfig.Parse("""{ "audio": {} }"""));
    }

    [Fact]
    public void TryReadLanguageName_tolerates_bad_files()
    {
        var path = Path.Combine(TestDirs.NewTempDir(), "x.onnx.json");
        File.WriteAllText(path, "not json");

        Assert.Null(PiperConfig.TryReadLanguageName(path));
        Assert.Null(PiperConfig.TryReadLanguageName(path + ".missing"));
    }
}
