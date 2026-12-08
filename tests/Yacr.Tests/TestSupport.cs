using Yacr.Core;
using Yacr.Core.Voices;

namespace Yacr.Tests;

internal sealed class FakeEngine : ITtsEngine
{
    public FakeEngine(string kind, string labelPrefix)
    {
        Kind = kind;
        LabelPrefix = labelPrefix;
    }

    public string Kind { get; }
    public string LabelPrefix { get; }
    public bool IsAvailable { get; set; } = true;
    public List<VoiceInfo> VoicesToReturn { get; } = new();
    public int SynthCalls;
    public Func<string, VoiceInfo, int, AudioClip?>? OnSynth;

    public IReadOnlyList<VoiceInfo> Discover() => VoicesToReturn.ToList();

    /// <summary>Voices the engine has but does not list.</summary>
    public List<VoiceInfo> Unlisted { get; } = new();

    public VoiceInfo? FindUnlisted(string id) => Unlisted.FirstOrDefault(v => v.Id == id);

    public AudioClip? Synth(string text, VoiceInfo voice, int sliderSpeed)
    {
        Interlocked.Increment(ref SynthCalls);
        return OnSynth != null
            ? OnSynth(text, voice, sliderSpeed)
            : new AudioClip(new[] { 0.5f, -0.5f, 0.25f, -0.25f }, 22050);
    }

    public void Dispose() { }
}

internal static class TestDirs
{
    public static string NewTempDir()
    {
        var dir = Path.Combine(Path.GetTempPath(), "yacr_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        return dir;
    }

    public static bool WaitFor(Func<bool> condition, int timeoutMs = 5000)
    {
        var end = Environment.TickCount64 + timeoutMs;
        while (Environment.TickCount64 < end)
        {
            if (condition()) return true;
            Thread.Sleep(10);
        }
        return condition();
    }
}

internal static class TestAudio
{
    /// <summary>Write a 16-bit PCM WAV file.</summary>
    public static void WriteWav(string path, float[] interleaved, int sampleRate, int channels = 1)
    {
        using var stream = File.Create(path);
        using var w = new BinaryWriter(stream);
        int dataBytes = interleaved.Length * 2;
        w.Write("RIFF"u8.ToArray());
        w.Write(36 + dataBytes);
        w.Write("WAVEfmt "u8.ToArray());
        w.Write(16);
        w.Write((short)1);                           // PCM
        w.Write((short)channels);
        w.Write(sampleRate);
        w.Write(sampleRate * channels * 2);
        w.Write((short)(channels * 2));
        w.Write((short)16);
        w.Write("data"u8.ToArray());
        w.Write(dataBytes);
        foreach (var v in interleaved) w.Write((short)Math.Round(Math.Clamp(v, -1f, 1f) * 32767f));
    }

    public static float[] Tone(int frames, int sampleRate, double hz = 440, float amplitude = 0.5f)
    {
        var s = new float[frames];
        for (int i = 0; i < frames; i++) s[i] = amplitude * MathF.Sin((float)(2 * Math.PI * hz * i / sampleRate));
        return s;
    }
}
