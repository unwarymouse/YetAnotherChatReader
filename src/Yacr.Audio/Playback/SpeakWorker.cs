using Yacr.Audio.Effects;
using Yacr.Core;
using Yacr.Core.Text;
using Yacr.Core.Voices;

namespace Yacr.Audio.Playback;

/// <summary>Single background thread that synthesizes and plays queued
/// items strictly one after another. Port of the Python
/// <c>ChatSpeakWorker</c>: bounded queue that evicts the oldest pending
/// item, per-item cancellation, a one-item prefetch slot so the next
/// TTS item is synthesized while the current one is playing, and item
/// kinds for soundbites, pauses, timed mixes and music control.</summary>
public sealed class SpeakWorker : ISpeechQueue, IDisposable
{
    public const int MaxQueueSize = 50;
    public const float VolumeMax = 3.0f;

    private readonly Func<string, ITtsEngine?> _engineFor;
    private readonly IAudioOutput _output;
    private readonly LinkedList<SpeakItem> _queue = new();
    private readonly HashSet<int> _cancelSeqs = new();
    private readonly object _gate = new();
    private readonly ManualResetEventSlim _wakeup = new(false);
    private (SpeakItem Item, AudioClip? Audio)? _prefetched;
    /// <summary>Item taken off the queue and being synthesized ahead of
    /// time: in neither the queue nor the prefetch slot yet.</summary>
    private int? _prefetchingSeq;
    private int _nextSeq;
    private int? _currentSeq;
    private bool _stop;
    private Thread? _thread;

    public SpeakWorker(Func<string, ITtsEngine?> engineFor, IAudioOutput output)
    {
        _engineFor = engineFor;
        _output = output;
    }

    /// <summary>Decodes a soundbite file; replaceable in tests.</summary>
    public Func<string, AudioClip> ReadAudioFile { get; set; } = AudioFiles.Read;

    /// <summary>Receives the music control items; null ignores them.</summary>
    public IMusicMixer? MusicMixer { get; set; }

    /// <summary>Error text for the status bar.</summary>
    public event Action<string>? Failed;

    /// <summary>Informational text for the status bar: (message, timeout ms).</summary>
    public event Action<string, int>? Status;

    /// <summary>Sequence number of an item that finished (played, skipped,
    /// cancelled, failed or evicted).</summary>
    public event Action<int>? ItemDone;

    /// <summary>Number of pending items evicted because the queue was full.</summary>
    public event Action<int>? Dropped;

    /// <summary>Sequence number of each item counted by <see cref="Dropped"/>,
    /// raised before its <see cref="ItemDone"/>.</summary>
    public event Action<int>? ItemDropped;

    public int NextSeq
    {
        get { lock (_gate) return _nextSeq; }
    }

    public void Start()
    {
        if (_thread != null) return;
        _thread = new Thread(Run) { IsBackground = true, Name = "SpeakWorker" };
        _thread.Start();
    }

    // ---- Enqueue ---------------------------------------------------------

    private int Submit(Func<int, SpeakItem> make)
    {
        int seq;
        SpeakItem? evicted = null;
        bool wasCancelled = false;
        lock (_gate)
        {
            seq = _nextSeq++;
            var item = make(seq);
            bool add = true;
            if (_queue.Count >= MaxQueueSize)
            {
                static bool IsMusicControl(SpeakItem item) => item is MusicSetItem or MusicClearItem or MusicStateItem;

                // A cancelled item waiting to be skipped goes first: nothing
                // is lost, and a wanted item must not make way for it.
                var node = _queue.First;
                while (node != null && (IsMusicControl(node.Value) || !_cancelSeqs.Contains(node.Value.Seq)))
                    node = node.Next;
                wasCancelled = node != null;
                // Otherwise drop the oldest speech or sound. Music controls
                // are never dropped: they are cheap, and a dropped clear
                // would cut the music now, under speech still playing.
                if (node is null)
                {
                    node = _queue.First;
                    while (node != null && IsMusicControl(node.Value)) node = node.Next;
                }
                if (node != null)
                {
                    evicted = node.Value;
                    _queue.Remove(node);
                }
                else if (!IsMusicControl(item))
                {
                    // Only music controls are waiting: the new item is the one that does not fit.
                    evicted = item;
                    add = false;
                }
            }
            if (add)
            {
                _queue.AddLast(item);
                Monitor.PulseAll(_gate);
            }
        }
        if (evicted != null)
        {
            if (!wasCancelled)
            {
                Dropped?.Invoke(1);
                ItemDropped?.Invoke(evicted.Seq);
            }
            FinishSkipped(evicted, clearCurrent: false);
        }
        return seq;
    }

    public int Enqueue(string text, VoiceInfo voice, int sliderSpeed, double volume,
        IReadOnlyList<string>? effects = null, double pan = 0.0) =>
        Submit(seq => new TtsItem(seq, text, voice, sliderSpeed, volume, effects, pan));

    public int EnqueueAudio(string path, double volume, int speed = 100,
        IReadOnlyList<string>? effects = null, double pan = 0.0) =>
        Submit(seq => new AudioItem(seq, path, volume, speed, effects, pan));

    public int EnqueueDelay(double seconds) => Submit(seq => new DelayItem(seq, seconds));

    public int EnqueueAudioMix(IReadOnlyList<string> paths, IReadOnlyList<double> offsets, double volume,
        int speed, IReadOnlyList<string>? effects, double pan, TrailingTts? trailingTts) =>
        Submit(seq => new AudioMixItem(seq, paths.ToArray(), offsets.ToArray(), volume, speed, effects, pan,
            trailingTts));

    public int EnqueueMusicSet(AudioClip music, double gain) => Submit(seq => new MusicSetItem(seq, music, gain));

    public int EnqueueMusicClear() => Submit(seq => new MusicClearItem(seq));

    public int EnqueueMusicState(MusicStateChange change) => Submit(seq => new MusicStateItem(seq, change));

    // ---- Cancellation ----------------------------------------------------

    public void CancelItem(int seq) => CancelItems(new[] { seq });

    public void CancelItems(IEnumerable<int> seqs)
    {
        bool interrupt = false;
        lock (_gate)
        {
            foreach (var seq in seqs)
            {
                // A finished item is never seen again; remembering it would leak.
                if (seq < _nextSeq && !IsLiveLocked(seq)) continue;
                _cancelSeqs.Add(seq);
                if (_currentSeq == seq) interrupt = true;
            }
        }
        if (interrupt)
        {
            // Both re-check that a cancelled item is still the current one:
            // if it ended meanwhile, the next item must not be cut short.
            _output.Stop(CurrentIsCancelled);       // cuts playback
            lock (_gate)
            {
                if (CurrentIsCancelledLocked()) _wakeup.Set();   // ends a pause
            }
        }
    }

    private bool CurrentIsCancelled()
    {
        lock (_gate) return CurrentIsCancelledLocked();
    }

    private bool CurrentIsCancelledLocked() => _currentSeq is int current && _cancelSeqs.Contains(current);

    /// <summary>Whether <paramref name="seq"/> is queued, prefetched or
    /// playing. Call under <c>_gate</c>.</summary>
    private bool IsLiveLocked(int seq) =>
        _currentSeq == seq || _prefetchingSeq == seq || _prefetched?.Item.Seq == seq
        || _queue.Any(item => item.Seq == seq);

    /// <summary>Skip whatever is playing right now; queued items still play.</summary>
    public void SkipCurrent()
    {
        int? seq;
        lock (_gate) seq = _currentSeq;
        if (seq is int s) CancelItem(s);
    }

    /// <summary>True when nothing is playing, prefetched or queued.</summary>
    public bool IsIdle
    {
        get
        {
            lock (_gate)
                return _queue.Count == 0 && _currentSeq == null && _prefetched == null && _prefetchingSeq == null;
        }
    }

    /// <summary>Cancel the playing item and everything waiting behind it.</summary>
    public void CancelAll()
    {
        var seqs = new List<int>();
        lock (_gate)
        {
            foreach (var item in _queue) seqs.Add(item.Seq);
            if (_prefetched is { } pre) seqs.Add(pre.Item.Seq);
            if (_prefetchingSeq is int prefetching) seqs.Add(prefetching);
            if (_currentSeq is int current) seqs.Add(current);
        }
        if (seqs.Count > 0) CancelItems(seqs);
    }

    public void Stop()
    {
        lock (_gate)
        {
            _stop = true;
            Monitor.PulseAll(_gate);
        }
        _output.Stop();
        _wakeup.Set();
        _thread?.Join(2000);
        _thread = null;
    }

    public void Dispose() => Stop();

    private bool IsCancelled(int seq)
    {
        lock (_gate) return _cancelSeqs.Contains(seq);
    }

    private bool Stopping
    {
        get { lock (_gate) return _stop; }
    }

    /// <summary>The output's last check before it starts a clip: a Stop()
    /// that came after the worker's own check must still keep it silent.</summary>
    private bool CancelledOrStopping(int seq)
    {
        lock (_gate) return _stop || _cancelSeqs.Contains(seq);
    }

    private void Finish(int seq, bool clearCurrent = true)
    {
        lock (_gate)
        {
            _cancelSeqs.Remove(seq);
            if (clearCurrent) _currentSeq = null;
        }
        ItemDone?.Invoke(seq);
    }

    /// <summary>Finish an item that was cancelled or evicted without
    /// running it. A music clear still runs: it ends the music its message
    /// started, which would otherwise loop on.</summary>
    private void FinishSkipped(SpeakItem item, bool clearCurrent = true)
    {
        if (item is MusicClearItem) RunQuietly(() => MusicMixer?.ClearMusic());
        Finish(item.Seq, clearCurrent);
    }

    // ---- Main loop -------------------------------------------------------

    private void Run()
    {
        while (true)
        {
            SpeakItem item;
            AudioClip? audio = null;
            bool cancelled;
            lock (_gate)
            {
                if (_prefetched is { } pre)
                {
                    item = pre.Item;
                    audio = pre.Audio;
                    _prefetched = null;
                }
                else
                {
                    while (_queue.Count == 0 && !_stop) Monitor.Wait(_gate);
                    if (_stop) return;
                    item = _queue.First!.Value;
                    _queue.RemoveFirst();
                }
                if (_stop) return;
                _currentSeq = item.Seq;
                cancelled = _cancelSeqs.Contains(item.Seq);
            }

            if (cancelled)
            {
                FinishSkipped(item);
                continue;
            }

            try
            {
                switch (item)
                {
                    case TtsItem tts:
                        RunTts(tts, audio);
                        break;
                    case AudioItem sound:
                        RunAudio(sound);
                        break;
                    case AudioMixItem mix:
                        RunAudioMix(mix);
                        break;
                    case DelayItem delay:
                        RunDelay(delay);
                        break;
                    case MusicSetItem set:
                        try
                        {
                            MusicMixer?.SetMusic(set.Music, set.Gain);
                        }
                        catch (Exception ex)
                        {
                            Failed?.Invoke($"Music set failed: {ex.GetType().Name}: {ex.Message}");
                        }
                        Finish(item.Seq);
                        break;
                    case MusicClearItem:
                        RunQuietly(() => MusicMixer?.ClearMusic());
                        Finish(item.Seq);
                        break;
                    case MusicStateItem state:
                        RunQuietly(() => MusicMixer?.UpdateState(state.Change));
                        Finish(item.Seq);
                        break;
                    default:
                        Finish(item.Seq);
                        break;
                }
            }
            catch (Exception ex)
            {
                // One bad item (an effect edge case, out of memory on a huge
                // soundbite) must not take down the worker or the app.
                AppLog.Warn($"Speech item failed: {ex}");
                Failed?.Invoke($"Item failed: {ex.GetType().Name}: {ex.Message}");
                bool stillCurrent;
                lock (_gate) stillCurrent = _currentSeq == item.Seq;
                if (stillCurrent) Finish(item.Seq);
            }
        }
    }

    private static void RunQuietly(Action action)
    {
        try
        {
            action();
        }
        catch (Exception ex)
        {
            AppLog.Warn($"Music control failed: {ex.Message}");
        }
    }

    private static float ClampVolume(double volume) => (float)Math.Clamp(volume, 0.0, VolumeMax);

    /// <summary>Apply <paramref name="gain"/>. Above 1 (a volume over
    /// 100%) peaks are rounded off by a soft limiter instead of clipping
    /// harshly; at or below 1 the samples are simply scaled.</summary>
    internal static AudioClip Scale(AudioClip clip, float gain)
    {
        if (gain == 1f && !HasNonFinite(clip.Samples)) return clip;
        var scaled = new float[clip.Samples.Length];
        if (gain <= 1f)
        {
            // A NaN sample (a damaged float WAV) becomes silence and an
            // infinite one full scale, as in SoftLimit.
            for (int i = 0; i < scaled.Length; i++)
            {
                float s = clip.Samples[i];
                if (float.IsNaN(s)) s = 0f;
                else if (float.IsInfinity(s)) s = s > 0 ? 1f : -1f;
                scaled[i] = s * gain;
            }
        }
        else
        {
            for (int i = 0; i < scaled.Length; i++) scaled[i] = SoftLimit(clip.Samples[i] * gain);
        }
        return clip with { Samples = scaled };
    }

    private static bool HasNonFinite(float[] samples)
    {
        foreach (float s in samples)
            if (!float.IsFinite(s)) return true;
        return false;
    }

    private const float LimiterKnee = 0.8f;

    /// <summary>Linear up to the knee, then eased towards (never past) full
    /// scale. A NaN sample (a damaged float WAV) becomes silence:
    /// <see cref="Math.Sign(float)"/> throws on NaN and would fail the item.</summary>
    internal static float SoftLimit(float x)
    {
        if (float.IsNaN(x)) return 0f;
        float a = Math.Abs(x);
        if (a <= LimiterKnee) return x;
        float over = (a - LimiterKnee) / (1f - LimiterKnee);
        return Math.Sign(x) * (LimiterKnee + (1f - LimiterKnee) * MathF.Tanh(over));
    }

    private static double PyRound(double x) => Math.Round(x, MidpointRounding.ToEven);

    // ---- TTS -------------------------------------------------------------

    private void RunTts(TtsItem item, AudioClip? audio)
    {
        audio ??= SynthFor(item);
        if (audio is not { } clip || clip.Samples.Length == 0 || Stopping || IsCancelled(item.Seq))
        {
            Finish(item.Seq);
            return;
        }

        clip = Scale(clip, ClampVolume(item.Volume));
        try
        {
            _output.Play(clip, PrefetchNext, () => CancelledOrStopping(item.Seq));
        }
        catch (Exception ex)
        {
            Failed?.Invoke($"Speak failed: {ex.GetType().Name}: {ex.Message}");
        }
        Finish(item.Seq);
    }

    /// <summary>Synthesized audio with the item's effects and pan applied,
    /// or null when the text was blank or synthesis failed (Failed raised).</summary>
    private AudioClip? SynthFor(TtsItem item)
    {
        var text = item.Text.Trim();
        if (text.Length == 0) return null;
        try
        {
            var engine = _engineFor(item.Voice.Kind);
            if (engine is null)
            {
                Failed?.Invoke($"Unknown voice kind: {item.Voice.Kind}");
                return null;
            }
            if (engine.Synth(text, item.Voice, item.SliderSpeed) is not { } clip) return null;
            if (item.Effects is { Count: > 0 }) clip = AudioEffects.ApplyAll(item.Effects, clip);
            if (item.Pan != 0) clip = AudioEffects.ApplyPan(clip, item.Pan);
            return clip;
        }
        catch (Exception ex)
        {
            Failed?.Invoke($"Speak failed: {ex.GetType().Name}: {ex.Message}");
            return null;
        }
    }

    /// <summary>Runs on the worker thread while the current item plays:
    /// take the next queued item and, if it is TTS, synthesize it now.</summary>
    private void PrefetchNext()
    {
        SpeakItem next;
        bool cancelled;
        lock (_gate)
        {
            if (_prefetched != null || _queue.Count == 0 || _stop) return;
            next = _queue.First!.Value;
            _queue.RemoveFirst();
            cancelled = _cancelSeqs.Contains(next.Seq);
            if (!cancelled) _prefetchingSeq = next.Seq;
        }

        if (cancelled)
        {
            FinishSkipped(next, clearCurrent: false);
            return;
        }

        if (next is TtsItem tts)
        {
            var audio = SynthFor(tts);
            if (audio is null)
            {
                lock (_gate) _prefetchingSeq = null;
                Finish(next.Seq, clearCurrent: false);
                return;
            }
            lock (_gate)
            {
                _prefetched = (tts, audio);
                _prefetchingSeq = null;
            }
        }
        else
        {
            lock (_gate)
            {
                _prefetched = (next, null);
                _prefetchingSeq = null;
            }
        }
    }

    // ---- Soundbite -------------------------------------------------------

    private AudioClip? TryReadFile(string path)
    {
        try
        {
            return ReadAudioFile(path);
        }
        catch (Exception ex)
        {
            Status?.Invoke($"Soundbite skipped ({ex.GetType().Name}): {path}", 4000);
            return null;
        }
    }

    private void RunAudio(AudioItem item)
    {
        if (TryReadFile(item.Path) is not { } clip
            || IsCancelled(item.Seq) || Stopping || clip.Samples.Length == 0)
        {
            Finish(item.Seq);
            return;
        }

        // Volume after effects (as for speech): effects that normalize the
        // peak would otherwise undo a boost above 100%.
        if (item.Effects is { Count: > 0 }) clip = AudioEffects.ApplyAll(item.Effects, clip);
        if (item.Pan != 0) clip = AudioEffects.ApplyPan(clip, item.Pan);
        clip = Scale(clip, ClampVolume(item.Volume));

        // Speed by sample-rate trick: faster rate = faster and higher.
        if (item.Speed != 100)
        {
            int speed = Math.Clamp(item.Speed, 50, 200);
            clip = clip with { SampleRate = Math.Max(1, (int)(clip.SampleRate * speed / 100.0)) };
        }

        try
        {
            _output.Play(clip, null, () => CancelledOrStopping(item.Seq));
        }
        catch (Exception ex)
        {
            Failed?.Invoke($"Soundbite play failed: {ex.GetType().Name}: {ex.Message}");
        }
        Finish(item.Seq);
    }

    // ---- Mix -------------------------------------------------------------

    private void RunAudioMix(AudioMixItem item)
    {
        var sources = new List<(AudioClip Clip, double Offset)>();
        float soundVolume = ClampVolume(item.Volume);
        int speed = Math.Clamp(item.Speed, 50, 200);

        for (int i = 0; i < item.Paths.Count && i < item.Offsets.Count; i++)
        {
            if (TryReadFile(item.Paths[i]) is not { } clip) continue;
            if (item.Effects is { Count: > 0 }) clip = AudioEffects.ApplyAll(item.Effects, clip);
            if (item.Pan != 0) clip = AudioEffects.ApplyPan(clip, item.Pan);
            clip = Scale(clip, soundVolume);
            // Speed is baked into the buffer here (not the playback rate)
            // so the speech in the same mix keeps its own speed.
            if (speed != 100 && clip.Frames > 1)
                clip = AudioMath.ResampleLinear(clip, Math.Max(1, (int)PyRound(clip.Frames * 100.0 / speed)));
            sources.Add((clip, item.Offsets[i]));
        }

        if (item.TrailingTts is { } tt)
        {
            if (IsCancelled(item.Seq) || Stopping)
            {
                Finish(item.Seq);
                return;
            }
            Status?.Invoke(
                FormattableString.Invariant(
                    $"Mix-TTS: synth {PyText.Length(tt.Text)}-char line in '{tt.Voice.Label}' @ {tt.OffsetSeconds:F2}s"),
                3000);
            var speech = SynthFor(new TtsItem(item.Seq, tt.Text, tt.Voice, tt.SliderSpeed, tt.Volume, tt.Effects, tt.Pan));
            if (speech is not { } speechClip)
                Status?.Invoke($"Mix-TTS dropped: synth returned no audio for '{tt.Voice.Label}'", 4000);
            else
                sources.Add((Scale(speechClip, ClampVolume(tt.Volume)), tt.OffsetSeconds));
        }

        if (sources.Count == 0 || IsCancelled(item.Seq) || Stopping)
        {
            Finish(item.Seq);
            return;
        }

        AudioClip mixed;
        if (sources.Count == 1 && sources[0].Offset == 0.0)
        {
            mixed = sources[0].Clip;
        }
        else
        {
            int masterRate = sources[0].Clip.SampleRate;
            if (masterRate <= 0)
            {
                Failed?.Invoke($"Mixed soundbite skipped: first source had invalid sample rate {masterRate}");
                Finish(item.Seq);
                return;
            }
            if (Mix(sources, masterRate) is not { } built)
            {
                Finish(item.Seq);
                return;
            }
            mixed = built;
        }

        try
        {
            _output.Play(mixed, null, () => CancelledOrStopping(item.Seq));
        }
        catch (Exception ex)
        {
            Failed?.Invoke($"Mixed soundbite play failed: {ex.GetType().Name}: {ex.Message}");
        }
        Finish(item.Seq);
    }

    /// <summary>Sum the sources into one buffer at <paramref name="masterRate"/>,
    /// each starting at its offset. Stereo when any source is stereo.</summary>
    private static AudioClip? Mix(List<(AudioClip Clip, double Offset)> sources, int masterRate)
    {
        var normalized = new List<(AudioClip Clip, int Start)>();
        foreach (var (clip, offset) in sources)
        {
            var c = clip;
            if (c.SampleRate != masterRate && c.Frames > 1 && c.SampleRate > 0)
            {
                int newFrames = (int)PyRound((double)c.Frames * masterRate / c.SampleRate);
                if (newFrames > 0) c = AudioMath.ResampleLinear(c, newFrames);
            }
            normalized.Add((c, (int)PyRound(offset * masterRate)));
        }

        bool stereo = normalized.Any(n => n.Clip.Channels == 2);
        int mixFrames = normalized.Max(n => n.Start + n.Clip.Frames);
        if (mixFrames <= 0) return null;

        int channels = stereo ? 2 : 1;
        var mixed = new float[mixFrames * channels];
        foreach (var (clip, start) in normalized)
        {
            for (int i = 0; i < clip.Frames; i++)
            {
                int frame = start + i;
                if (frame < 0 || frame >= mixFrames) continue;
                if (!stereo)
                {
                    mixed[frame] += clip.Samples[i];
                }
                else if (clip.Channels == 1)
                {
                    mixed[frame * 2] += clip.Samples[i];
                    mixed[frame * 2 + 1] += clip.Samples[i];
                }
                else
                {
                    mixed[frame * 2] += clip.Samples[i * 2];
                    mixed[frame * 2 + 1] += clip.Samples[i * 2 + 1];
                }
            }
        }
        return new AudioClip(mixed, masterRate, channels);
    }

    // ---- Pause -----------------------------------------------------------

    private void RunDelay(DelayItem item)
    {
        double seconds = Math.Max(0.0, item.Seconds);
        bool skip;
        // Reset under the lock: a cancel sets the event under it only while
        // its item is current, so an earlier item's cancel cannot end this pause.
        lock (_gate)
        {
            _wakeup.Reset();
            skip = _cancelSeqs.Contains(item.Seq) || _stop;
        }
        if (!skip)
            _wakeup.Wait(TimeSpan.FromSeconds(Math.Min(seconds, 3600)));
        Finish(item.Seq);
    }
}
