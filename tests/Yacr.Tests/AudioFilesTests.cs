using Xunit;
using Yacr.Audio.Effects;
using Yacr.Audio.Playback;
using Yacr.Core;

namespace Yacr.Tests;

public class AudioFilesTests
{
    [Fact]
    public void Wav_mono_round_trips()
    {
        var path = Path.Combine(TestDirs.NewTempDir(), "tone.wav");
        var tone = TestAudio.Tone(4000, 16000);
        TestAudio.WriteWav(path, tone, 16000);

        var clip = AudioFiles.Read(path);

        Assert.Equal(16000, clip.SampleRate);
        Assert.Equal(1, clip.Channels);
        Assert.Equal(4000, clip.Frames);
        // 16-bit PCM: allow one quantization step.
        for (int i = 0; i < 4000; i += 97) Assert.InRange(clip.Samples[i], tone[i] - 0.001f, tone[i] + 0.001f);
    }

    [Fact]
    public void Wav_stereo_keeps_both_channels()
    {
        var path = Path.Combine(TestDirs.NewTempDir(), "stereo.wav");
        var interleaved = new float[2000];
        for (int i = 0; i < 1000; i++)
        {
            interleaved[i * 2] = 0.5f;
            interleaved[i * 2 + 1] = -0.25f;
        }
        TestAudio.WriteWav(path, interleaved, 8000, channels: 2);

        var clip = AudioFiles.Read(path);

        Assert.Equal(2, clip.Channels);
        Assert.Equal(1000, clip.Frames);
        Assert.Equal(0.5f, clip.Samples[200], 3);
        Assert.Equal(-0.25f, clip.Samples[201], 3);
    }

    [Fact]
    public void Ogg_vorbis_is_decoded()
    {
        var clip = AudioFiles.Read(Path.Combine(AppContext.BaseDirectory, "Data", "tone.ogg"));

        Assert.Equal(22050, clip.SampleRate);
        Assert.Equal(1, clip.Channels);
        Assert.InRange(clip.Frames, 5400, 5600);
        Assert.InRange(clip.Samples.Max(Math.Abs), 0.3f, 0.5f);
    }

    [Fact]
    public void Missing_and_unsupported_files_throw()
    {
        var dir = TestDirs.NewTempDir();
        Assert.ThrowsAny<IOException>(() => AudioFiles.Read(Path.Combine(dir, "nope.wav")));

        var opus = Path.Combine(dir, "clip.opus");
        File.WriteAllText(opus, "x");
        Assert.Throws<NotSupportedException>(() => AudioFiles.Read(opus));
    }

    [Fact]
    public void ToMono_averages_channels_and_ResampleRate_changes_length()
    {
        var stereo = new AudioClip(new[] { 1f, 0f, 0.5f, 0.5f, -1f, 1f }, 8000, 2);

        Assert.Equal(new[] { 0.5f, 0.5f, 0f }, AudioMath.ToMono(stereo));
        Assert.Equal(300, AudioMath.ResampleRate(new float[100], 8000, 24000).Length);
        Assert.Equal(100, AudioMath.ResampleRate(new float[100], 24000, 24000).Length);
        Assert.Empty(AudioMath.ResampleRate(Array.Empty<float>(), 8000, 24000));
    }
}
