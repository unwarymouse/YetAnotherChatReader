using System.Text.Json;
using Xunit;
using Yacr.Audio.Effects;
using Yacr.Core;
using Yacr.Core.InlineTags;

namespace Yacr.Tests;

public class AudioEffectsTests
{
    private const float Tolerance = 2e-4f;

    private static readonly JsonElement Golden = Load();
    private static readonly int Sr = Golden.GetProperty("sr").GetInt32();
    private static readonly int Step = Golden.GetProperty("step").GetInt32();
    private static readonly float[] MonoInput = DecodeInput();

    private static JsonElement Load()
    {
        var path = Path.Combine(AppContext.BaseDirectory, "Data", "fx_golden.json");
        using var doc = JsonDocument.Parse(File.ReadAllText(path));
        return doc.RootElement.Clone();
    }

    private static float[] DecodeInput()
    {
        var bytes = Convert.FromBase64String(Golden.GetProperty("input_b64").GetString()!);
        var samples = new float[bytes.Length / 4];
        Buffer.BlockCopy(bytes, 0, samples, 0, bytes.Length);
        return samples;
    }

    private static AudioClip Mono() => new((float[])MonoInput.Clone(), Sr);

    /// <summary>The stereo input the generator used: the mono signal panned 0.5.</summary>
    private static AudioClip Stereo() => AudioEffects.ApplyPan(Mono(), 0.5);

    /// <summary>Compare a clip with a golden summary; returns a description
    /// of the first difference, or null when it matches.</summary>
    private static string? Diff(AudioClip actual, JsonElement expected)
    {
        if (actual.SampleRate != expected.GetProperty("sr").GetInt32())
            return $"sample rate {actual.SampleRate}, expected {expected.GetProperty("sr").GetInt32()}";
        if (actual.Channels != expected.GetProperty("channels").GetInt32())
            return $"channels {actual.Channels}, expected {expected.GetProperty("channels").GetInt32()}";
        if (actual.Frames != expected.GetProperty("frames").GetInt32())
            return $"frames {actual.Frames}, expected {expected.GetProperty("frames").GetInt32()}";

        var samples = expected.GetProperty("samples");
        int index = 0;
        float worst = 0;
        int worstAt = -1;
        for (int frame = 0; frame < actual.Frames; frame += Step)
        {
            for (int ch = 0; ch < actual.Channels; ch++)
            {
                float want = samples[index++].GetSingle();
                float got = actual.Samples[frame * actual.Channels + ch];
                float d = Math.Abs(want - got);
                if (d > worst)
                {
                    worst = d;
                    worstAt = frame;
                }
            }
        }
        if (index != samples.GetArrayLength()) return $"compared {index} samples, golden has {samples.GetArrayLength()}";
        return worst > Tolerance ? $"max difference {worst:G4} at frame {worstAt}" : null;
    }

    [Fact]
    public void Every_catalog_effect_is_implemented_and_nothing_extra()
    {
        Assert.Equal(EffectCatalog.Names.OrderBy(n => n), AudioEffects.ImplementedNames.OrderBy(n => n));
    }

    [Fact]
    public void Deterministic_effects_match_numpy_on_mono_input()
    {
        var failures = new List<string>();
        foreach (var effect in Golden.GetProperty("mono").EnumerateObject())
        {
            if (Diff(AudioEffects.Apply(effect.Name, Mono()), effect.Value) is { } diff)
                failures.Add($"{effect.Name}: {diff}");
        }
        Assert.True(failures.Count == 0, string.Join("\n", failures));
    }

    [Fact]
    public void Deterministic_effects_match_numpy_on_stereo_input()
    {
        var failures = new List<string>();
        foreach (var effect in Golden.GetProperty("stereo").EnumerateObject())
        {
            if (Diff(AudioEffects.Apply(effect.Name, Stereo()), effect.Value) is { } diff)
                failures.Add($"{effect.Name}: {diff}");
        }
        Assert.True(failures.Count == 0, string.Join("\n", failures));
    }

    [Fact]
    public void Effect_chains_match_numpy()
    {
        foreach (var chain in Golden.GetProperty("chains").EnumerateArray())
        {
            var names = chain.GetProperty("names").EnumerateArray().Select(n => n.GetString()!).ToList();
            var diff = Diff(AudioEffects.ApplyAll(names, Mono()), chain.GetProperty("result"));
            Assert.True(diff is null, $"{string.Join("+", names)}: {diff}");
        }
    }

    [Fact]
    public void Pan_matches_numpy()
    {
        foreach (var c in Golden.GetProperty("pan").EnumerateArray())
        {
            double pan = c.GetProperty("pan").GetDouble();
            var mono = Diff(AudioEffects.ApplyPan(Mono(), pan), c.GetProperty("mono"));
            var stereo = Diff(AudioEffects.ApplyPan(Stereo(), pan), c.GetProperty("stereo"));
            Assert.True(mono is null, $"pan {pan} mono: {mono}");
            Assert.True(stereo is null, $"pan {pan} stereo: {stereo}");
        }
    }

    [Fact]
    public void Linear_resample_matches_numpy()
    {
        var mono = new AudioClip(MonoInput[..50], Sr);
        var stereoFull = Stereo();
        var stereo = new AudioClip(stereoFull.Samples[..100], Sr, 2);
        foreach (var c in Golden.GetProperty("resample").EnumerateArray())
        {
            int newLen = c.GetProperty("new_len").GetInt32();
            var wantMono = c.GetProperty("mono").EnumerateArray().Select(x => x.GetSingle()).ToArray();
            var wantStereo = c.GetProperty("stereo").EnumerateArray().Select(x => x.GetSingle()).ToArray();

            var gotMono = AudioMath.ResampleLinear(mono, newLen);
            var gotStereo = AudioMath.ResampleLinear(stereo, newLen);

            Assert.Equal(wantMono.Length, gotMono.Samples.Length);
            Assert.Equal(wantStereo.Length, gotStereo.Samples.Length);
            for (int i = 0; i < wantMono.Length; i++) Assert.Equal(wantMono[i], gotMono.Samples[i], 5);
            for (int i = 0; i < wantStereo.Length; i++) Assert.Equal(wantStereo[i], gotStereo.Samples[i], 5);
        }
    }

    [Theory]
    [InlineData("old")]
    [InlineData("whisper")]
    [InlineData("walkie")]
    public void Noise_effects_keep_length_and_stay_in_range(string name)
    {
        foreach (var input in new[] { Mono(), Stereo() })
        {
            var output = AudioEffects.Apply(name, input);

            Assert.Equal(input.Frames, output.Frames);
            Assert.Equal(input.Channels, output.Channels);
            Assert.Equal(Sr, output.SampleRate);
            Assert.All(output.Samples, v => Assert.True(float.IsFinite(v)));
            float peak = output.Samples.Max(Math.Abs);
            Assert.InRange(peak, 0.02f, 1.3f);
        }
    }

    [Fact]
    public void Unknown_blank_and_empty_inputs_pass_through()
    {
        var clip = Mono();

        Assert.Same(clip.Samples, AudioEffects.Apply("not-an-effect", clip).Samples);
        Assert.Same(clip.Samples, AudioEffects.Apply("", clip).Samples);
        Assert.Same(clip.Samples, AudioEffects.Apply(null, clip).Samples);
        Assert.Same(clip.Samples, AudioEffects.ApplyAll(null, clip).Samples);
        Assert.Same(clip.Samples, AudioEffects.ApplyPan(clip, 0).Samples);

        var empty = new AudioClip(Array.Empty<float>(), Sr);
        Assert.Empty(AudioEffects.Apply("radio", empty).Samples);
        Assert.Empty(AudioEffects.ApplyPan(empty, 1).Samples);
    }

    [Fact]
    public void Effect_names_are_case_insensitive_and_trimmed()
    {
        var a = AudioEffects.Apply("  RADIO ", Mono());
        var b = AudioEffects.Apply("radio", Mono());

        Assert.Equal(b.Samples, a.Samples);
    }
}
