using Yacr.Core;

namespace Yacr.Audio.Effects;

/// <summary>Channel splitting and numpy-compatible resampling helpers.</summary>
public static class AudioMath
{
    /// <summary>De-interleave into one array per channel.</summary>
    public static float[][] Split(AudioClip clip)
    {
        int channels = Math.Max(1, clip.Channels);
        int frames = clip.Samples.Length / channels;
        var result = new float[channels][];
        for (int ch = 0; ch < channels; ch++)
        {
            var data = new float[frames];
            for (int i = 0; i < frames; i++) data[i] = clip.Samples[i * channels + ch];
            result[ch] = data;
        }
        return result;
    }

    /// <summary>Interleave channel arrays (all the same length).</summary>
    public static AudioClip Join(float[][] channels, int sampleRate)
    {
        int count = channels.Length;
        if (count == 1) return new AudioClip(channels[0], sampleRate, 1);
        int frames = channels[0].Length;
        var samples = new float[frames * count];
        for (int ch = 0; ch < count; ch++)
        {
            var data = channels[ch];
            for (int i = 0; i < frames; i++) samples[i * count + ch] = data[i];
        }
        return new AudioClip(samples, sampleRate, count);
    }

    /// <summary><c>np.linspace(start, stop, count)</c>.</summary>
    public static double[] Linspace(double start, double stop, int count)
    {
        var result = new double[Math.Max(0, count)];
        if (count <= 0) return result;
        if (count == 1)
        {
            result[0] = start;
            return result;
        }
        double step = (stop - start) / (count - 1);
        for (int i = 0; i < count; i++) result[i] = start + i * step;
        result[count - 1] = stop;
        return result;
    }

    /// <summary>Stretch or squeeze to <paramref name="newLength"/> samples
    /// by linear interpolation (port of <c>_resample_buffer</c> /
    /// <c>np.interp</c> over a linspace).</summary>
    public static float[] ResampleLinear(float[] audio, int newLength)
    {
        if (newLength <= 0 || audio.Length == 0) return new float[Math.Max(0, newLength)];
        var result = new float[newLength];
        if (audio.Length == 1)
        {
            Array.Fill(result, audio[0]);
            return result;
        }
        var positions = Linspace(0.0, audio.Length - 1, newLength);
        int last = audio.Length - 1;
        for (int i = 0; i < newLength; i++)
        {
            double x = positions[i];
            if (x >= last)
            {
                result[i] = audio[last];
                continue;
            }
            int lo = (int)Math.Floor(x);
            double frac = x - lo;
            result[i] = (float)(audio[lo] + (audio[lo + 1] - (double)audio[lo]) * frac);
        }
        return result;
    }

    /// <summary>Resample every channel of <paramref name="clip"/> to
    /// <paramref name="newFrames"/> frames; the sample rate is unchanged.</summary>
    public static AudioClip ResampleLinear(AudioClip clip, int newFrames)
    {
        var channels = Split(clip);
        for (int ch = 0; ch < channels.Length; ch++) channels[ch] = ResampleLinear(channels[ch], newFrames);
        return Join(channels, clip.SampleRate);
    }

    /// <summary>Average all channels into one.</summary>
    public static float[] ToMono(AudioClip clip)
    {
        int channels = Math.Max(1, clip.Channels);
        if (channels == 1) return clip.Samples;
        int frames = clip.Samples.Length / channels;
        var mono = new float[frames];
        for (int i = 0; i < frames; i++)
        {
            float sum = 0f;
            for (int ch = 0; ch < channels; ch++) sum += clip.Samples[i * channels + ch];
            mono[i] = sum / channels;
        }
        return mono;
    }

    /// <summary>Linear resample from one rate to another (port of the
    /// Python <c>_resample_linear</c>).</summary>
    public static float[] ResampleRate(float[] audio, int srcRate, int dstRate)
    {
        if (srcRate == dstRate || audio.Length == 0) return audio;
        int newLength = (int)Math.Round((double)audio.Length * dstRate / srcRate, MidpointRounding.ToEven);
        return newLength <= 0 ? Array.Empty<float>() : ResampleLinear(audio, newLength);
    }
}
