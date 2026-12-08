using Xunit;
using Yacr.Core;
using Yacr.Audio.Playback;
using Yacr.Core.Chat;
using Yacr.Core.Settings;

namespace Yacr.Tests;

public class VolumeBoostTests
{
    [Fact]
    public void Volume_at_or_below_100_percent_scales_exactly()
    {
        var clip = new AudioClip(new[] { 0.9f, -0.5f, 0.1f }, 24000);

        var half = SpeakWorker.Scale(clip, 0.5f);

        Assert.Equal(new[] { 0.45f, -0.25f, 0.05f }, half.Samples);
    }

    [Fact]
    public void Volume_over_100_percent_boosts_quiet_parts_and_never_clips()
    {
        var clip = new AudioClip(new[] { 0.2f, -0.3f, 0.9f, -1.0f }, 24000);

        var loud = SpeakWorker.Scale(clip, 2.0f).Samples;

        Assert.Equal(0.4f, loud[0], 5);                 // below the knee: plain 2x
        Assert.Equal(-0.6f, loud[1], 5);
        Assert.All(loud, s => Assert.InRange(s, -1f, 1f));
        Assert.True(loud[2] > 0.9f, $"peak {loud[2]}"); // still louder than before
        Assert.InRange(SpeakWorker.SoftLimit(10f), 0.99f, 1f);    // never past full scale
    }

    [Fact]
    public void Custom_voice_volume_keeps_up_to_200_percent()
    {
        var settings = new SettingsStore(Path.Combine(TestDirs.NewTempDir(), "settings.json"));
        settings.SaveCustomVoices(new Dictionary<string, CustomVoice>
        {
            ["loud"] = new("piper:x.onnx", 100, 180),
            ["toohigh"] = new("piper:x.onnx", 100, 500),
        });

        var voices = settings.LoadCustomVoices();

        Assert.Equal(180, voices["loud"].Volume);
        Assert.Equal(200, voices["toohigh"].Volume);
    }
}
