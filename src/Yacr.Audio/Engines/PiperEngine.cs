using Yacr.Audio.Piper;
using Yacr.Core;
using Yacr.Core.Voices;

namespace Yacr.Audio.Engines;

/// <summary>Piper local neural TTS. Voices are <c>*.onnx</c> +
/// <c>*.onnx.json</c> pairs under the voices folder (searched
/// recursively). Loaded models are cached per file.</summary>
public sealed class PiperEngine : ITtsEngine
{
    public const string EngineKind = "piper";

    private readonly string _voicesDir;
    private readonly Dictionary<string, PiperVoiceModel> _cache = new(StringComparer.OrdinalIgnoreCase);
    private readonly object _gate = new();
    private bool _disposed;

    public PiperEngine(string voicesDir) => _voicesDir = voicesDir;

    public string Kind => EngineKind;
    public string LabelPrefix => "[Piper]";
    public bool IsAvailable => EspeakPhonemizer.IsInstalled;

    public IReadOnlyList<VoiceInfo> Discover()
    {
        var voices = new List<VoiceInfo>();
        if (!Directory.Exists(_voicesDir)) return voices;

        // Skip folders that cannot be read (as Python's rglob does) rather
        // than lose every voice to one locked sub-folder; still look in
        // hidden and system folders like SearchOption.AllDirectories did.
        var options = new EnumerationOptions
        {
            RecurseSubdirectories = true,
            IgnoreInaccessible = true,
            AttributesToSkip = 0,
            MatchType = MatchType.Win32,
        };
        var files = Directory.EnumerateFiles(_voicesDir, "*.onnx", options)
            .Where(p => p.EndsWith(".onnx", StringComparison.OrdinalIgnoreCase))
            .OrderBy(p => p, PythonPathOrder);
        foreach (var onnxPath in files)
        {
            var label = Path.GetFileNameWithoutExtension(onnxPath);
            var lang = PiperConfig.TryReadLanguageName(onnxPath + ".json");
            if (!string.IsNullOrEmpty(lang)) label = $"{label}  ({lang})";
            voices.Add(new VoiceInfo(EngineKind, Path.GetFileName(onnxPath), $"{LabelPrefix} {label}")
            {
                FilePath = onnxPath,
            });
        }
        return voices;
    }

    public AudioClip? Synth(string text, VoiceInfo voice, int sliderSpeed)
    {
        float lengthScale = sliderSpeed > 0 ? 100f / sliderSpeed : 1f;
        AudioClip clip;
        // Under the lock, so Dispose (at exit) cannot free the model's
        // ONNX session while it is running.
        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            clip = GetModel(voice).Synthesize(text, lengthScale);
        }
        return clip.Samples.Length == 0 ? null : clip;
    }

    /// <summary>The order of Python's <c>sorted()</c> on Windows paths:
    /// component by component, each lower-cased and compared by code
    /// unit, a shorter prefix first ("en\a" before "en-b").</summary>
    private static readonly Comparer<string> PythonPathOrder = Comparer<string>.Create((a, b) =>
    {
        var left = a.ToLowerInvariant().Split('\\', '/');
        var right = b.ToLowerInvariant().Split('\\', '/');
        for (int i = 0; i < Math.Min(left.Length, right.Length); i++)
        {
            int c = string.CompareOrdinal(left[i], right[i]);
            if (c != 0) return c;
        }
        return left.Length.CompareTo(right.Length);
    });

    private PiperVoiceModel GetModel(VoiceInfo voice)
    {
        var onnxPath = voice.FilePath ?? Path.Combine(_voicesDir, voice.Id);
        lock (_gate)
        {
            if (_cache.TryGetValue(onnxPath, out var cached)) return cached;
            if (!File.Exists(onnxPath))
                throw new FileNotFoundException($"Piper voice file not found: {onnxPath}", onnxPath);
            var configPath = onnxPath + ".json";
            if (!File.Exists(configPath))
                throw new FileNotFoundException($"Piper voice config not found: {configPath}", configPath);
            var model = new PiperVoiceModel(onnxPath, configPath);
            _cache[onnxPath] = model;
            return model;
        }
    }

    public void Dispose()
    {
        lock (_gate)
        {
            _disposed = true;
            foreach (var model in _cache.Values) model.Dispose();
            _cache.Clear();
        }
    }
}
