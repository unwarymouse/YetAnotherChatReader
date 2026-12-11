using Yacr.Core.Voices;
using Yacr.Core.Text;

namespace Yacr.Core.InlineTags;

/// <summary>The voice / speed / volume / pan / effects in force while a
/// message is being walked. A modifier set in the same compound tag as a
/// voice change is "tied" to that voice and reverts with it; one set on
/// its own stays until explicitly closed.</summary>
public sealed class CursorState
{
    private List<string> _curEffects = new();
    private bool _speedTied;
    private bool _volumeTied;
    private bool _panTied;
    private bool _effectTied;

    public CursorState(VoiceInfo defaultVoice, int defaultSpeed, double defaultVolume, double defaultPan = 0.0)
    {
        DefaultVoice = defaultVoice;
        DefaultSpeed = defaultSpeed;
        DefaultVolume = defaultVolume;
        DefaultPan = defaultPan;
        CurVoice = defaultVoice;
        CurSpeed = defaultSpeed;
        CurVolume = defaultVolume;
        CurPan = defaultPan;
    }

    public VoiceInfo DefaultVoice { get; }
    public int DefaultSpeed { get; }
    public double DefaultVolume { get; }
    public double DefaultPan { get; }

    public VoiceInfo CurVoice { get; private set; }
    public int CurSpeed { get; private set; }
    public double CurVolume { get; private set; }
    public double CurPan { get; private set; }
    public IReadOnlyList<string> CurEffects => _curEffects;

    private int SpeedFor(string preset) => Directives.SpeedPresets.GetValueOrDefault(preset, DefaultSpeed);

    /// <summary>Switch voice. Modifiers passed here become tied to the new
    /// voice; modifiers tied to the previous voice revert.</summary>
    public void ApplyVoiceChange(VoiceInfo newVoice, string? speedValue = null, double? volumeValue = null,
        double? panValue = null, IReadOnlyList<string>? effectValues = null)
    {
        CurVoice = newVoice;

        if (speedValue != null)
        {
            CurSpeed = SpeedFor(speedValue);
            _speedTied = true;
        }
        else if (_speedTied)
        {
            CurSpeed = DefaultSpeed;
            _speedTied = false;
        }

        if (volumeValue is { } volume)
        {
            CurVolume = volume;
            _volumeTied = true;
        }
        else if (_volumeTied)
        {
            CurVolume = DefaultVolume;
            _volumeTied = false;
        }

        if (panValue is { } pan)
        {
            CurPan = pan;
            _panTied = true;
        }
        else if (_panTied)
        {
            CurPan = DefaultPan;
            _panTied = false;
        }

        if (effectValues is { Count: > 0 })
        {
            _curEffects = effectValues.ToList();
            _effectTied = true;
        }
        else if (_effectTied)
        {
            _curEffects = new List<string>();
            _effectTied = false;
        }
    }

    public void CloseVoice() => ApplyVoiceChange(DefaultVoice);

    public void CloseSpeed()
    {
        CurSpeed = DefaultSpeed;
        _speedTied = false;
    }

    public void CloseVolume()
    {
        CurVolume = DefaultVolume;
        _volumeTied = false;
    }

    public void ClosePan()
    {
        CurPan = DefaultPan;
        _panTied = false;
    }

    /// <summary>Remove one effect (<c>*/echo*</c>), a parameterized family
    /// (<c>*/pitch*</c>), or the whole chain (<c>*/effect*</c> or null).</summary>
    public void CloseEffect(string? name = null)
    {
        if (_curEffects.Count == 0)
        {
            _effectTied = false;
            return;
        }
        string? lower = name?.PyStrip().ToLowerInvariant();
        if (lower is null || lower == "effect")
        {
            _curEffects = new List<string>();
            _effectTied = false;
            return;
        }
        if (EffectCatalog.BareNames.Contains(lower))
        {
            _curEffects = _curEffects.Where(e => e != lower).ToList();
        }
        else if (EffectCatalog.ParamLookup.TryGetValue(lower, out var presets))
        {
            var targets = presets.Values.ToHashSet(StringComparer.Ordinal);
            _curEffects = _curEffects.Where(e => !targets.Contains(e)).ToList();
        }
        if (_curEffects.Count == 0) _effectTied = false;
    }

    public void SetSpeedCursor(string preset)
    {
        CurSpeed = SpeedFor(preset);
        _speedTied = false;
    }

    public void SetVolumeCursor(double volumeFraction)
    {
        CurVolume = volumeFraction;
        _volumeTied = false;
    }

    public void SetPanCursor(double pan)
    {
        CurPan = pan;
        _panTied = false;
    }

    /// <summary>Replace the effect chain (not tied to the voice).</summary>
    public void SetEffectCursor(IReadOnlyList<string> names)
    {
        _curEffects = names.ToList();
        _effectTied = false;
    }
}
