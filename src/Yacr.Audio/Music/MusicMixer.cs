using NAudio.CoreAudioApi;
using NAudio.Wave;
using NAudio.Wave.SampleProviders;
using Yacr.Audio.Effects;
using Yacr.Audio.Playback;
using Yacr.Core;

namespace Yacr.Audio.Music;

/// <summary>The music bed: loops one clip underneath speech on its own
/// output stream, with volume, pan, speed, pitch, effects, fades and
/// pauses that can change while it plays (port of
/// <c>controllers/music_mixer.py</c>). <see cref="Render"/> produces the
/// audio from the current state and is all the tests need; the WASAPI
/// stream that calls it starts on the first <see cref="SetMusic"/>.</summary>
public sealed class MusicMixer : IMusicMixer, IDisposable
{
    public const int TargetSampleRate = 24000;
    public const int BlockSize = 512;

    private sealed class Fade
    {
        public bool IsOut;
        public int Total;
        public int Done;
    }

    // ---- Playback state (guarded by _lock) ----
    private readonly object _lock = new();
    private float[]? _music;
    private int _offset;
    private double _gain;
    private double? _volumeOverride;
    private double _pan;
    private double _speedMult = 1.0;
    private double _pitchMult = 1.0;
    private List<string> _effects = new();
    private Fade? _fade;
    private double _pendingFadeinSeconds;
    private int _pauseSamplesLeft;
    private bool _pendingClear;
    // A state change arrived for the next message while a clear waited on
    // a fade-out: the modifiers were already reset for it, so the clear
    // must not reset them again.
    private bool _clearedModifiers;

    // The music with _effects applied to the whole clip, so delays, sweeps
    // and pitch work as on speech (null: no effects, or not ready yet).
    // Always _music's length; _effectRate is the pitch effects' playback
    // rate change. _effectsGeneration outdates a run still processing.
    private float[]? _effected;
    private double _effectRate = 1.0;
    private int _effectsGeneration;
    // A new clip's effects are still processing: render silence (without
    // advancing) so its first sample heard is already shaped.
    private bool _awaitingEffects;

    /// <summary>Clips up to this many samples (20 s) get their effects at
    /// once; longer ones in the background. A new long clip stays silent
    /// until its effects are ready; an effects change on a playing clip
    /// keeps the current sound until the new one is ready.</summary>
    private const int SyncEffectsLimit = TargetSampleRate * 20;

    // ---- Output stream (guarded by _streamLock) ----
    private readonly object _streamLock = new();
    private MMDeviceEnumerator? _enumerator;
    private MMDevice? _device;
    private WasapiPlayer? _player;
    private string? _deviceId;

    /// <summary>Open the output stream when music is first set. Tests
    /// turn this off and call <see cref="Render"/> directly.</summary>
    public bool AutoStart { get; set; } = true;

    public bool IsRunning
    {
        get { lock (_streamLock) return _player != null; }
    }

    public bool HasMusic
    {
        get { lock (_lock) return _music != null; }
    }

    // ---- Control ---------------------------------------------------------

    private void ResetModifiers()
    {
        _volumeOverride = null;
        _pan = 0.0;
        _speedMult = 1.0;
        _pitchMult = 1.0;
        _effects = new List<string>();
        DropEffected();
        _pauseSamplesLeft = 0;
    }

    private void DropEffected()
    {
        _effected = null;
        _effectRate = 1.0;
        _effectsGeneration++;
        _awaitingEffects = false;
    }

    /// <summary>Apply the current effects to the whole music clip. The
    /// sound playing now (shaped or plain) keeps playing until the new
    /// version is ready, so a change never leaves a gap of plain music.</summary>
    private void ProcessEffects()
    {
        float[]? music;
        List<string> effects;
        int generation;
        lock (_lock)
        {
            music = _music;
            effects = _effects;
            if (music is null || effects.Count == 0)
            {
                DropEffected();
                return;
            }
            generation = ++_effectsGeneration;
        }

        void Run()
        {
            var shaped = ApplyEffects(music, effects);
            lock (_lock)
            {
                if (generation != _effectsGeneration || !ReferenceEquals(music, _music)) return;
                // Failed effects would fail again: fall back to plain music.
                if (shaped is (var result, var rate))
                {
                    _effected = result;
                    _effectRate = rate;
                }
                else
                {
                    _effected = null;
                    _effectRate = 1.0;
                }
                _awaitingEffects = false;
            }
        }

        if (music.Length <= SyncEffectsLimit) Run();
        else Task.Run(Run);
    }

    /// <summary><paramref name="music"/> with <paramref name="effects"/>
    /// applied (same length) and the playback rate change, or null when
    /// the effects failed.</summary>
    private static (float[] Effected, double Rate)? ApplyEffects(float[] music, List<string> effects)
    {
        float[] result;
        double rate;
        try
        {
            var processed = AudioEffects.ApplyAll(effects, new AudioClip(music, TargetSampleRate));
            result = AudioMath.ToMono(processed);
            rate = processed.SampleRate / (double)TargetSampleRate;
        }
        catch (Exception ex)
        {
            AppLog.Warn($"Music effects failed: {ex.Message}");
            return null;
        }
        if (result.Length != music.Length) Array.Resize(ref result, music.Length);
        return (result, rate > 0 ? rate : 1.0);
    }

    public void SetMusic(AudioClip music, double gain)
    {
        if (music.Samples.Length == 0) return;
        var buffer = AudioMath.ResampleRate(AudioMath.ToMono(music), music.SampleRate, TargetSampleRate);
        if (buffer.Length == 0) return;

        // A short clip gets its effects before it is heard, so its first
        // block is already shaped (the stream may be running already).
        List<string> effects;
        lock (_lock) effects = _pendingClear && !_clearedModifiers ? new List<string>() : _effects;
        bool shapeNow = effects.Count > 0 && buffer.Length <= SyncEffectsLimit;
        var shaped = shapeNow ? ApplyEffects(buffer, effects) : null;

        bool effectsPending;
        lock (_lock)
        {
            if (_pendingClear)
            {
                // A clear was waiting on a fade-out; new music supersedes it.
                // It resets what the clear would have, the last message's
                // *mfadein* included.
                if (!_clearedModifiers)
                {
                    ResetModifiers();
                    _pendingFadeinSeconds = 0.0;
                }
                _pendingClear = false;
                _clearedModifiers = false;
            }
            _music = buffer;
            DropEffected();
            bool sameEffects = ReferenceEquals(effects, _effects);
            if (shaped is (var effected, var rate) && sameEffects)
            {
                _effected = effected;
                _effectRate = rate;
            }
            // Effects that failed now would fail again: not retried.
            effectsPending = _effects.Count > 0 && !(shapeNow && sameEffects);
            _awaitingEffects = effectsPending;
            _offset = 0;
            _gain = gain;
            if (_pendingFadeinSeconds > 0)
            {
                _fade = new Fade
                {
                    IsOut = false,
                    Total = Math.Max(1, (int)(_pendingFadeinSeconds * TargetSampleRate)),
                    Done = 0,
                };
                _pendingFadeinSeconds = 0.0;
            }
            else
            {
                _fade = null;
            }
        }
        if (effectsPending) ProcessEffects();
        if (AutoStart) Start();
    }

    /// <summary>Stop the music and reset its modifiers. While a fade-out
    /// is running the clear waits for it to finish, unless
    /// <paramref name="force"/> is set.</summary>
    public void ClearMusic(bool force = false)
    {
        lock (_lock)
        {
            if (!force && _fade is { IsOut: true })
            {
                _pendingClear = true;
                _clearedModifiers = false;
                return;
            }
            _music = null;
            _offset = 0;
            ResetModifiers();
            _fade = null;
            _pendingFadeinSeconds = 0.0;
            _pendingClear = false;
            _clearedModifiers = false;
        }
    }

    public void UpdateState(MusicStateChange change)
    {
        UpdateStateCore(change);
        if (change.Effects != null) ProcessEffects();
    }

    private void UpdateStateCore(MusicStateChange change)
    {
        lock (_lock)
        {
            if (_pendingClear && !_clearedModifiers)
            {
                // This change is for the next message: start it from defaults now.
                ResetModifiers();
                _pendingFadeinSeconds = 0.0;
                _clearedModifiers = true;
            }
            if (change.VolumeOverride is { } volume) _volumeOverride = Math.Max(0.0, Math.Min(2.0, volume));
            if (change.Pan is { } pan) _pan = Math.Max(-1.0, Math.Min(1.0, pan));
            if (change.SpeedMult is { } speed) _speedMult = Math.Max(0.1, Math.Min(4.0, speed));
            if (change.PitchMult is { } pitch) _pitchMult = Math.Max(0.1, Math.Min(4.0, pitch));
            if (change.Effects is { } effects) _effects = effects.ToList();

            if (change.StartFadeout is { } fadeout && _music != null && fadeout > 0)
            {
                int total = Math.Max(1, (int)(fadeout * TargetSampleRate));
                int done = 0;
                if (_fade is { } previous)
                {
                    // Start from the level the running fade has reached.
                    double p = Math.Min(1.0, previous.Done / (double)Math.Max(1, previous.Total));
                    double gainNow = previous.IsOut ? 1.0 - p : p;
                    done = (int)((1.0 - gainNow) * total);
                }
                _fade = new Fade { IsOut = true, Total = total, Done = Math.Min(done, total - 1) };
            }

            if (change.PendingFadein is { } fadein) _pendingFadeinSeconds = Math.Max(0.0, fadein);

            if (change.StartPause is { } pause && pause > 0)
                _pauseSamplesLeft = Math.Max(1, (int)(pause * TargetSampleRate));
        }
    }

    // ---- Rendering -------------------------------------------------------

    private static double PyRound(double x) => Math.Round(x, MidpointRounding.ToEven);

    /// <summary>Fill <paramref name="output"/> with <paramref name="frames"/>
    /// frames of interleaved stereo at 24 kHz.</summary>
    public void Render(Span<float> output, int frames)
    {
        var target = output[..(frames * 2)];
        lock (_lock)
        {
            if (_music is null || _awaitingEffects)
            {
                target.Clear();
                return;
            }

            double rate = _speedMult * _pitchMult * (_effected != null ? _effectRate : 1.0);
            if (_pauseSamplesLeft > 0)
            {
                int wouldConsume = Math.Max(1, (int)PyRound(frames * rate));
                _pauseSamplesLeft = Math.Max(0, _pauseSamplesLeft - wouldConsume);
                target.Clear();
                return;
            }

            // Read more or fewer source samples than we output, then
            // stretch back to the block size: that is the speed/pitch change.
            float[] slice = ReadMusicSlice(Math.Max(1, (int)PyRound(frames * rate)));
            if (slice.Length != frames)
            {
                if (slice.Length > 1)
                {
                    slice = AudioMath.ResampleLinear(slice, frames);
                }
                else
                {
                    float value = slice.Length > 0 ? slice[0] : 0f;
                    slice = new float[frames];
                    Array.Fill(slice, value);
                }
            }

            float left = 1f, right = 1f;
            if (_pan != 0)
            {
                double angle = (_pan + 1.0) * (Math.PI / 4.0);
                left = (float)Math.Cos(angle);
                right = (float)Math.Sin(angle);
            }

            // Gain is read first: a fade-out that ends here resets it. The
            // fade advances even while silent, so a fade-out (and the clear
            // waiting on it) still ends at volume 0.
            double gain = _volumeOverride ?? _gain;
            float[] envelope = ComputeFadeEnvelope(frames);
            if (gain <= 0)
            {
                target.Clear();
                return;
            }

            float g = (float)gain;
            for (int i = 0; i < frames; i++)
            {
                target[i * 2] = slice[i] * left * g * envelope[i];
                target[i * 2 + 1] = slice[i] * right * g * envelope[i];
            }
        }
    }

    /// <summary>The next <paramref name="length"/> samples, wrapping
    /// around to loop the clip.</summary>
    private float[] ReadMusicSlice(int length)
    {
        var music = _effected ?? _music!;
        int musicLength = music.Length;
        var slice = new float[Math.Max(0, length)];
        if (length <= 0 || musicLength == 0) return slice;

        if (_offset + length <= musicLength)
        {
            Array.Copy(music, _offset, slice, 0, length);
            _offset += length;
            return slice;
        }

        int written = musicLength - _offset;
        Array.Copy(music, _offset, slice, 0, written);
        int remaining = length - written;
        while (remaining > musicLength)
        {
            Array.Copy(music, 0, slice, written, musicLength);
            written += musicLength;
            remaining -= musicLength;
        }
        Array.Copy(music, 0, slice, written, remaining);
        _offset = remaining % musicLength;
        return slice;
    }

    private float[] ComputeFadeEnvelope(int n)
    {
        var envelope = new float[n];
        var fade = _fade;
        if (fade is null)
        {
            Array.Fill(envelope, 1f);
            return envelope;
        }

        float total = Math.Max(1, fade.Total);
        for (int i = 0; i < n; i++)
        {
            float progress = Math.Clamp((fade.Done + i) / total, 0f, 1f);
            envelope[i] = fade.IsOut ? 1.0f - progress : progress;
        }
        fade.Done += n;
        if (fade.Done >= fade.Total)
        {
            if (fade.IsOut)
            {
                _music = null;
                DropEffected();
                _offset = 0;
                if (_pendingClear)
                {
                    if (!_clearedModifiers)
                    {
                        ResetModifiers();
                        _pendingFadeinSeconds = 0.0;
                    }
                    _pendingClear = false;
                    _clearedModifiers = false;
                }
            }
            _fade = null;
        }
        return envelope;
    }

    // ---- Output stream ---------------------------------------------------

    /// <summary>Endless stereo 24 kHz source that pulls rendered blocks.</summary>
    private sealed class BlockProvider : ISampleProvider
    {
        private readonly MusicMixer _mixer;
        private readonly float[] _block = new float[BlockSize * 2];
        private int _position = BlockSize * 2;

        public BlockProvider(MusicMixer mixer) => _mixer = mixer;

        public WaveFormat WaveFormat { get; } = WaveFormat.CreateIeeeFloatWaveFormat(TargetSampleRate, 2);

        public int Read(Span<float> buffer)
        {
            int written = 0;
            while (written < buffer.Length)
            {
                if (_position >= _block.Length)
                {
                    _mixer.Render(_block, BlockSize);
                    _position = 0;
                }
                int count = Math.Min(_block.Length - _position, buffer.Length - written);
                _block.AsSpan(_position, count).CopyTo(buffer[written..]);
                _position += count;
                written += count;
            }
            return buffer.Length;
        }
    }

    private void Start()
    {
        lock (_streamLock)
        {
            if (_player != null)
            {
                if (_player.PlaybackState != PlaybackState.Stopped) return;
                // The stream ended on its own (its device was unplugged or
                // invalidated): open it again, or music stays silent for good.
                DisposeStream();
            }
            try
            {
                _enumerator = new MMDeviceEnumerator();
                _device = WasapiAudioOutput.ResolveDevice(_enumerator, _deviceId);
                int mixRate;
                using (var client = _device.CreateAudioClient())
                    mixRate = client.MixFormat.SampleRate;

                ISampleProvider source = new BlockProvider(this);
                if (mixRate != TargetSampleRate) source = new WdlResamplingSampleProvider(source, mixRate);

                var previousContext = SynchronizationContext.Current;
                SynchronizationContext.SetSynchronizationContext(null);
                try
                {
                    _player = new WasapiPlayerBuilder()
                        .WithDevice(_device)
                        .WithSharedMode()
                        .WithEventSync()
                        .WithLatency(80)
                        .Build();
                }
                finally
                {
                    SynchronizationContext.SetSynchronizationContext(previousContext);
                }
                _player.Init(source);
                _player.Play();
            }
            catch (Exception ex)
            {
                AppLog.Warn($"Music output could not start: {ex.Message}");
                DisposeStream();
            }
        }
    }

    private void DisposeStream()
    {
        try
        {
            _player?.Stop();
            _player?.Dispose();
        }
        catch (Exception ex)
        {
            AppLog.Warn($"Music output stop failed: {ex.Message}");
        }
        _player = null;
        _device?.Dispose();
        _device = null;
        _enumerator?.Dispose();
        _enumerator = null;
    }

    /// <summary>Close the output stream (music state is kept).</summary>
    public void Stop()
    {
        lock (_streamLock) DisposeStream();
    }

    /// <summary>Route the music bed to another output device; null or
    /// empty selects the system default.</summary>
    public void SetDevice(string? deviceId)
    {
        lock (_streamLock)
        {
            if ((_deviceId ?? "") == (deviceId ?? "")) return;
            bool wasRunning = _player != null;
            DisposeStream();
            _deviceId = deviceId;
            if (wasRunning) Start();
        }
    }

    public void Dispose() => Stop();
}
