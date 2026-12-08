using Yacr.Core.Settings;

namespace Yacr.Core.Chat;

/// <summary>An announcement for one chatter: a soundbite name, or a TTS
/// template such as "{nick} has entered the chat".</summary>
public sealed record IntroStinger(string Nick, string Kind, string Content);

/// <summary>Per-chatter "first message of the session" announcements.
/// Who has been announced is remembered only until the app closes.</summary>
public sealed class IntroStingersController
{
    public const string KindSoundbite = "soundbite";
    public const string KindTts = "tts";

    private readonly SettingsStore _settings;
    private readonly HashSet<string> _seen = new(StringComparer.Ordinal);

    public IntroStingersController(SettingsStore settings)
    {
        _settings = settings;
        Entries = new List<IntroStinger>();
        ReloadFromSettings();
    }

    public bool Enabled { get; private set; }
    public List<IntroStinger> Entries { get; private set; }

    public void ReloadFromSettings()
    {
        Enabled = _settings.GetBool("chat_intro_stingers_enabled", false);
        Entries = _settings.LoadIntroStingers();
        _seen.Clear();
    }

    public void SetEnabled(bool on)
    {
        Enabled = on;
        _settings.SetBool("chat_intro_stingers_enabled", on);
        if (!on) _seen.Clear();      // re-enabling starts everyone fresh
    }

    public void Save() => _settings.SaveIntroStingers(Entries);

    public IntroStinger? FindForNick(string? nick)
    {
        string needle = (nick ?? "").Trim().ToLowerInvariant();
        if (needle.Length == 0) return null;
        return Entries.FirstOrDefault(e => e.Nick.ToLowerInvariant() == needle);
    }

    public bool IsSeen(string? nick) =>
        !string.IsNullOrEmpty(nick) && _seen.Contains(nick.Trim().ToLowerInvariant());

    public void MarkSeen(string? nick)
    {
        if (!string.IsNullOrEmpty(nick)) _seen.Add(nick.Trim().ToLowerInvariant());
    }

    /// <summary>Fill <c>{nick}</c> (as typed), <c>{Nick}</c> (first
    /// letter capital, rest lower) and <c>{NICK}</c> (upper case).</summary>
    public static string FormatTtsTemplate(string? template, string nick)
    {
        if (string.IsNullOrEmpty(template)) return "";
        nick = nick.TrimStart('@');                   // a YouTube "@handle" is said without the "@"
        string capitalized = nick.Length == 0
            ? nick
            : char.ToUpperInvariant(nick[0]) + nick[1..].ToLowerInvariant();
        return template
            .Replace("{nick}", nick)
            .Replace("{Nick}", capitalized)
            .Replace("{NICK}", nick.ToUpperInvariant());
    }

    /// <summary>Add an entry; false for a bad kind, blank fields or a
    /// nick that already has a stinger.</summary>
    public bool Add(string nick, string kind, string content)
    {
        if ((kind != KindSoundbite && kind != KindTts) || string.IsNullOrEmpty(nick) || string.IsNullOrEmpty(content))
            return false;
        string trimmed = nick.Trim();
        if (Entries.Any(e => e.Nick.ToLowerInvariant() == trimmed.ToLowerInvariant())) return false;
        Entries.Add(new IntroStinger(trimmed, kind, content));
        Save();
        return true;
    }

    public void RemoveAt(int index)
    {
        if (index < 0 || index >= Entries.Count) return;
        Entries.RemoveAt(index);
        Save();
    }
}
