using System.Text.Json;
using Xunit;
using Yacr.Audio.Effects;
using Yacr.Audio.Music;
using Yacr.Audio.Playback;
using Yacr.Core;

namespace Yacr.Tests;

public class MusicMixerTests
{
    private const float Tolerance = 2e-4f;

    private static readonly JsonElement Golden = Load();

    private static JsonElement Load()
    {
        var path = Path.Combine(AppContext.BaseDirectory, "Data", "mixer_golden.json");
        using var doc = JsonDocument.Parse(File.ReadAllText(path));
        return doc.RootElement.Clone();
    }

    private static float[] Floats(JsonElement b64)
    {
        var bytes = Convert.FromBase64String(b64.GetString()!);
        var samples = new float[bytes.Length / 4];
        Buffer.BlockCopy(bytes, 0, samples, 0, bytes.Length);
        return samples;
    }

    private static MusicStateChange Change(JsonElement args)
    {
        double? Num(string name) => args.TryGetProperty(name, out var v) ? v.GetDouble() : null;
        return new MusicStateChange
        {
            VolumeOverride = Num("volume_override"),
            Pan = Num("pan"),
            SpeedMult = Num("speed_mult"),
            PitchMult = Num("pitch_mult"),
            Effects = args.TryGetProperty("effects", out var e)
                ? e.EnumerateArray().Select(x => x.GetString()!).ToList()
                : null,
            StartFadeout = Num("start_fadeout"),
            PendingFadein = Num("pending_fadein"),
            StartPause = Num("start_pause"),
        };
    }

    [Fact]
    public void Rendered_blocks_match_the_python_mixer_for_the_scripted_sequence()
    {
        int sr = Golden.GetProperty("sr").GetInt32();
        var clips = Golden.GetProperty("clips").EnumerateObject()
            .ToDictionary(p => p.Name, p => new AudioClip(Floats(p.Value), sr));
        var expectedBlocks = Golden.GetProperty("blocks").EnumerateArray().Select(Floats).ToList();
        using var mixer = new MusicMixer { AutoStart = false };

        var failures = new List<string>();
        int block = 0, stepIndex = 0;
        // The Python mixer ran effects on each 512-frame block, which broke
        // delays, sweeps and pitch; this mixer runs them on the whole clip
        // (tested below), so blocks rendered with effects on are not compared.
        bool effectsOn = false;
        foreach (var step in Golden.GetProperty("script").EnumerateArray())
        {
            string op = step[0].GetString()!;
            switch (op)
            {
                case "render":
                    int frames = step[1].GetInt32();
                    var output = new float[frames * 2];
                    mixer.Render(output, frames);
                    var want = expectedBlocks[block];
                    float worst = 0f;
                    for (int i = 0; i < output.Length; i++) worst = Math.Max(worst, Math.Abs(output[i] - want[i]));
                    if (!effectsOn && (want.Length != output.Length || worst > Tolerance))
                        failures.Add($"block {block} (script step {stepIndex}): max difference {worst:G4}");
                    block++;
                    break;
                case "set_music":
                    mixer.SetMusic(clips[step[1].GetString()!], step[2].GetDouble());
                    break;
                case "update":
                    var change = Change(step[1]);
                    if (change.Effects is { } fx) effectsOn = fx.Count > 0;
                    mixer.UpdateState(change);
                    break;
                case "clear":
                    mixer.ClearMusic(step[1].GetBoolean());
                    break;
            }
            stepIndex++;
        }

        Assert.Equal(expectedBlocks.Count, block);
        Assert.True(failures.Count == 0, string.Join("\n", failures));
    }

    [Fact]
    public void ResampleRate_matches_python()
    {
        var resample = Golden.GetProperty("resample");
        var input = Floats(resample.GetProperty("input"));
        foreach (var c in resample.GetProperty("cases").EnumerateArray())
        {
            var want = Floats(c.GetProperty("output"));
            var got = AudioMath.ResampleRate(input, c.GetProperty("src_sr").GetInt32(), c.GetProperty("dst_sr").GetInt32());

            Assert.Equal(want.Length, got.Length);
            for (int i = 0; i < want.Length; i++) Assert.Equal(want[i], got[i], 5);
        }
    }

    [Fact]
    public void Silent_until_music_is_set_and_after_it_is_cleared()
    {
        using var mixer = new MusicMixer { AutoStart = false };
        var output = Enumerable.Repeat(9f, 200).ToArray();

        mixer.Render(output, 100);
        Assert.All(output, v => Assert.Equal(0f, v));
        Assert.False(mixer.HasMusic);

        mixer.SetMusic(new AudioClip(Enumerable.Repeat(0.5f, 4000).ToArray(), 24000), 0.5);
        mixer.Render(output, 100);
        Assert.True(mixer.HasMusic);
        Assert.All(output, v => Assert.Equal(0.25f, v, 5));

        mixer.ClearMusic();
        mixer.Render(output, 100);
        Assert.All(output, v => Assert.Equal(0f, v));
    }

    [Fact]
    public void Settings_for_the_next_music_survive_a_clear_waiting_on_a_fade()
    {
        using var mixer = new MusicMixer { AutoStart = false };
        var clip = new AudioClip(Enumerable.Repeat(0.5f, 48000).ToArray(), 24000);
        mixer.SetMusic(clip, 1.0);
        mixer.UpdateState(new MusicStateChange { StartFadeout = 1.0 });
        mixer.ClearMusic();                                    // waits on the fade

        mixer.UpdateState(new MusicStateChange { VolumeOverride = 0.5 });   // the next message
        mixer.SetMusic(clip, 1.0);
        var output = new float[200];
        mixer.Render(output, 100);

        Assert.All(output, v => Assert.Equal(0.25f, v, 4));
    }

    [Fact]
    public void Stereo_and_other_rate_music_is_converted_on_set()
    {
        using var mixer = new MusicMixer { AutoStart = false };
        var stereo = new float[2 * 8000];                  // 1 s at 8 kHz, L=0.4 R=0.2
        for (int i = 0; i < 8000; i++)
        {
            stereo[i * 2] = 0.4f;
            stereo[i * 2 + 1] = 0.2f;
        }

        mixer.SetMusic(new AudioClip(stereo, 8000, 2), 1.0);
        var output = new float[200];
        mixer.Render(output, 100);

        Assert.All(output, v => Assert.Equal(0.3f, v, 4));
    }

    [Fact]
    public void Music_loops_when_it_reaches_the_end()
    {
        using var mixer = new MusicMixer { AutoStart = false };
        var ramp = Enumerable.Range(0, 300).Select(i => i / 1000f).ToArray();
        mixer.SetMusic(new AudioClip(ramp, 24000), 1.0);
        var output = new float[2 * 512];

        mixer.Render(output, 512);

        Assert.Equal(0.299f, output[299 * 2], 5);
        Assert.Equal(0f, output[300 * 2], 5);              // wrapped to the start
        Assert.Equal(0.211f, output[511 * 2], 5);
    }

    private static float[] Tone(int length) =>
        Enumerable.Range(0, length).Select(i => (float)(0.5 * Math.Sin(i * 0.05))).ToArray();

    [Fact]
    public void Effects_apply_to_the_whole_clip_so_an_echo_is_heard()
    {
        using var mixer = new MusicMixer { AutoStart = false };
        var music = Tone(24000);                           // 1 s; the echo is 250 ms
        mixer.SetMusic(new AudioClip(music, 24000), 1.0);
        mixer.UpdateState(new MusicStateChange { Effects = new List<string> { "echo" } });
        var want = AudioMath.ToMono(AudioEffects.ApplyAll(new[] { "echo" }, new AudioClip(music, 24000)));

        var output = new float[2 * 24000];
        mixer.Render(output, 24000);

        float worst = 0f;
        for (int i = 0; i < 24000; i++) worst = Math.Max(worst, Math.Abs(output[i * 2] - want[i]));
        Assert.True(worst < 1e-4f, $"max difference {worst}");
    }

    [Fact]
    public void Pitch_effects_speed_up_the_music()
    {
        using var mixer = new MusicMixer { AutoStart = false };
        var ramp = Enumerable.Range(0, 24000).Select(i => i / 24000f).ToArray();
        mixer.SetMusic(new AudioClip(ramp, 24000), 1.0);
        mixer.UpdateState(new MusicStateChange { Effects = new List<string> { "pitch_chipmunk" } });

        var output = new float[2 * 1000];
        mixer.Render(output, 1000);

        // 1.6x: 1000 frames out read about 1600 samples of the ramp.
        Assert.Equal(1600 / 24000f, output[999 * 2], 2);
    }
}
