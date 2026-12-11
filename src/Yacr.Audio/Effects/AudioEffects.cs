using System.Numerics;
using MathNet.Numerics.IntegralTransforms;
using Yacr.Core;

namespace Yacr.Audio.Effects;

/// <summary>The inline DSP effects (port of
/// <c>controllers/audio_effects.py</c>). Each effect takes one array per
/// channel plus the sample rate and returns the processed channels and
/// the (possibly changed) sample rate: the pitch effects only change the
/// rate, which shifts pitch and speed together on playback.</summary>
public static class AudioEffects
{
    private delegate (float[][] Audio, int SampleRate) EffectFn(float[][] audio, int sr);

    private static readonly (int Ms, float Decay)[] CaveTaps =
        { (80, 0.55f), (130, 0.4f), (200, 0.3f), (320, 0.22f), (480, 0.15f) };

    private static readonly (int Ms, float Decay)[] HallTaps =
    {
        (50, 0.50f), (95, 0.45f), (160, 0.40f), (245, 0.35f), (370, 0.28f),
        (540, 0.22f), (760, 0.16f), (1050, 0.12f), (1450, 0.08f), (1900, 0.05f),
    };

    private static readonly (int Ms, float Decay)[] EchoTaps = { (250, 0.55f) };
    private static readonly (int Ms, float Decay)[] SlapbackTaps = { (80, 0.45f) };

    private static readonly Dictionary<string, EffectFn> Table = new(StringComparer.Ordinal)
    {
        ["radio"] = Radio,
        ["phone"] = (a, sr) => (PerChannel(a, x => Bandpass(x, sr, 300.0, 3400.0)), sr),
        ["muffled"] = (a, sr) => (PerChannel(a, x => Bandpass(x, sr, 0.0, 600.0)), sr),
        ["tinny"] = (a, sr) => (PerChannel(a, x => Bandpass(x, sr, 2000.0, sr / 2.0)), sr),
        ["megaphone"] = Megaphone,
        ["old"] = Old,
        ["whisper"] = Whisper,
        ["nasal"] = Nasal,
        ["walkie"] = Walkie,
        ["bass"] = (a, sr) => (NormalizePeak(PerChannel(a, x => Shelf(x, sr, 200.0, 6.0, low: true))), sr),
        ["treble"] = (a, sr) => (NormalizePeak(PerChannel(a, x => Shelf(x, sr, 4000.0, 6.0, low: false))), sr),
        ["clip"] = (a, sr) => (Map(a, v => Math.Clamp(v * 4.0f, -1.0f, 1.0f)), sr),
        ["overdrive"] = Overdrive,
        ["robot"] = (a, sr) => (Modulate(a, sr, 30.0, s => s), sr),
        ["tremolo"] = (a, sr) => (Modulate(a, sr, 5.0, s => 0.75f + 0.25f * s), sr),
        ["vibrato"] = (a, sr) => (PerChannel(a, x => Vibrato(x, sr)), sr),
        ["flanger"] = (a, sr) => (PerChannel(a, x => Flanger(x, sr)), sr),
        ["chop"] = (a, sr) => (Modulate(a, sr, 8.0, s => (s >= 0 ? 1.0f : 0.0f) * 0.95f + 0.05f), sr),
        ["bitcrush"] = Bitcrush,
        ["underwater"] = Underwater,
        ["cave"] = (a, sr) => (NormalizePeak(Taps(a, sr, CaveTaps)), sr),
        ["hall"] = (a, sr) => (NormalizePeak(Taps(a, sr, HallTaps)), sr),
        ["echo"] = (a, sr) => (NormalizePeak(Taps(a, sr, EchoTaps)), sr),
        ["slapback"] = (a, sr) => (NormalizePeak(Taps(a, sr, SlapbackTaps)), sr),
        ["stutter"] = Stutter,
        ["reverse"] = (a, sr) => (PerChannel(a, x => x.Reverse().ToArray()), sr),
        ["pitch_high"] = PitchShift(1.3),
        ["pitch_low"] = PitchShift(0.7),
        ["pitch_chipmunk"] = PitchShift(1.6),
        ["pitch_demon"] = PitchShift(0.55),
    };

    /// <summary>Standard-normal noise; replaceable in tests.</summary>
    internal static Func<int, float[]> Gaussian { get; set; } = n =>
    {
        var noise = new float[n];
        for (int i = 0; i < n; i++)
        {
            double u1 = 1.0 - Random.Shared.NextDouble();
            double u2 = Random.Shared.NextDouble();
            noise[i] = (float)(Math.Sqrt(-2.0 * Math.Log(u1)) * Math.Cos(2.0 * Math.PI * u2));
        }
        return noise;
    };

    public static IReadOnlyCollection<string> ImplementedNames => Table.Keys;

    /// <summary>Apply one effect by canonical name. Unknown or blank
    /// names and empty audio pass through unchanged.</summary>
    public static AudioClip Apply(string? name, AudioClip clip)
    {
        if (string.IsNullOrEmpty(name)) return clip;
        if (!Table.TryGetValue(name.Trim().ToLowerInvariant(), out var effect)) return clip;
        if (clip.Samples.Length == 0) return clip;
        var (audio, sr) = effect(AudioMath.Split(clip), clip.SampleRate);
        return AudioMath.Join(audio, sr);
    }

    /// <summary>Most effects one clip takes, so a chat tag repeating an
    /// effect cannot make playback take minutes of work.</summary>
    public const int MaxChain = 8;

    private const int MaxRateFactor = 4;

    /// <summary>Apply effects in order (at most <see cref="MaxChain"/>).</summary>
    public static AudioClip ApplyAll(IEnumerable<string>? names, AudioClip clip)
    {
        if (names is null) return clip;
        int original = clip.SampleRate;
        foreach (var name in names.Take(MaxChain)) clip = Apply(name, clip);
        // Stacked pitch shifts: keep within 4x either way, or a clip could
        // play for many minutes (or overflow the output format).
        int rate = Math.Clamp(clip.SampleRate, Math.Max(1, original / MaxRateFactor), original * MaxRateFactor);
        return rate == clip.SampleRate ? clip : new AudioClip(clip.Samples, rate, clip.Channels);
    }

    /// <summary>Equal-power stereo placement: -1 left, 0 centre (no-op),
    /// +1 right. Mono becomes stereo.</summary>
    public static AudioClip ApplyPan(AudioClip clip, double pan)
    {
        if (pan == 0 || clip.Samples.Length == 0) return clip;
        pan = Math.Max(-1.0, Math.Min(1.0, pan));
        double angle = (pan + 1.0) * (Math.PI / 4.0);
        float left = (float)Math.Cos(angle);
        float right = (float)Math.Sin(angle);

        if (clip.Channels == 1)
        {
            var stereo = new float[clip.Samples.Length * 2];
            for (int i = 0; i < clip.Samples.Length; i++)
            {
                stereo[i * 2] = clip.Samples[i] * left;
                stereo[i * 2 + 1] = clip.Samples[i] * right;
            }
            return new AudioClip(stereo, clip.SampleRate, 2);
        }
        if (clip.Channels == 2)
        {
            // Whole frames only: a dangling half frame is dropped, as Apply does.
            var scaled = new float[clip.Samples.Length - clip.Samples.Length % 2];
            for (int i = 0; i + 1 < scaled.Length; i += 2)
            {
                scaled[i] = clip.Samples[i] * left;
                scaled[i + 1] = clip.Samples[i + 1] * right;
            }
            return clip with { Samples = scaled };
        }
        return clip;
    }

    // ---- Building blocks -------------------------------------------------

    private static float[][] PerChannel(float[][] audio, Func<float[], float[]> fn) =>
        audio.Select(fn).ToArray();

    private static float[][] Map(float[][] audio, Func<float, float> fn) =>
        PerChannel(audio, x =>
        {
            var y = new float[x.Length];
            for (int i = 0; i < x.Length; i++) y[i] = fn(x[i]);
            return y;
        });

    /// <summary>Scale down so the loudest sample is 1.0 (never up).</summary>
    private static float[][] NormalizePeak(float[][] audio)
    {
        float peak = 0f;
        foreach (var channel in audio)
        {
            foreach (var v in channel) peak = Math.Max(peak, Math.Abs(v));
        }
        return peak > 1.0f ? Map(audio, v => v / peak) : audio;
    }

    /// <summary>sin(2*pi*hz*t) for each frame, in float32 like numpy.</summary>
    private static float[] Sine(int frames, int sr, double hz)
    {
        float w = (float)(2.0 * Math.PI * hz);
        var s = new float[frames];
        for (int i = 0; i < frames; i++) s[i] = MathF.Sin(w * (i / (float)sr));
        return s;
    }

    /// <summary>Multiply every channel by a gain derived from a sine LFO.</summary>
    private static float[][] Modulate(float[][] audio, int sr, double hz, Func<float, float> shape)
    {
        var lfo = Sine(audio[0].Length, sr, hz);
        var gain = new float[lfo.Length];
        for (int i = 0; i < gain.Length; i++) gain[i] = shape(lfo[i]);
        return PerChannel(audio, x =>
        {
            var y = new float[x.Length];
            for (int i = 0; i < x.Length; i++) y[i] = x[i] * gain[i];
            return y;
        });
    }

    /// <summary>Apply a per-frequency gain to the whole buffer, the same
    /// way <c>irfft(rfft(x) * gain, n)</c> does.</summary>
    private static float[] SpectralGain(float[] x, int sr, Func<double, double> gainAt)
    {
        int n = x.Length;
        if (n == 0) return x;
        var spectrum = new Complex[n];
        for (int i = 0; i < n; i++) spectrum[i] = x[i];
        Fourier.Forward(spectrum, FourierOptions.AsymmetricScaling);
        double d = 1.0 / sr;
        for (int k = 0; k < n; k++)
        {
            int bin = k <= n / 2 ? k : n - k;        // mirror the negative frequencies
            spectrum[k] *= gainAt(bin / (n * d));
        }
        Fourier.Inverse(spectrum, FourierOptions.AsymmetricScaling);
        var y = new float[n];
        for (int i = 0; i < n; i++) y[i] = (float)spectrum[i].Real;
        return y;
    }

    /// <summary>Brick-wall bandpass keeping low..high Hz inclusive.</summary>
    private static float[] Bandpass(float[] x, int sr, double lowHz, double highHz) =>
        SpectralGain(x, sr, f => f >= lowHz && f <= highHz ? 1.0 : 0.0);

    /// <summary>Smooth low or high shelf of <paramref name="gainDb"/>.</summary>
    private static float[] Shelf(float[] x, int sr, double cutoffHz, double gainDb, bool low)
    {
        double gainLinear = Math.Pow(10.0, gainDb / 20.0);
        return SpectralGain(x, sr, f =>
        {
            double ratio = Math.Clamp(Math.Log2(Math.Max(f, 1e-9) / cutoffHz), -10.0, 10.0);
            double weight = low ? 0.5 * (1.0 - Math.Tanh(ratio * 2.0)) : 0.5 * (1.0 + Math.Tanh(ratio * 2.0));
            return (float)(1.0 + (gainLinear - 1.0) * weight);
        });
    }

    /// <summary>Add delayed, attenuated copies of the dry signal.</summary>
    private static float[][] Taps(float[][] audio, int sr, (int Ms, float Decay)[] taps) =>
        PerChannel(audio, x =>
        {
            var y = (float[])x.Clone();
            foreach (var (ms, decay) in taps)
            {
                // In double: at pitch-stacked rates (~1.3 MHz) sr * 1900
                // overflows int and the tap would be silently dropped.
                int n = (int)((double)sr * ms / 1000.0);
                if (n <= 0 || n >= y.Length) continue;
                for (int i = 0; i + n < y.Length; i++) y[i + n] += x[i] * decay;
            }
            return y;
        });

    /// <summary>Read <paramref name="x"/> at fractional positions with
    /// linear interpolation, clamping at the ends.</summary>
    private static float[] ReadAt(float[] x, float[] positions)
    {
        int n = x.Length;
        var y = new float[n];
        for (int i = 0; i < n; i++)
        {
            float pos = positions[i];
            int floor = (int)MathF.Floor(pos);
            float frac = (float)((double)pos - floor);
            int lo = Math.Clamp(floor, 0, n - 1);
            int hi = Math.Clamp(lo + 1, 0, n - 1);
            y[i] = x[lo] * (1.0f - frac) + x[hi] * frac;
        }
        return y;
    }

    private static EffectFn PitchShift(double multiplier) =>
        (audio, sr) => (audio, (int)Math.Round(sr * multiplier, MidpointRounding.ToEven));

    // ---- Effects ---------------------------------------------------------

    private static (float[][], int) Radio(float[][] audio, int sr) =>
        (PerChannel(audio, x =>
        {
            var y = Bandpass(x, sr, 300.0, 3000.0);
            for (int i = 0; i < y.Length; i++) y[i] = MathF.Tanh(y[i] * 1.8f) * 0.65f;
            return y;
        }), sr);

    private static (float[][], int) Megaphone(float[][] audio, int sr) =>
        (PerChannel(audio, x =>
        {
            var y = Bandpass(x, sr, 500.0, 3500.0);
            for (int i = 0; i < y.Length; i++) y[i] = Math.Clamp(y[i] * 3.0f, -0.9f, 0.9f);
            return y;
        }), sr);

    private static (float[][], int) Overdrive(float[][] audio, int sr) =>
        (Map(audio, v =>
        {
            float boosted = v * 2.5f;
            return boosted >= 0 ? MathF.Tanh(boosted * 1.2f) * 0.7f : MathF.Tanh(boosted * 0.9f) * 0.7f;
        }), sr);

    private static (float[][], int) Underwater(float[][] audio, int sr)
    {
        var low = PerChannel(audio, x => Bandpass(x, sr, 0.0, 800.0));
        return (Modulate(low, sr, 1.8, s => 0.75f + 0.25f * s), sr);
    }

    private static (float[][], int) Nasal(float[][] audio, int sr)
    {
        var mixed = PerChannel(audio, x =>
        {
            var softened = Bandpass(x, sr, 0.0, 3500.0);
            var band = Bandpass(x, sr, 1200.0, 2800.0);
            var y = new float[x.Length];
            for (int i = 0; i < y.Length; i++) y[i] = softened[i] * 0.5f + band[i] * 1.2f;
            return y;
        });
        return (NormalizePeak(mixed), sr);
    }

    private static (float[][], int) Bitcrush(float[][] audio, int sr)
    {
        const float levels = 32f;      // 2^(6-1)
        const int decimate = 4;
        return (PerChannel(audio, x =>
        {
            var y = new float[x.Length];
            for (int i = 0; i < x.Length; i++)
            {
                int held = i - i % decimate;
                y[i] = MathF.Round(x[held] * levels, MidpointRounding.ToEven) / levels;
            }
            return y;
        }), sr);
    }

    private static (float[][], int) Stutter(float[][] audio, int sr)
    {
        const int repeats = 3;
        int chunk = (int)(sr * 100 / 1000.0);
        if (chunk == 0 || chunk >= audio[0].Length) return (audio, sr);
        return (PerChannel(audio, x =>
        {
            var y = new float[chunk * repeats + x.Length];
            for (int r = 0; r < repeats; r++) Array.Copy(x, 0, y, r * chunk, chunk);
            Array.Copy(x, 0, y, repeats * chunk, x.Length);
            return y;
        }), sr);
    }

    private static float[] Vibrato(float[] x, int sr)
    {
        int n = x.Length;
        if (n == 0) return x;
        float baseDelay = (float)(sr * 5.0 / 1000.0);
        float depth = (float)(sr * 1.5 / 1000.0);
        var lfo = Sine(n, sr, 5.0);
        var positions = new float[n];
        for (int i = 0; i < n; i++) positions[i] = i - (baseDelay + depth * lfo[i]);
        return ReadAt(x, positions);
    }

    private static float[] Flanger(float[] x, int sr)
    {
        int n = x.Length;
        if (n == 0) return x;
        float samplesPerMs = (float)(sr / 1000.0);
        var lfo = Sine(n, sr, 0.4);
        var positions = new float[n];
        for (int i = 0; i < n; i++) positions[i] = i - samplesPerMs * (3.0f + 2.5f * lfo[i]);
        var delayed = ReadAt(x, positions);
        var y = new float[n];
        for (int i = 0; i < n; i++) y[i] = x[i] * 0.5f + delayed[i] * 0.5f;
        return y;
    }

    private static (float[][], int) Old(float[][] audio, int sr)
    {
        var noise = Gaussian(audio[0].Length);      // the same crackle on every channel
        var mixed = PerChannel(audio, x =>
        {
            var y = Bandpass(x, sr, 200.0, 2800.0);
            for (int i = 0; i < y.Length; i++) y[i] += noise[i] * 0.08f;
            return y;
        });
        return (NormalizePeak(mixed), sr);
    }

    private static (float[][], int) Whisper(float[][] audio, int sr)
    {
        int n = audio[0].Length;
        // Loudness envelope: |x| (averaged over channels), smoothed over 20 ms.
        var env = new float[n];
        foreach (var channel in audio)
        {
            for (int i = 0; i < n; i++) env[i] += Math.Abs(channel[i]) / audio.Length;
        }
        int win = Math.Max(1, (int)(sr * 0.02));
        if (win > 1 && n >= win) env = MovingAverageSame(env, win);

        var noise = Gaussian(n);
        return (PerChannel(audio, x =>
        {
            var air = Bandpass(x, sr, 1500.0, sr / 2.0);
            var y = new float[n];
            for (int i = 0; i < n; i++) y[i] = (air[i] * 0.55f + noise[i] * 0.18f * env[i]) * 0.75f;
            return y;
        }), sr);
    }

    /// <summary><c>np.convolve(x, ones(win)/win, mode="same")</c>.</summary>
    private static float[] MovingAverageSame(float[] x, int win)
    {
        int n = x.Length;
        var y = new float[n];
        int shift = (win - 1) / 2;
        // Prefix sums: linear in clip length, whatever the window.
        var prefix = new double[n + 1];
        for (int i = 0; i < n; i++) prefix[i + 1] = prefix[i] + x[i];
        for (int k = 0; k < n; k++)
        {
            int hi = Math.Min(n - 1, k + shift);
            int lo = Math.Max(0, k + shift - (win - 1));
            y[k] = hi < lo ? 0f : (float)((prefix[hi + 1] - prefix[lo]) / win);
        }
        return y;
    }

    private static (float[][], int) Walkie(float[][] audio, int sr) =>
        (PerChannel(audio, x =>
        {
            int n = x.Length;
            if (n == 0) return x;
            var y = Bandpass(x, sr, 500.0, 2800.0);
            for (int i = 0; i < n; i++) y[i] = MathF.Tanh(y[i] * 2.5f) * 0.7f;

            // Squelch clicks at both ends.
            int click = (int)(sr * 0.03);
            if (click > 0 && n > 2 * click)
            {
                int half = click / 2;
                var env = new float[click];
                var rise = AudioMath.Linspace(0.2, 1.0, half);
                var fall = AudioMath.Linspace(1.0, 0.0, click - half);
                for (int i = 0; i < half; i++) env[i] = (float)rise[i];
                for (int i = half; i < click; i++) env[i] = (float)fall[i - half];
                var pre = Gaussian(click);
                var post = Gaussian(click);
                for (int i = 0; i < click; i++)
                {
                    y[i] += pre[i] * 0.15f * env[i];
                    y[n - click + i] += post[i] * 0.15f * env[click - 1 - i];
                }
            }
            return y;
        }), sr);
}
