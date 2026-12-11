using Yacr.Core.Text;

namespace Yacr.Core.InlineTags;

/// <summary>What a directive asks for. The orchestrator turns these into
/// cursor changes or queued items.</summary>
public abstract record DirectiveAction;

public sealed record DelayAction(double Seconds) : DirectiveAction;
public sealed record SetVoiceAction(string Name) : DirectiveAction;
public sealed record SetSpeedAction(string Preset) : DirectiveAction;
public sealed record SetVolumeAction(double Fraction) : DirectiveAction;
public sealed record SetPanAction(double Pan) : DirectiveAction;
public sealed record SetWaitAction(double Seconds) : DirectiveAction;
public sealed record SetMusicAction(string Name) : DirectiveAction;
public sealed record SetMusicVolumeAction(double Volume) : DirectiveAction;
public sealed record SetMusicPanAction(double Pan) : DirectiveAction;
public sealed record MusicPauseAction(double Seconds) : DirectiveAction;
public sealed record SetMusicSpeedAction(double Multiplier) : DirectiveAction;
public sealed record SetMusicPitchAction(double Multiplier) : DirectiveAction;
/// <summary>Null clears the music effect.</summary>
public sealed record SetMusicDspAction(string? Effect) : DirectiveAction;
public sealed record MusicFadeoutAction(double Seconds) : DirectiveAction;
public sealed record MusicFadeinConfigAction(double Seconds) : DirectiveAction;
public sealed record SetEffectAction(string Name) : DirectiveAction;

/// <summary>Directive name -> handler registry (port of
/// <c>DIRECTIVE_HANDLERS</c> and <c>dispatch_directive</c>).</summary>
public static class Directives
{
    public const double PauseMinSeconds = 0.1;
    public const int DefaultPauseMaxSeconds = 10;
    public const int DefaultWaitMaxSeconds = 30;
    public const int DefaultVolumeMaxPct = 200;
    public const int DefaultMvolumeMaxPct = 100;

    private const int VolumeInlineMinPct = 0;
    private const int VolumeInlineMaxPct = 300;
    private const double MusicVolumeDefault = 0.5;
    private const double MusicVolumeMax = 2.0;
    private const double MusicPauseDefaultSeconds = 1.0;
    private const double MusicFadeDefaultSeconds = 1.0;
    private const double WaitMinSeconds = 0.0;
    private const double WaitMaxSeconds = 30.0;

    /// <summary>Speed slider value for <c>*slow*</c> / <c>*fast*</c>.</summary>
    public static readonly IReadOnlyDictionary<string, int> SpeedPresets =
        new Dictionary<string, int>(StringComparer.Ordinal) { ["slow"] = 70, ["fast"] = 130 };

    /// <summary><c>*voice:main*</c> returns to the default voice.</summary>
    public static readonly IReadOnlySet<string> MainVoiceKeywords =
        new HashSet<string>(StringComparer.Ordinal) { "main" };

    private static readonly Dictionary<string, Func<string, DirectiveAction?>> Handlers = BuildHandlers();

    private static Dictionary<string, Func<string, DirectiveAction?>> BuildHandlers()
    {
        var handlers = new Dictionary<string, Func<string, DirectiveAction?>>(StringComparer.Ordinal)
        {
            ["pause"] = Pause,
            ["voice"] = v => v.PyStrip() is { Length: > 0 } name ? new SetVoiceAction(name) : null,
            ["slow"] = _ => new SetSpeedAction("slow"),
            ["fast"] = _ => new SetSpeedAction("fast"),
            ["volume"] = Volume,
            ["pan"] = v => ParsePan(v, emptyIsCenter: false) is { } pan ? new SetPanAction(pan) : null,
            ["wait"] = Wait,
            ["music"] = v => v.PyStrip() is { Length: > 0 } name ? new SetMusicAction(name) : null,
            ["mvolume"] = MusicVolume,
            ["mpan"] = v => ParsePan(v, emptyIsCenter: true) is { } pan ? new SetMusicPanAction(pan) : null,
            ["mpause"] = v => Seconds(v, MusicPauseDefaultSeconds, 60.0) is { } s ? new MusicPauseAction(s) : null,
            ["mspeed"] = MusicSpeed,
            ["mpitch"] = MusicPitch,
            ["mdsp"] = MusicDsp,
            ["mfadeout"] = v => Seconds(v, MusicFadeDefaultSeconds, 30.0) is { } s ? new MusicFadeoutAction(s) : null,
            ["mfadein"] = v => Seconds(v, MusicFadeDefaultSeconds, 30.0) is { } s ? new MusicFadeinConfigAction(s) : null,
        };
        foreach (var name in EffectCatalog.BareNames)
            handlers[name] = _ => new SetEffectAction(name);
        foreach (var (param, presets) in EffectCatalog.ParamLookup)
        {
            handlers[param] = v =>
                presets.TryGetValue(v.PyStrip().ToLowerInvariant(), out var canonical)
                    ? new SetEffectAction(canonical)
                    : null;
        }
        return handlers;
    }

    /// <summary>Action for <c>*name:value*</c>, or null when the name is
    /// unknown or the value is unusable.</summary>
    public static DirectiveAction? Dispatch(string? name, string? value) =>
        Handlers.TryGetValue((name ?? "").PyStrip().ToLowerInvariant(), out var handler)
            ? handler(value ?? "")
            : null;

    private static DirectiveAction? Pause(string value)
    {
        if (!PyNumber.TryFloat(value, out double secs)) return null;
        if (secs <= 0) return null;
        return new DelayAction(PyNumber.Max(PauseMinSeconds, secs));
    }

    private static DirectiveAction? Volume(string value)
    {
        if (!PyNumber.TryFloat(value, out double raw) || double.IsNaN(raw) || double.IsInfinity(raw)) return null;
        double pct = PyNumber.Round(raw);
        pct = Math.Max(VolumeInlineMinPct, Math.Min(VolumeInlineMaxPct, pct));
        return new SetVolumeAction(pct / 100.0);
    }

    private static DirectiveAction? Wait(string value)
    {
        if (!PyNumber.TryFloat(value, out double secs)) return null;
        return new SetWaitAction(PyNumber.Max(WaitMinSeconds, PyNumber.Min(WaitMaxSeconds, secs)));
    }

    private static DirectiveAction? MusicVolume(string value)
    {
        string v = value.PyStrip();
        if (v.Length == 0) return new SetMusicVolumeAction(MusicVolumeDefault);
        if (!PyNumber.TryFloat(v, out double f)) return null;
        return new SetMusicVolumeAction(PyNumber.Max(0.01, PyNumber.Min(MusicVolumeMax, f)));
    }

    /// <summary>Optional duration: empty -> <paramref name="fallback"/>,
    /// non-positive or unparseable -> null, otherwise capped.</summary>
    private static double? Seconds(string value, double fallback, double cap)
    {
        string v = value.PyStrip();
        if (v.Length == 0) return fallback;
        if (!PyNumber.TryFloat(v, out double secs)) return null;
        if (secs <= 0) return null;
        return PyNumber.Min(cap, secs);
    }

    private static DirectiveAction? MusicSpeed(string value) => value.PyStrip().ToLowerInvariant() switch
    {
        "slow" => new SetMusicSpeedAction(0.7),
        "fast" => new SetMusicSpeedAction(1.3),
        "normal" or "default" => new SetMusicSpeedAction(1.0),
        _ => null,
    };

    private static DirectiveAction? MusicPitch(string value)
    {
        string v = value.PyStrip().ToLowerInvariant();
        switch (v)
        {
            case "": return null;
            case "high": return new SetMusicPitchAction(1.3);
            case "low": return new SetMusicPitchAction(0.7);
            case "chipmunk": return new SetMusicPitchAction(1.6);
            case "demon": return new SetMusicPitchAction(0.55);
            case "normal":
            case "default": return new SetMusicPitchAction(1.0);
        }
        if (!PyNumber.TryFloat(v, out double f)) return null;
        return new SetMusicPitchAction(PyNumber.Max(0.1, PyNumber.Min(4.0, f)));
    }

    private static DirectiveAction? MusicDsp(string value)
    {
        string v = value.PyStrip().ToLowerInvariant();
        if (v.Length == 0) return new SetMusicDspAction(null);
        return EffectCatalog.Names.Contains(v) ? new SetMusicDspAction(v) : null;
    }

    /// <summary>Stereo position in -1..1 from <c>left</c>, <c>r</c>,
    /// <c>center</c>, <c>0.4</c>, or <c>left:0.4</c>.</summary>
    private static double? ParsePan(string value, bool emptyIsCenter)
    {
        string v = value.PyStrip().ToLowerInvariant();
        if (v.Length == 0) return emptyIsCenter ? 0.0 : null;

        int colon = v.IndexOf(':');
        if (colon >= 0)
        {
            if (!PyNumber.TryFloat(v[(colon + 1)..].PyStrip(), out double raw)) return null;
            double intensity = PyNumber.Max(0.0, PyNumber.Min(1.0, Math.Abs(raw)));
            return v[..colon].PyStrip() switch
            {
                "left" or "l" => -intensity,
                "right" or "r" => intensity,
                _ => null,
            };
        }

        switch (v)
        {
            case "left" or "l": return -1.0;
            case "right" or "r": return 1.0;
            case "center" or "centre" or "c" or "middle" or "mid": return 0.0;
        }
        if (!PyNumber.TryFloat(v, out double f)) return null;
        return PyNumber.Max(-1.0, PyNumber.Min(1.0, f));
    }
}
