using NAudio.Wave;
using Yacr.Core;

namespace Yacr.Audio.Playback;

/// <summary>Feeds an in-memory <see cref="AudioClip"/> to NAudio.</summary>
internal sealed class ClipSampleProvider : ISampleProvider
{
    private readonly float[] _samples;
    private int _position;

    public ClipSampleProvider(AudioClip clip)
    {
        _samples = clip.Samples;
        WaveFormat = WaveFormat.CreateIeeeFloatWaveFormat(clip.SampleRate, clip.Channels);
    }

    public WaveFormat WaveFormat { get; }

    public int Read(Span<float> buffer)
    {
        int n = Math.Min(buffer.Length, _samples.Length - _position);
        if (n <= 0) return 0;
        _samples.AsSpan(_position, n).CopyTo(buffer);
        _position += n;
        return n;
    }
}
