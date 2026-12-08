using Xunit;
using Yacr.Audio.Engines;
using Yacr.Audio.Piper;
using Yacr.Core.Voices;

namespace Yacr.Tests;

public class PiperEngineTests
{
    [Fact]
    public void Discover_lists_onnx_files_with_language_label()
    {
        var dir = TestDirs.NewTempDir();
        File.WriteAllText(Path.Combine(dir, "b_voice.onnx"), "");
        File.WriteAllText(Path.Combine(dir, "b_voice.onnx.json"),
            """{ "language": { "name_english": "English" } }""");
        Directory.CreateDirectory(Path.Combine(dir, "sub"));
        File.WriteAllText(Path.Combine(dir, "sub", "a_voice.onnx"), "");
        using var engine = new PiperEngine(dir);

        var voices = engine.Discover();

        Assert.Equal(2, voices.Count);
        Assert.Equal("b_voice.onnx", voices[0].Id);
        Assert.Equal("[Piper] b_voice  (English)", voices[0].Label);
        Assert.Equal("piper", voices[0].Kind);
        Assert.Equal(Path.Combine(dir, "b_voice.onnx"), voices[0].FilePath);
        Assert.Equal("a_voice.onnx", voices[1].Id);
        Assert.Equal("[Piper] a_voice", voices[1].Label);
    }

    [Fact]
    public void Discover_returns_empty_when_folder_is_missing()
    {
        using var engine = new PiperEngine(Path.Combine(TestDirs.NewTempDir(), "nope"));

        Assert.Empty(engine.Discover());
    }

    [Fact]
    public void NormalizeLikePiper_scales_to_full_range_with_int16_rounding()
    {
        var audio = new[] { 0.25f, -0.5f, 0.0f };

        PiperVoiceModel.NormalizeLikePiper(audio);

        Assert.Equal(16383 / 32768f, audio[0], 6);    // 0.5 * 32767 truncated
        Assert.Equal(-32767 / 32768f, audio[1], 6);
        Assert.Equal(0f, audio[2]);
    }

    [Fact]
    public void NormalizeLikePiper_zeroes_silence()
    {
        var audio = new[] { 1e-10f, -1e-10f };

        PiperVoiceModel.NormalizeLikePiper(audio);

        Assert.All(audio, v => Assert.Equal(0f, v));
    }

    [VoiceFact]
    public void Synth_produces_normalized_speech_at_the_voice_sample_rate()
    {
        using var engine = new PiperEngine(TestVoices.VoicesDir);
        var voice = engine.Discover().First(v => v.Id == TestVoices.AnyId);

        var clip = engine.Synth("Hello world, this is a test.", voice, 100);

        Assert.NotNull(clip);
        Assert.Equal(ConfigSampleRate(TestVoices.Any!), clip!.Value.SampleRate);
        Assert.Equal(1, clip.Value.Channels);
        Assert.InRange(clip.Value.DurationSeconds, 0.8, 6.0);
        Assert.InRange(clip.Value.Samples.Max(Math.Abs), 0.95f, 1.0f);
    }

    [VoiceFact]
    public void Faster_slider_speed_gives_shorter_audio()
    {
        using var engine = new PiperEngine(TestVoices.VoicesDir);
        var voice = engine.Discover().First(v => v.Id == TestVoices.AnyId);
        const string text = "The quick brown fox jumps over the lazy dog.";

        var normal = engine.Synth(text, voice, 100)!.Value;
        var fast = engine.Synth(text, voice, 200)!.Value;

        Assert.True(fast.DurationSeconds < normal.DurationSeconds * 0.75,
            $"fast={fast.DurationSeconds:F2}s normal={normal.DurationSeconds:F2}s");
    }

    [VoiceFact]
    public void Synth_throws_for_a_missing_voice_file()
    {
        using var engine = new PiperEngine(TestVoices.VoicesDir);
        var ghost = new VoiceInfo("piper", "ghost.onnx", "[Piper] ghost");

        Assert.Throws<FileNotFoundException>(() => engine.Synth("hi", ghost, 100));
    }

    /// <summary>audio.sample_rate from the voice's .onnx.json.</summary>
    private static int ConfigSampleRate(string onnxPath)
    {
        using var doc = System.Text.Json.JsonDocument.Parse(File.ReadAllText(onnxPath + ".json"));
        return doc.RootElement.GetProperty("audio").GetProperty("sample_rate").GetInt32();
    }
}
