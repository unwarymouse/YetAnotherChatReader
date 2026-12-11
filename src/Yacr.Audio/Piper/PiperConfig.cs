using System.Text.Json;

namespace Yacr.Audio.Piper;

/// <summary>The parts of a Piper <c>.onnx.json</c> the engine needs
/// (port of piper's <c>PiperConfig.from_dict</c>).</summary>
public sealed class PiperConfig
{
    public const float DefaultNoiseScale = 0.667f;
    public const float DefaultLengthScale = 1.0f;
    public const float DefaultNoiseW = 0.8f;

    public int SampleRate { get; private init; }
    public string EspeakVoice { get; private init; } = "";
    public string PhonemeType { get; private init; } = "espeak";
    public int NumSpeakers { get; private init; }
    public float NoiseScale { get; private init; } = DefaultNoiseScale;
    public float LengthScale { get; private init; } = DefaultLengthScale;
    public float NoiseW { get; private init; } = DefaultNoiseW;
    public IReadOnlyDictionary<string, long[]> PhonemeIdMap { get; private init; } =
        new Dictionary<string, long[]>();
    public string? LanguageName { get; private init; }

    public static PiperConfig Load(string jsonPath) => Parse(File.ReadAllText(jsonPath));

    public static PiperConfig Parse(string json)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;

            var map = new Dictionary<string, long[]>(StringComparer.Ordinal);
            foreach (var p in root.GetProperty("phoneme_id_map").EnumerateObject())
                map[p.Name] = p.Value.EnumerateArray().Select(e => e.GetInt64()).ToArray();

            float Inference(string name, float fallback) =>
                root.TryGetProperty("inference", out var inf) && inf.TryGetProperty(name, out var v)
                    ? v.GetSingle()
                    : fallback;

            return new PiperConfig
            {
                SampleRate = root.GetProperty("audio").GetProperty("sample_rate").GetInt32(),
                EspeakVoice = root.GetProperty("espeak").GetProperty("voice").GetString() ?? "",
                PhonemeType = root.TryGetProperty("phoneme_type", out var pt)
                    ? pt.GetString() ?? "espeak"
                    : "espeak",
                NumSpeakers = root.GetProperty("num_speakers").GetInt32(),
                NoiseScale = Inference("noise_scale", DefaultNoiseScale),
                LengthScale = Inference("length_scale", DefaultLengthScale),
                NoiseW = Inference("noise_w", DefaultNoiseW),
                PhonemeIdMap = map,
                LanguageName = ReadLanguageName(root),
            };
        }
        catch (Exception ex) when (ex is KeyNotFoundException or JsonException
                                       or InvalidOperationException or FormatException)
        {
            throw new InvalidDataException($"Invalid Piper voice config: {ex.Message}", ex);
        }
    }

    private static string? ReadLanguageName(JsonElement root)
    {
        if (!root.TryGetProperty("language", out var lang) || lang.ValueKind != JsonValueKind.Object)
            return null;
        foreach (var key in new[] { "name_english", "code" })
        {
            if (lang.TryGetProperty(key, out var v) && v.ValueKind == JsonValueKind.String
                && !string.IsNullOrEmpty(v.GetString()))
                return v.GetString();
        }
        return null;
    }

    /// <summary>Language label for the voice dropdown; null when the file
    /// is missing or unreadable (discovery must never throw).</summary>
    public static string? TryReadLanguageName(string jsonPath)
    {
        try
        {
            if (!File.Exists(jsonPath)) return null;
            using var doc = JsonDocument.Parse(File.ReadAllText(jsonPath));
            return doc.RootElement.ValueKind == JsonValueKind.Object ? ReadLanguageName(doc.RootElement) : null;
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }
}
