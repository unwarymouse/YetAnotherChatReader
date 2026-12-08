namespace Yacr.Core;

/// <summary>Decoded audio: interleaved float samples in -1..1.</summary>
public readonly record struct AudioClip(float[] Samples, int SampleRate, int Channels = 1)
{
    public int Frames => Channels <= 0 ? 0 : Samples.Length / Channels;
    public double DurationSeconds => SampleRate <= 0 ? 0 : (double)Frames / SampleRate;
}
