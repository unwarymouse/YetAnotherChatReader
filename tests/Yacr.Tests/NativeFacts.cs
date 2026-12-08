using Xunit;
using Yacr.Audio.Piper;
using Yacr.Core;

namespace Yacr.Tests;

internal static class TestVoices
{
    public static string VoicesDir => AppPaths.Find(AppContext.BaseDirectory).VoicesDir;

    /// <summary>Preferred test voice when present (a public Piper voice from
    /// https://huggingface.co/rhasspy/piper-voices); any other voice works.</summary>
    public const string Preferred = "en_US-lessac-medium.onnx";

    /// <summary>Full path of a Piper voice to test with: <see cref="Preferred"/>
    /// when it is in voices/, otherwise the first .onnx there that has its
    /// .onnx.json beside it. Null when voices/ holds none (no voice ships
    /// with the repo).</summary>
    public static string? Any
    {
        get
        {
            if (!Directory.Exists(VoicesDir)) return null;
            var preferred = Path.Combine(VoicesDir, Preferred);
            if (File.Exists(preferred) && File.Exists(preferred + ".json")) return preferred;
            return Directory.EnumerateFiles(VoicesDir, "*.onnx")
                .Where(p => File.Exists(p + ".json"))
                .OrderBy(p => p, StringComparer.OrdinalIgnoreCase)
                .FirstOrDefault();
        }
    }

    /// <summary>Voice id (file name) of <see cref="Any"/>.</summary>
    public static string? AnyId => Any is { } p ? Path.GetFileName(p) : null;
}

/// <summary>Fact that needs the espeak-ng native files.</summary>
public sealed class NativeFactAttribute : FactAttribute
{
    public NativeFactAttribute()
    {
        if (!EspeakPhonemizer.IsInstalled)
            Skip = "espeak-ng native files missing; run tools/build-espeak.ps1 and rebuild.";
    }
}

/// <summary>Fact that needs espeak-ng and at least one Piper voice in voices/.</summary>
public sealed class VoiceFactAttribute : FactAttribute
{
    public VoiceFactAttribute()
    {
        if (!EspeakPhonemizer.IsInstalled)
            Skip = "espeak-ng native files missing; run tools/build-espeak.ps1 and rebuild.";
        else if (TestVoices.Any is null)
            Skip = "No Piper voice in voices/ (none ships with the repo). Put a <name>.onnx + <name>.onnx.json "
                 + "there, e.g. en_US-lessac-medium from https://huggingface.co/rhasspy/piper-voices.";
    }
}
