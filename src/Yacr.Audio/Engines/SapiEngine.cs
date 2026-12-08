using System.Speech.AudioFormat;
using System.Speech.Synthesis;
using Yacr.Core;
using Yacr.Core.Voices;
using VoiceInfo = Yacr.Core.Voices.VoiceInfo;   // System.Speech has its own VoiceInfo

namespace Yacr.Audio.Engines;

/// <summary>Windows SAPI5 voices through System.Speech. Renders into
/// memory as 22.05 kHz 16-bit mono, the same format the Python engine
/// requested (SAFT22kHz16BitMono).</summary>
public sealed class SapiEngine : ITtsEngine
{
    public const string EngineKind = "sapi";
    private const int SampleRate = 22050;

    private readonly object _gate = new();
    private SpeechSynthesizer? _synth;

    public string Kind => EngineKind;
    public string LabelPrefix => "[SAPI]";
    public bool IsAvailable => OperatingSystem.IsWindows();

    public IReadOnlyList<VoiceInfo> Discover()
    {
        var voices = new List<VoiceInfo>();
        try
        {
            using var synth = new SpeechSynthesizer();
            foreach (var installed in synth.GetInstalledVoices())
            {
                if (!installed.Enabled) continue;
                var info = installed.VoiceInfo;
                if (string.IsNullOrEmpty(info.Name)) continue;
                var description = string.IsNullOrEmpty(info.Description) ? info.Name : info.Description;
                voices.Add(new VoiceInfo(EngineKind, info.Name, $"{LabelPrefix} {description}"));
            }
        }
        catch (Exception ex)
        {
            AppLog.Error("SAPI voice discovery failed", ex);
        }
        return voices;
    }

    /// <summary>Map the 50..200 slider (100 = normal) to SAPI rate -10..+10.</summary>
    public static int SliderToRate(int sliderValue)
    {
        double rate = sliderValue <= 100
            ? -10 + (sliderValue - 50) * 0.2
            : (sliderValue - 100) * 0.1;
        // Round to 6 places first to shed binary noise (e.g. 0.5000000001),
        // then banker's rounding like Python's round().
        int rounded = (int)Math.Round(Math.Round(rate, 6), MidpointRounding.ToEven);
        return Math.Clamp(rounded, -10, 10);
    }

    public AudioClip? Synth(string text, VoiceInfo voice, int sliderSpeed)
    {
        lock (_gate)
        {
            _synth ??= new SpeechSynthesizer();
            _synth.SelectVoice(voice.Id);   // ArgumentException when not installed
            _synth.Rate = SliderToRate(sliderSpeed);

            using var stream = new MemoryStream();
            _synth.SetOutputToAudioStream(stream,
                new SpeechAudioFormatInfo(SampleRate, AudioBitsPerSample.Sixteen, AudioChannel.Mono));
            try
            {
                _synth.Speak(text);
            }
            finally
            {
                _synth.SetOutputToNull();
            }

            var bytes = stream.ToArray();
            if (bytes.Length < 2) return null;
            var samples = new float[bytes.Length / 2];
            for (int i = 0; i < samples.Length; i++)
                samples[i] = BitConverter.ToInt16(bytes, i * 2) / 32768f;
            return new AudioClip(samples, SampleRate);
        }
    }

    public void Dispose()
    {
        lock (_gate)
        {
            _synth?.Dispose();
            _synth = null;
        }
    }
}
