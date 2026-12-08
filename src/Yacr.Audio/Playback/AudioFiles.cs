using NAudio.Wave;
using NVorbis;
using Yacr.Core;

namespace Yacr.Audio.Playback;

/// <summary>Decodes a soundbite or music file into memory as float
/// samples (mono or stereo).</summary>
public static class AudioFiles
{
    public static AudioClip Read(string path)
    {
        if (!File.Exists(path)) throw new FileNotFoundException($"Audio file not found: {path}", path);
        string ext = Path.GetExtension(path).ToLowerInvariant();
        return ext switch
        {
            ".ogg" => ReadVorbis(path),
            ".opus" => throw new NotSupportedException("Opus files are not supported; convert to .ogg or .wav."),
            _ => ReadWithNAudio(path),
        };
    }

    /// <summary>Decode audio that is in memory rather than in a file.
    /// <paramref name="extension"/> (".mp3", ".ogg", ...) says what it is.</summary>
    public static AudioClip ReadBytes(byte[] data, string extension)
    {
        string path = Path.Combine(Path.GetTempPath(), $"yacr_{Guid.NewGuid():N}{extension}");
        try
        {
            File.WriteAllBytes(path, data);
            return Read(path);
        }
        finally
        {
            try
            {
                File.Delete(path);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // left for the system's temp cleanup
            }
        }
    }

    private static AudioClip ReadVorbis(string path)
    {
        // Read the Ogg container directly so a file that also carries a
        // video stream (Theora) still yields its Vorbis audio.
        using var stream = File.OpenRead(path);
        using var container = new NVorbis.Ogg.ContainerReader(stream, false);
        StreamDecoder? decoder = null;
        container.NewStreamCallback = packets =>
        {
            if (decoder != null) return false;       // first audio stream only
            try
            {
                decoder = new StreamDecoder(packets);
                return true;
            }
            catch (Exception)
            {
                return false;                        // not Vorbis: ignore this stream
            }
        };
        if (!container.TryInit()) throw new InvalidDataException("Not a readable Ogg file.");
        while (decoder == null && container.FindNextStream())
        {
        }
        if (decoder == null) throw new InvalidDataException("The Ogg file has no Vorbis audio stream.");

        using (decoder)
        {
            int channels = decoder.Channels;
            // Pre-size: music files can hold tens of millions of samples.
            // Capped: the total comes from the file and a damaged one can
            // claim billions of samples.
            long expected = Math.Max(0, decoder.TotalSamples) * channels;
            long cap = (long)Math.Max(1, decoder.SampleRate) * channels * 60 * 20;
            var samples = new List<float>((int)Math.Min(expected, cap));
            var buffer = new float[4096 * channels];
            int read;
            while ((read = decoder.Read(buffer, 0, buffer.Length)) > 0)
                samples.AddRange(new ArraySegment<float>(buffer, 0, read));
            return KeepStereo(samples.ToArray(), decoder.SampleRate, channels);
        }
    }

    private static AudioClip ReadWithNAudio(string path)
    {
        using var reader = new AudioFileReader(path);
        int channels = reader.WaveFormat.Channels;
        var samples = new List<float>();
        var buffer = new float[4096 * channels];
        int read;
        while ((read = reader.Read(buffer.AsSpan())) > 0)
            samples.AddRange(new ArraySegment<float>(buffer, 0, read));
        return KeepStereo(samples.ToArray(), reader.WaveFormat.SampleRate, channels);
    }

    /// <summary>Surround files keep only their first two channels.</summary>
    private static AudioClip KeepStereo(float[] interleaved, int sampleRate, int channels)
    {
        if (channels <= 2) return new AudioClip(interleaved, sampleRate, Math.Max(1, channels));
        int frames = interleaved.Length / channels;
        var stereo = new float[frames * 2];
        for (int i = 0; i < frames; i++)
        {
            stereo[i * 2] = interleaved[i * channels];
            stereo[i * 2 + 1] = interleaved[i * channels + 1];
        }
        return new AudioClip(stereo, sampleRate, 2);
    }
}
