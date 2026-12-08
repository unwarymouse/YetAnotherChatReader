using Xunit;
using Yacr.Audio.Engines;

namespace Yacr.Tests;

public class SapiEngineTests
{
    [Theory]
    [InlineData(50, -10)]
    [InlineData(75, -5)]
    [InlineData(100, 0)]
    [InlineData(150, 5)]
    [InlineData(200, 10)]
    [InlineData(10, -10)]     // clamped
    [InlineData(400, 10)]     // clamped
    [InlineData(105, 0)]      // 0.5 rounds to even, as Python round()
    [InlineData(115, 2)]      // 1.5 rounds to even
    public void SliderToRate_matches_python_mapping(int slider, int rate)
    {
        Assert.Equal(rate, SapiEngine.SliderToRate(slider));
    }

    [Fact]
    public void Discover_and_synth_work_when_a_sapi_voice_is_installed()
    {
        using var engine = new SapiEngine();
        var voices = engine.Discover();
        if (voices.Count == 0) return;   // machine without SAPI voices: nothing to check

        Assert.All(voices, v =>
        {
            Assert.Equal("sapi", v.Kind);
            Assert.StartsWith("[SAPI] ", v.Label);
            Assert.False(string.IsNullOrEmpty(v.Id));
        });

        var clip = engine.Synth("Hello from the speech engine.", voices[0], 100);

        Assert.NotNull(clip);
        Assert.Equal(22050, clip!.Value.SampleRate);
        Assert.Equal(1, clip.Value.Channels);
        Assert.InRange(clip.Value.DurationSeconds, 0.5, 8.0);
        Assert.True(clip.Value.Samples.Max(Math.Abs) > 0.05f);
    }

    [Fact]
    public void Synth_throws_for_an_unknown_voice()
    {
        using var engine = new SapiEngine();
        if (engine.Discover().Count == 0) return;
        var ghost = new Yacr.Core.Voices.VoiceInfo("sapi", "No Such Voice 12345", "[SAPI] ghost");

        Assert.Throws<ArgumentException>(() => engine.Synth("hi", ghost, 100));
    }
}
