using Yacr.Audio.Chat;
using Yacr.Audio.Effects;
using Yacr.Audio.Playback;
using Yacr.Core;
using Yacr.Core.Chat;
using Yacr.Core.Settings;
using Yacr.Core.Soundbites;

namespace Yacr.Audio.Music;

/// <summary>Background-music clips for <c>*music:name*</c>: one file per
/// name, decoded to mono 24 kHz and kept in a size-limited cache.</summary>
public sealed class MusicController : IMusicLibrary
{
    public const int TargetSampleRate = 24000;

    /// <summary>Default gain under speech (about -10.5 dB).</summary>
    public const double DefaultGain = 0.30;

    private const string EntriesKey = "chat_music";
    private const string GainKey = "chat_music_gain_pct";

    private readonly SettingsStore _settings;
    private readonly Dictionary<string, AudioClip> _cache = new(StringComparer.OrdinalIgnoreCase);
    private readonly LinkedList<string> _lru = new();        // oldest first; same keys as _cache
    private long _cachedSamples;
    private readonly object _gate = new();
    private int _generation;            // bumped by ClearCache, so a stale decode is not cached

    /// <summary>Decode entries on a background thread (up to the cache
    /// budget) whenever the cache is cleared, so a chat <c>*music:*</c>
    /// tag (handled on the UI thread) does not stall on decoding a long file.</summary>
    public bool PrewarmInBackground { get; set; }

    public MusicController(SettingsStore settings, string musicDir)
    {
        _settings = settings;
        MusicDir = musicDir;
        Entries = new Dictionary<string, string>();
        ReloadFromSettings();
    }

    public string MusicDir { get; }

    /// <summary>lower-case name -> file name in the music folder.</summary>
    public Dictionary<string, string> Entries { get; private set; }

    /// <summary>Music gain, 0..1.</summary>
    public double Gain { get; private set; }

    public void Save() => _settings.SaveStringMap(EntriesKey, Entries);

    public void ReloadFromSettings()
    {
        Entries = _settings.LoadStringMap(EntriesKey);
        Gain = Math.Clamp(_settings.GetInt(GainKey, (int)(DefaultGain * 100)) / 100.0, 0.0, 1.0);
        ClearCache();
    }

    /// <summary>Set the gain; <paramref name="save"/> false applies it
    /// without writing settings (a slider being dragged), then call
    /// <see cref="SaveGain"/>.</summary>
    public void SetGain(double fraction, bool save = true)
    {
        Gain = Math.Clamp(fraction, 0.0, 1.0);
        if (save) SaveGain();
    }

    public void SaveGain() => _settings.SetInt(GainKey, (int)Math.Round(Gain * 100, MidpointRounding.ToEven));

    public bool Add(string? name, string? fileName)
    {
        string n = (name ?? "").Trim();
        string f = (fileName ?? "").Trim();
        if (n.Length == 0 || f.Length == 0) return false;
        string key = n.ToLowerInvariant();
        if (Entries.ContainsKey(key)) return false;
        Entries[key] = f;
        Save();
        if (PrewarmInBackground) Prewarm();
        return true;
    }

    public bool Update(string? oldName, string? newName, string? newFileName)
    {
        if (string.IsNullOrEmpty(oldName) || string.IsNullOrEmpty(newName) || string.IsNullOrEmpty(newFileName))
            return false;
        string oldKey = oldName.Trim().ToLowerInvariant();
        string newKey = newName.Trim().ToLowerInvariant();
        if (!Entries.ContainsKey(oldKey)) return false;
        if (newKey != oldKey && Entries.ContainsKey(newKey)) return false;
        Entries.Remove(oldKey);
        Entries[newKey] = newFileName.Trim();
        Save();
        ClearCache();
        return true;
    }

    public bool Remove(string? name)
    {
        string key = (name ?? "").Trim().ToLowerInvariant();
        string? path = FindPath(key);
        if (!Entries.Remove(key)) return false;
        Save();
        // Free its budget, unless another entry plays the same file.
        if (path != null && !Entries.Keys.Any(k => string.Equals(FindPath(k), path, StringComparison.OrdinalIgnoreCase)))
        {
            lock (_gate) Evict(path);
        }
        return true;
    }

    public string? FindPath(string? name)
    {
        if (string.IsNullOrEmpty(name)) return null;
        if (!Entries.TryGetValue(name.Trim().ToLowerInvariant(), out var fileName) || fileName.Length == 0)
            return null;
        string path = Path.Combine(MusicDir, fileName);
        return File.Exists(path) ? path : null;
    }

    /// <summary>The clip for <paramref name="name"/> as mono 24 kHz, or
    /// null when the name is unknown or the file cannot be read.</summary>
    public AudioClip? GetAudio(string? name)
    {
        return FindPath(name) is { } path ? Load(path) : null;
    }

    /// <summary>Most decoded samples kept (about 100 MB; roughly 17
    /// minutes of music). Least recently used clips are dropped first.</summary>
    public long CacheBudgetSamples { get; set; } = 25_000_000;

    /// <summary>Decoded samples now cached.</summary>
    public long CachedSamples
    {
        get { lock (_gate) return _cachedSamples; }
    }

    /// <summary>A decode in progress, shared by everyone who asks for
    /// the file meanwhile.</summary>
    private sealed class PendingDecode
    {
        public required Lazy<AudioClip?> Clip;
        public volatile bool Wanted;     // asked for by a player, not just preloading
    }

    private readonly Dictionary<string, PendingDecode> _inflight = new(StringComparer.OrdinalIgnoreCase);
    private int _prewarmRun;             // bumped per Prewarm, so an older one stops

    private AudioClip? Load(string path, bool prewarm = false)
    {
        PendingDecode pending;
        lock (_gate)
        {
            if (_cache.TryGetValue(path, out var cached))
            {
                if (!prewarm) Touch(path);       // preloading is not use
                return cached;
            }
            if (!_inflight.TryGetValue(path, out pending!))
            {
                if (prewarm && _cachedSamples >= CacheBudgetSamples) return null;   // full: load on use
                int generation = _generation;
                var created = new PendingDecode { Clip = null! };
                created.Clip = new Lazy<AudioClip?>(() => Decode(path, generation, created));
                _inflight[path] = pending = created;
            }
            if (!prewarm) pending.Wanted = true;
        }
        return pending.Clip.Value;
    }

    private AudioClip? Decode(string path, int generation, PendingDecode pending)
    {
        AudioClip? clip = null;
        try
        {
            var decoded = AudioFiles.Read(path);
            var mono = AudioMath.ResampleRate(AudioMath.ToMono(decoded), decoded.SampleRate, TargetSampleRate);
            clip = new AudioClip(mono, TargetSampleRate);
        }
        catch (Exception ex)
        {
            AppLog.Warn($"Music file could not be read ({ex.GetType().Name}): {path}");
        }
        lock (_gate)
        {
            if (generation != _generation) return clip;       // cache was cleared meanwhile
            _inflight.Remove(path);
            if (clip is { } c && !_cache.ContainsKey(path)) Store(path, c, preloading: !pending.Wanted);
        }
        return clip;
    }

    /// <summary>Cache <paramref name="clip"/>, dropping least recently used
    /// clips to make room. Preloading never drops clips; a played clip
    /// is always kept, even one larger than the budget on its own. Call
    /// with the lock held.</summary>
    private void Store(string path, AudioClip clip, bool preloading)
    {
        long size = clip.Samples.LongLength;
        if (preloading && _cachedSamples + size > CacheBudgetSamples) return;
        while (_cachedSamples + size > CacheBudgetSamples && _lru.First is { } oldest)
            Evict(oldest.Value);
        _cache[path] = clip;
        _lru.AddLast(path);
        _cachedSamples += size;
    }

    /// <summary>Call with the lock held.</summary>
    private void Evict(string path)
    {
        if (!_cache.Remove(path, out var clip)) return;
        _cachedSamples -= clip.Samples.LongLength;
        _lru.Remove(path);
    }

    /// <summary>Mark <paramref name="path"/> most recently used. Call with the lock held.</summary>
    private void Touch(string path)
    {
        var node = _lru.Find(path);
        if (node is null || node == _lru.Last) return;
        _lru.Remove(node);
        _lru.AddLast(node);
    }

    public void ClearCache()
    {
        lock (_gate)
        {
            _cache.Clear();
            _lru.Clear();
            _inflight.Clear();
            _cachedSamples = 0;
            _generation++;
        }
        if (PrewarmInBackground) Prewarm();
    }

    /// <summary>Start decoding entries in the background, until the
    /// cache budget is full. A newer call stops an older one.</summary>
    public void Prewarm()
    {
        // Paths are resolved here: Entries is only touched on the caller's thread.
        var paths = Entries.Keys.Select(FindPath).OfType<string>().Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        int run = Interlocked.Increment(ref _prewarmRun);
        if (paths.Count == 0) return;
        _ = Task.Run(() =>
        {
            foreach (var path in paths)
            {
                if (Volatile.Read(ref _prewarmRun) != run) return;   // superseded by a newer prewarm
                Load(path, prewarm: true);
            }
        });
    }

    public List<KeyValuePair<string, string>> SortedItems() =>
        Entries.OrderBy(kv => kv.Key, StringComparer.Ordinal).ToList();

    /// <summary>Audio file names in the music folder, sorted.</summary>
    public List<string> ListFiles()
    {
        if (!Directory.Exists(MusicDir)) return new List<string>();
        return Directory.EnumerateFiles(MusicDir)
            .Where(p => SoundbitesController.AudioExtensions.Contains(Path.GetExtension(p)))
            .Select(p => Path.GetFileName(p)!)
            .OrderBy(n => n, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }
}
