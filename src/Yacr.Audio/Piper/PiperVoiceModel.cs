using Microsoft.ML.OnnxRuntime;
using Microsoft.ML.OnnxRuntime.Tensors;
using Yacr.Core;

namespace Yacr.Audio.Piper;

/// <summary>One loaded Piper voice (ONNX session + config). Port of the
/// synthesis path in piper's <c>PiperVoice</c>.</summary>
public sealed class PiperVoiceModel : IDisposable
{
    private readonly InferenceSession _session;

    public PiperVoiceModel(string onnxPath, string configPath)
    {
        Config = PiperConfig.Load(configPath);
        if (Config.PhonemeType != "espeak")
            throw new NotSupportedException(
                $"Piper phoneme type '{Config.PhonemeType}' is not supported (espeak only).");
        _session = new InferenceSession(onnxPath);
    }

    public PiperConfig Config { get; }

    /// <summary>Synthesize sentence by sentence and concatenate.
    /// <paramref name="lengthScale"/> &gt; 1 is slower, &lt; 1 faster.</summary>
    public AudioClip Synthesize(string text, float lengthScale)
    {
        var samples = new List<float>();
        foreach (var sentence in EspeakPhonemizer.Phonemize(Config.EspeakVoice, text))
        {
            if (sentence.Count == 0) continue;
            var ids = PhonemeIds.ToIds(sentence, Config.PhonemeIdMap);
            // The voice's own pace (length_scale in its .onnx.json) is the
            // baseline the slider scales.
            var audio = Infer(ids, lengthScale * Config.LengthScale);
            NormalizeLikePiper(audio);
            samples.AddRange(audio);
        }
        return new AudioClip(samples.ToArray(), Config.SampleRate);
    }

    private float[] Infer(long[] ids, float lengthScale)
    {
        var inputs = new List<NamedOnnxValue>
        {
            NamedOnnxValue.CreateFromTensor("input",
                new DenseTensor<long>(ids, new[] { 1, ids.Length })),
            NamedOnnxValue.CreateFromTensor("input_lengths",
                new DenseTensor<long>(new long[] { ids.Length }, new[] { 1 })),
            NamedOnnxValue.CreateFromTensor("scales",
                new DenseTensor<float>(new[] { Config.NoiseScale, lengthScale, Config.NoiseW }, new[] { 3 })),
        };
        if (Config.NumSpeakers > 1)
        {
            inputs.Add(NamedOnnxValue.CreateFromTensor("sid",
                new DenseTensor<long>(new long[] { 0 }, new[] { 1 })));
        }

        using var results = _session.Run(inputs);
        return results.First().AsEnumerable<float>().ToArray();
    }

    /// <summary>Piper's <c>normalize_audio=True</c> step followed by the
    /// int16 WAV round trip the Python engine performs: scale so the peak
    /// is 1.0, clip, convert to int16 (truncating), read back / 32768.</summary>
    internal static void NormalizeLikePiper(float[] audio)
    {
        float max = 0f;
        foreach (var v in audio) max = Math.Max(max, Math.Abs(v));
        if (max < 1e-8f)
        {
            Array.Clear(audio);
            return;
        }
        for (int i = 0; i < audio.Length; i++)
        {
            float v = Math.Clamp(audio[i] / max, -1f, 1f);
            short s = (short)Math.Clamp(v * 32767f, -32767f, 32767f);
            audio[i] = s / 32768f;
        }
    }

    public void Dispose() => _session.Dispose();
}
