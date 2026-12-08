using Yacr.Core;
using Yacr.Core.Voices;

namespace Yacr.Audio.Playback;

/// <summary>One queued unit of work for <see cref="SpeakWorker"/>.</summary>
public abstract record SpeakItem(int Seq);

/// <summary>Text to synthesize. <paramref name="SliderSpeed"/> is 50..200,
/// <paramref name="Volume"/> a linear multiplier (1.0 = unchanged).
/// Effects then pan are applied to the synthesized audio.</summary>
public sealed record TtsItem(int Seq, string Text, VoiceInfo Voice, int SliderSpeed, double Volume,
    IReadOnlyList<string>? Effects = null, double Pan = 0.0) : SpeakItem(Seq);

/// <summary>A soundbite file. <paramref name="Speed"/> (50..200) changes
/// the playback rate, which also shifts pitch.</summary>
public sealed record AudioItem(int Seq, string Path, double Volume, int Speed = 100,
    IReadOnlyList<string>? Effects = null, double Pan = 0.0) : SpeakItem(Seq);

/// <summary>Silence that holds the queue.</summary>
public sealed record DelayItem(int Seq, double Seconds) : SpeakItem(Seq);

/// <summary>Speech that plays as part of a mix, starting
/// <paramref name="OffsetSeconds"/> after the mix begins.</summary>
public sealed record TrailingTts(string Text, VoiceInfo Voice, int SliderSpeed, double Volume,
    IReadOnlyList<string>? Effects, double Pan, double OffsetSeconds);

/// <summary>Several soundbites (and optionally speech) summed into one
/// buffer, each at its own start offset.</summary>
public sealed record AudioMixItem(int Seq, IReadOnlyList<string> Paths, IReadOnlyList<double> Offsets,
    double Volume, int Speed, IReadOnlyList<string>? Effects, double Pan, TrailingTts? TrailingTts)
    : SpeakItem(Seq);

/// <summary>Start (or replace) the music bed.</summary>
public sealed record MusicSetItem(int Seq, AudioClip Music, double Gain) : SpeakItem(Seq);

/// <summary>Stop the music bed.</summary>
public sealed record MusicClearItem(int Seq) : SpeakItem(Seq);

/// <summary>Change how the music bed plays.</summary>
public sealed record MusicStateItem(int Seq, MusicStateChange Change) : SpeakItem(Seq);

/// <summary>A partial update to the music bed; null members are left
/// as they are.</summary>
public sealed record MusicStateChange
{
    /// <summary>Gain that replaces the configured music gain (0..2).</summary>
    public double? VolumeOverride { get; init; }
    public double? Pan { get; init; }
    public double? SpeedMult { get; init; }
    public double? PitchMult { get; init; }
    /// <summary>Effect chain; an empty list clears it.</summary>
    public IReadOnlyList<string>? Effects { get; init; }
    /// <summary>Fade out over this many seconds, then stop.</summary>
    public double? StartFadeout { get; init; }
    /// <summary>Fade-in length for the next music that starts.</summary>
    public double? PendingFadein { get; init; }
    /// <summary>Silence the bed for this many seconds.</summary>
    public double? StartPause { get; init; }
}
