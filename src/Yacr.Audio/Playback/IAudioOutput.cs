using Yacr.Core;

namespace Yacr.Audio.Playback;

/// <summary>Blocking audio playback. Called only from the speak worker
/// thread; <see cref="Stop"/> may be called from any thread.</summary>
public interface IAudioOutput
{
    /// <summary>Play <paramref name="clip"/> and block until it ends or
    /// <see cref="Stop"/> is called. <paramref name="onStarted"/> runs on
    /// the calling thread once playback has begun.</summary>
    void Play(AudioClip clip, Action? onStarted = null);

    /// <summary>As <see cref="Play(AudioClip, Action?)"/>, but nothing is
    /// played when <paramref name="cancelled"/> is true just before
    /// playback starts, so a <see cref="Stop"/> that came while the output
    /// was being opened is not lost.</summary>
    void Play(AudioClip clip, Action? onStarted, Func<bool> cancelled)
    {
        if (!cancelled()) Play(clip, onStarted);
    }

    void Stop();

    /// <summary>Stop only if <paramref name="stillWanted"/> is true at the
    /// moment of stopping, so a stop meant for a clip that has just ended
    /// does not cut the next one.</summary>
    void Stop(Func<bool> stillWanted)
    {
        if (stillWanted()) Stop();
    }
}
