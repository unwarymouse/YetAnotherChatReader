using System.Diagnostics;
using Yacr.Core.Chat;
using Yacr.Core.InlineTags;
using Yacr.Core.Settings;
using Yacr.Core.Text;

namespace Yacr.Core.Soundbites;

/// <summary>A chatter-typed name mapped to an audio file. Several
/// entries may share a name, forming a pool picked by weight.</summary>
public sealed record SoundbiteEntry(string Name, string FileName, int Weight = 1);

/// <summary>The soundbite registry, aliases, per-user cooldown and the
/// streamer-set limits for inline tags.</summary>
public sealed class SoundbitesController
{
    public static readonly IReadOnlySet<string> AudioExtensions =
        new HashSet<string>(StringComparer.OrdinalIgnoreCase)
            { ".wav", ".flac", ".ogg", ".mp3", ".opus", ".aiff", ".aif" };

    /// <summary>Highest pause and wait caps, in seconds.</summary>
    public const int LimitMaxSeconds = 30;

    /// <summary>Highest <c>*volume:N*</c> cap, in percent.</summary>
    public const int VolumeCeilingPct = 300;

    /// <summary>Highest <c>*mvolume:N*</c> cap, in percent.</summary>
    public const int MvolumeCeilingPct = 200;

    /// <summary>Longest per-user cooldown, in seconds (the Soundbite Control page's range).</summary>
    public const int CooldownMaxSeconds = 3600;

    private readonly SettingsStore _settings;
    private readonly Func<double> _clock;
    private readonly Random _random;
    private readonly Dictionary<string, double> _lastTrigger = new(StringComparer.Ordinal);

    /// <param name="clock">Monotonic seconds; injectable for tests.</param>
    public SoundbitesController(SettingsStore settings, string soundbitesDir, Func<double>? clock = null,
        Random? random = null)
    {
        _settings = settings;
        SoundbitesDir = soundbitesDir;
        _clock = clock ?? (() => Stopwatch.GetTimestamp() / (double)Stopwatch.Frequency);
        _random = random ?? Random.Shared;
        ReloadFromSettings();
    }

    public string SoundbitesDir { get; }

    /// <summary>Master switch for soundbites and inline tags.</summary>
    public bool Enabled { get; private set; }
    /// <summary>Seconds between inline actions per chatter; 0 = off.</summary>
    public int PerUserCooldown { get; private set; }
    public int PauseMaxSeconds { get; private set; }
    public int WaitMaxSeconds { get; private set; }
    public int VolumeMaxPct { get; private set; }
    public int MvolumeMaxPct { get; private set; }
    public int MaxTagsPerMessage { get; private set; }

    public List<SoundbiteEntry> Entries { get; private set; } = new();
    public List<(string Alias, string Target)> Aliases { get; private set; } = new();

    public void ReloadFromSettings()
    {
        var s = _settings;
        Enabled = s.GetBool("chat_soundbites_enabled", false);
        Entries = s.LoadSoundbites();
        Aliases = s.LoadPairs("chat_soundbite_aliases", requireNonEmpty: true);
        // Kept to the ranges the settings pages allow (a hand-edited or
        // imported file must not lift the documented ceilings).
        PerUserCooldown = Math.Clamp(s.GetInt("chat_soundbite_cooldown", 0), 0, CooldownMaxSeconds);
        PauseMaxSeconds = Math.Clamp(s.GetInt("chat_soundbite_pause_max", Directives.DefaultPauseMaxSeconds), 1, LimitMaxSeconds);
        WaitMaxSeconds = Math.Clamp(s.GetInt("chat_soundbite_wait_max", Directives.DefaultWaitMaxSeconds), 1, LimitMaxSeconds);
        VolumeMaxPct = Math.Clamp(s.GetInt("chat_soundbite_volume_max_pct", Directives.DefaultVolumeMaxPct), 1, VolumeCeilingPct);
        MvolumeMaxPct = Math.Clamp(s.GetInt("chat_soundbite_mvolume_max_pct", Directives.DefaultMvolumeMaxPct), 1, MvolumeCeilingPct);
        MaxTagsPerMessage = Math.Clamp(s.GetInt("chat_soundbite_max_tags", TagParser.DefaultMaxTagsPerMessage), 1, TagParser.MaxTagsPerMessage);
        _lastTrigger.Clear();
    }

    public void SetEnabled(bool on)
    {
        Enabled = on;
        _settings.SetBool("chat_soundbites_enabled", on);
        if (!on) _lastTrigger.Clear();
    }

    public void SetPerUserCooldown(int seconds)
    {
        PerUserCooldown = Math.Clamp(seconds, 0, CooldownMaxSeconds);
        _settings.SetInt("chat_soundbite_cooldown", PerUserCooldown);
    }

    public void SetPauseMaxSeconds(int seconds)
    {
        PauseMaxSeconds = Math.Clamp(seconds, 1, LimitMaxSeconds);
        _settings.SetInt("chat_soundbite_pause_max", PauseMaxSeconds);
    }

    public void SetWaitMaxSeconds(int seconds)
    {
        WaitMaxSeconds = Math.Clamp(seconds, 1, LimitMaxSeconds);
        _settings.SetInt("chat_soundbite_wait_max", WaitMaxSeconds);
    }

    public void SetVolumeMaxPct(int pct)
    {
        VolumeMaxPct = Math.Clamp(pct, 1, VolumeCeilingPct);
        _settings.SetInt("chat_soundbite_volume_max_pct", VolumeMaxPct);
    }

    public void SetMvolumeMaxPct(int pct)
    {
        MvolumeMaxPct = Math.Clamp(pct, 1, MvolumeCeilingPct);
        _settings.SetInt("chat_soundbite_mvolume_max_pct", MvolumeMaxPct);
    }

    public void SetMaxTagsPerMessage(int count)
    {
        MaxTagsPerMessage = Math.Clamp(count, 1, TagParser.MaxTagsPerMessage);
        _settings.SetInt("chat_soundbite_max_tags", MaxTagsPerMessage);
    }

    public void Save() => _settings.SaveSoundbites(Entries);

    public void SaveAliases() => _settings.SavePairs("chat_soundbite_aliases", Aliases);

    // ---- Cooldown ---------------------------------------------------------

    private static string Key(string nick) => nick.PyStrip().ToLowerInvariant();

    /// <summary>Whether <paramref name="nick"/> must wait, and for how long.</summary>
    public (bool Blocked, double Remaining) IsOnCooldown(string nick)
    {
        if (PerUserCooldown <= 0 || string.IsNullOrEmpty(nick)) return (false, 0.0);
        if (!_lastTrigger.TryGetValue(Key(nick), out double last)) return (false, 0.0);
        double remaining = PerUserCooldown - (_clock() - last);
        if (remaining <= 0)
        {
            _lastTrigger.Remove(Key(nick));
            return (false, 0.0);
        }
        return (true, remaining);
    }

    public void MarkTriggered(string nick)
    {
        if (PerUserCooldown <= 0 || string.IsNullOrEmpty(nick)) return;
        _lastTrigger[Key(nick)] = _clock();
    }

    public void ClearCooldownFor(string nick)
    {
        if (string.IsNullOrEmpty(nick)) return;
        _lastTrigger.Remove(Key(nick));
    }

    // ---- Lookup -----------------------------------------------------------

    /// <summary>Follow an alias (one hop) to the soundbite name it points
    /// at. A soundbite of the same name wins over an alias.</summary>
    public string ResolveName(string name)
    {
        if (string.IsNullOrEmpty(name)) return name;
        string needle = name.PyStrip().ToLowerInvariant();
        if (Entries.Any(e => e.Name.ToLowerInvariant() == needle)) return name;
        foreach (var (alias, target) in Aliases)
        {
            if (alias.ToLowerInvariant() == needle) return target;
        }
        return name;
    }

    /// <summary>Full path of a file for <paramref name="name"/>, chosen by
    /// weight among the entries whose file exists; null when none does.</summary>
    public string? FindPath(string name)
    {
        if (string.IsNullOrEmpty(name)) return null;
        string needle = ResolveName(name).PyStrip().ToLowerInvariant();
        if (needle.Length == 0) return null;

        var pool = new List<(string Path, int Weight)>();
        foreach (var entry in Entries)
        {
            if (entry.Name.ToLowerInvariant() != needle) continue;
            string path = Path.Combine(SoundbitesDir, entry.FileName);
            if (File.Exists(path)) pool.Add((path, Math.Max(1, entry.Weight)));
        }
        if (pool.Count == 0) return null;

        double pick = _random.NextDouble() * pool.Sum(p => (double)p.Weight);
        foreach (var (path, weight) in pool)
        {
            pick -= weight;
            if (pick < 0) return path;
        }
        return pool[^1].Path;
    }

    /// <summary>Distinct soundbite names (first spelling wins), sorted.</summary>
    public List<string> UniqueNames()
    {
        var seen = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var entry in Entries) seen.TryAdd(entry.Name.ToLowerInvariant(), entry.Name);
        return seen.Values.OrderBy(n => n.ToLowerInvariant(), StringComparer.Ordinal).ToList();
    }

    /// <summary>Audio file names in the soundbites folder, sorted.</summary>
    public List<string> ListFiles()
    {
        if (!Directory.Exists(SoundbitesDir)) return new List<string>();
        return Directory.EnumerateFiles(SoundbitesDir)
            .Where(p => AudioExtensions.Contains(Path.GetExtension(p)))
            .Select(p => Path.GetFileName(p)!)
            .OrderBy(n => n, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }
}
