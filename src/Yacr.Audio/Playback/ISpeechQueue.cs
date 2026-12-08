using Yacr.Core;
using Yacr.Core.Voices;

namespace Yacr.Audio.Playback;

/// <summary>The background music bed, driven from the speak queue.</summary>
public interface IMusicMixer
{
    void SetMusic(AudioClip music, double gain);
    void ClearMusic(bool force = false);
    void UpdateState(MusicStateChange change);
}

/// <summary>Everything that can be queued for playback. Each method
/// returns the item's sequence number.</summary>
public interface ISpeechQueue
{
    /// <summary>The sequence number the next enqueued item will get.</summary>
    int NextSeq { get; }

    int Enqueue(string text, VoiceInfo voice, int sliderSpeed, double volume,
        IReadOnlyList<string>? effects = null, double pan = 0.0);

    int EnqueueAudio(string path, double volume, int speed = 100,
        IReadOnlyList<string>? effects = null, double pan = 0.0);

    int EnqueueDelay(double seconds);

    int EnqueueAudioMix(IReadOnlyList<string> paths, IReadOnlyList<double> offsets, double volume, int speed,
        IReadOnlyList<string>? effects, double pan, TrailingTts? trailingTts);

    int EnqueueMusicSet(AudioClip music, double gain);

    int EnqueueMusicClear();

    int EnqueueMusicState(MusicStateChange change);
}
