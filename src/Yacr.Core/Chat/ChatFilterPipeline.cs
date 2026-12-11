using System.Text.RegularExpressions;
using Yacr.Core.InlineTags;
using Yacr.Core.Settings;
using Yacr.Core.Text;

namespace Yacr.Core.Chat;

/// <summary>Outcome of <see cref="ChatFilterPipeline.ProcessIncoming"/>.
/// <see cref="Skip"/> is null when <see cref="SpeakText"/> should be
/// spoken; otherwise a short reason ("muted", "first_time", "url",
/// "word_limit", "repetitive", "empty_body", "duplicate").</summary>
public sealed record MessageProcessResult(string? Skip, string SpeakText = "", bool AdvanceLastSpoken = false);

/// <summary>All chat-filter state plus the pipeline that decides whether
/// a message is spoken and what text the TTS engine receives (port of
/// <c>controllers/chat_filter.py</c>).</summary>
public sealed class ChatFilterPipeline
{
    private const int RecentCapacity = 20;

    /// <summary>Highest word limit (the Filters page's range).</summary>
    public const int WordLimitMax = 9999;

    /// <summary>Highest word character limit (the Filters page's range).</summary>
    public const int WordCharLimitMax = 999;

    /// <summary>Highest first-time-chatter message count (the Other page's range).</summary>
    public const int MinMessageCountMax = 9999;

    private readonly SettingsStore _settings;
    private readonly Func<double> _now;
    private readonly Queue<string> _recentSpoken = new();
    private readonly Dictionary<string, int> _messageCounts = new(StringComparer.Ordinal);
    private readonly HashSet<(string, string)> _warnedBadReplacements = new();

    public ChatFilterPipeline(SettingsStore settings, Func<double>? now = null)
    {
        _settings = settings;
        _now = now ?? (() => DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() / 1000.0);
        ReloadFromSettings();
        WarmUpTextRegexes();
    }

    private static readonly Lazy<Task> TextWarmUp = new(() => Task.Run(() =>
    {
        try
        {
            // Builds and compiles the Python-semantics regexes (PyRegex)
            // so the first chat message is not held up by it.
            Filters.UrlRegex().IsMatch("x");
            Filters.NormalizeForDedup("x");
            TextNormalizer.Normalize("Gta V 1st 1,000 gg");
            Autocorrect.Apply("teh");
        }
        catch (Exception ex)
        {
            AppLog.Warn($"Text filter warm-up failed: {ex.Message}");
        }
    }));

    /// <summary>Start (once per process) building the text regexes on a
    /// worker thread; the returned task ends when they are ready.</summary>
    public static Task WarmUpTextRegexes() => TextWarmUp.Value;

    // ---- Flags ------------------------------------------------------------

    public bool SkipUrls { get; private set; }
    public bool SkipDuplicates { get; private set; }
    public bool SkipEmoji { get; private set; }
    public bool FilterNative { get; private set; }
    public bool FilterFfz { get; private set; }
    public bool FilterBttv { get; private set; }
    public bool Filter7Tv { get; private set; }
    public bool FilterSwears { get; private set; }
    public bool FilterRepetitive { get; private set; }
    public bool NormalizeText { get; private set; }
    public bool UsePronunciation { get; private set; }
    public bool AutocorrectText { get; private set; }
    public bool InferVoiceMood { get; private set; }
    public bool VoiceCommandEnabled { get; private set; }

    // ---- Numbers ----------------------------------------------------------

    public int WordLimit { get; private set; }
    /// <summary>Words longer than this are dropped; 0 disables.</summary>
    public int WordCharLimit { get; private set; }
    /// <summary>Messages a new chatter must send before being read; 0 disables.</summary>
    public int MinMessageCount { get; private set; }

    // ---- Lists ------------------------------------------------------------

    public List<string> BlockedWords { get; private set; } = new();
    public List<(string Find, string Replace)> Replacements { get; private set; } = new();
    public List<(string Find, string Replace)> NameReplacements { get; private set; } = new();
    /// <summary>User pronunciation entries; always applied when present.</summary>
    public List<(string Word, string Spoken)> Pronunciations { get; private set; } = new();
    public Dictionary<string, CustomVoice> CustomVoices { get; private set; } = new();
    /// <summary>nick -> expiry (unix seconds) or null for forever.</summary>
    public Dictionary<string, double?> MutedUsers { get; private set; } = new();
    /// <summary>(voice id, shorthand) pairs chatters may pick; empty = any voice.</summary>
    public List<(string VoiceId, string Shorthand)> VoicePool { get; private set; } = new();

    // ---- Emote sets (filled by the emote fetch) ---------------------------

    public HashSet<string> FfzEmotes { get; private set; } = new();
    public HashSet<string> BttvEmotes { get; private set; } = new();
    public HashSet<string> SevenTvEmotes { get; private set; } = new();

    public void UpdateEmotes(HashSet<string> ffz, HashSet<string> bttv, HashSet<string> sevenTv)
    {
        FfzEmotes = ffz;
        BttvEmotes = bttv;
        SevenTvEmotes = sevenTv;
    }

    /// <summary>Re-read everything from settings and reset session state.</summary>
    public void ReloadFromSettings()
    {
        var s = _settings;
        SkipUrls = s.GetBool("chat_skip_urls", true);
        SkipDuplicates = s.GetBool("chat_skip_duplicates", true);
        SkipEmoji = s.GetBool("chat_skip_emoji", true);
        FilterNative = s.GetBool("chat_filter_native", true);
        FilterFfz = s.GetBool("chat_filter_ffz", true);
        FilterBttv = s.GetBool("chat_filter_bttv", true);
        Filter7Tv = s.GetBool("chat_filter_7tv", true);
        FilterSwears = s.GetBool("chat_filter_swears", true);
        FilterRepetitive = s.GetBool("chat_filter_repetitive", true);
        NormalizeText = s.GetBool("chat_normalize_text", false);
        UsePronunciation = s.GetBool("chat_use_pronunciation", false);
        AutocorrectText = s.GetBool("chat_autocorrect_text", false);
        InferVoiceMood = s.GetBool("chat_infer_voice_mood", false);
        VoiceCommandEnabled = s.GetBool("chat_voice_command_enabled", false);

        // Kept to the ranges the settings pages allow, so a hand-edited or
        // imported value is not used while the page shows its cap.
        WordLimit = Math.Clamp(s.GetInt("chat_word_limit", 35), 1, WordLimitMax);
        WordCharLimit = Math.Clamp(s.GetInt("chat_word_char_limit", 15), 0, WordCharLimitMax);
        MinMessageCount = Math.Clamp(s.GetInt("chat_min_message_count", 0), 0, MinMessageCountMax);

        BlockedWords = s.LoadStringList("chat_blocked_words");
        Replacements = s.LoadPairs("chat_replacements");
        NameReplacements = s.LoadPairs("chat_name_replacements");
        Pronunciations = s.LoadPairs("chat_pronunciations");
        CustomVoices = s.LoadCustomVoices();
        MutedUsers = s.LoadMutes(_now());
        VoicePool = s.LoadPairs("chat_voice_pool", requireNonEmpty: true);

        _recentSpoken.Clear();
        _messageCounts.Clear();
        _warnedBadReplacements.Clear();
    }

    // ---- Setters ----------------------------------------------------------

    private void Set(string key, bool on) => _settings.SetBool(key, on);

    public void SetSkipUrls(bool on) { SkipUrls = on; Set("chat_skip_urls", on); }
    public void SetSkipEmoji(bool on) { SkipEmoji = on; Set("chat_skip_emoji", on); }
    public void SetFilterNative(bool on) { FilterNative = on; Set("chat_filter_native", on); }
    public void SetFilterFfz(bool on) { FilterFfz = on; Set("chat_filter_ffz", on); }
    public void SetFilterBttv(bool on) { FilterBttv = on; Set("chat_filter_bttv", on); }
    public void SetFilter7Tv(bool on) { Filter7Tv = on; Set("chat_filter_7tv", on); }
    public void SetFilterSwears(bool on) { FilterSwears = on; Set("chat_filter_swears", on); }
    public void SetFilterRepetitive(bool on) { FilterRepetitive = on; Set("chat_filter_repetitive", on); }
    public void SetNormalizeText(bool on) { NormalizeText = on; Set("chat_normalize_text", on); }
    public void SetUsePronunciation(bool on) { UsePronunciation = on; Set("chat_use_pronunciation", on); }
    public void SetAutocorrectText(bool on) { AutocorrectText = on; Set("chat_autocorrect_text", on); }
    public void SetInferVoiceMood(bool on) { InferVoiceMood = on; Set("chat_infer_voice_mood", on); }
    public void SetVoiceCommandEnabled(bool on) { VoiceCommandEnabled = on; Set("chat_voice_command_enabled", on); }

    public void SetSkipDuplicates(bool on)
    {
        SkipDuplicates = on;
        Set("chat_skip_duplicates", on);
        if (!on) _recentSpoken.Clear();
    }

    public void SetWordLimit(int n)
    {
        WordLimit = Math.Clamp(n, 1, WordLimitMax);
        _settings.SetInt("chat_word_limit", WordLimit);
    }

    public void SetWordCharLimit(int n)
    {
        WordCharLimit = Math.Clamp(n, 0, WordCharLimitMax);
        _settings.SetInt("chat_word_char_limit", WordCharLimit);
    }

    public void SetMinMessageCount(int n)
    {
        MinMessageCount = Math.Clamp(n, 0, MinMessageCountMax);
        _settings.SetInt("chat_min_message_count", MinMessageCount);
    }

    public void SaveBlockedWords() => _settings.SaveStringList("chat_blocked_words", BlockedWords);

    public void SaveReplacements()
    {
        _settings.SavePairs("chat_replacements", Replacements);
        // Rules changed: allow a bad rule to be reported again.
        _warnedBadReplacements.Clear();
    }

    public void SaveNameReplacements() => _settings.SavePairs("chat_name_replacements", NameReplacements);
    public void SavePronunciations() => _settings.SavePairs("chat_pronunciations", Pronunciations);
    public void SaveCustomVoices() => _settings.SaveCustomVoices(CustomVoices);
    public void SaveVoicePool() => _settings.SavePairs("chat_voice_pool", VoicePool);

    // ---- Mutes ------------------------------------------------------------

    /// <summary>True while <paramref name="nick"/> has an active mute.
    /// An expired entry is removed as a side effect.</summary>
    public bool IsMuted(string nick)
    {
        string key = nick.ToLowerInvariant();
        if (!MutedUsers.TryGetValue(key, out var expiry)) return false;
        if (expiry is null || _now() < expiry) return true;
        MutedUsers.Remove(key);
        _settings.SaveMutes(MutedUsers);
        return false;
    }

    /// <summary>Mute for <paramref name="durationSeconds"/>; null = forever.</summary>
    public void Mute(string nick, int? durationSeconds)
    {
        string key = nick.Trim().ToLowerInvariant();
        if (key.Length == 0) return;
        MutedUsers[key] = durationSeconds is { } d ? _now() + Math.Max(1, d) : null;
        _settings.SaveMutes(MutedUsers);
    }

    public void Unmute(string nick)
    {
        MutedUsers.Remove(nick.Trim().ToLowerInvariant());
        _settings.SaveMutes(MutedUsers);
    }

    /// <summary>Drop every expired mute (used by the Mute settings page).</summary>
    public void PruneExpiredMutes()
    {
        double now = _now();
        var expired = MutedUsers.Where(kv => kv.Value is { } e && e <= now).Select(kv => kv.Key).ToList();
        if (expired.Count == 0) return;
        foreach (var nick in expired) MutedUsers.Remove(nick);
        _settings.SaveMutes(MutedUsers);
    }

    // ---- Names ------------------------------------------------------------

    /// <summary>The name TTS says for <paramref name="nick"/>: a user
    /// replacement if one matches, then optional text normalization. A
    /// YouTube "@handle" is said without the "@".</summary>
    public string ResolveSpokenName(string nick)
    {
        string resolved = nick.TrimStart('@');
        foreach (var (original, replacement) in NameReplacements)
        {
            if (string.Equals(original.ToLowerInvariant(), nick.ToLowerInvariant(), StringComparison.Ordinal))
            {
                resolved = replacement;
                break;
            }
        }
        return NormalizeText ? TextNormalizer.Normalize(resolved) : resolved;
    }

    // ---- Pre-filters ------------------------------------------------------

    /// <summary>Returns a skip reason, or null to continue.</summary>
    public string? CheckPreFilters(string nick, string text)
    {
        if (IsMuted(nick)) return "muted";

        if (MinMessageCount > 0)
        {
            string key = nick.ToLowerInvariant();
            int count = _messageCounts.GetValueOrDefault(key) + 1;
            _messageCounts[key] = count;
            if (count < MinMessageCount) return "first_time";
        }

        if (SkipUrls && Filters.UrlRegex().IsMatch(text)) return "url";
        // Inline tags do not count toward the word limit.
        if (PyText.Split(TagSyntax.StripTags(text)).Length > WordLimit) return "word_limit";
        if (FilterRepetitive && Filters.HasRepetitiveWords(text)) return "repetitive";
        return null;
    }

    // ---- Duplicates -------------------------------------------------------

    public bool CheckDuplicate(string speakBody)
    {
        if (!SkipDuplicates || string.IsNullOrEmpty(speakBody)) return false;
        string normalized = Filters.NormalizeForDedup(speakBody);
        return normalized.Length > 0 && _recentSpoken.Contains(normalized);
    }

    public void RecordSpoken(string speakBody)
    {
        if (!SkipDuplicates || string.IsNullOrEmpty(speakBody)) return;
        string normalized = Filters.NormalizeForDedup(speakBody);
        if (normalized.Length == 0) return;
        _recentSpoken.Enqueue(normalized);
        while (_recentSpoken.Count > RecentCapacity) _recentSpoken.Dequeue();
    }

    // ---- Full pipeline ----------------------------------------------------

    /// <summary>Decide what happens to one chat message. The caller logs
    /// the raw text, enqueues <see cref="MessageProcessResult.SpeakText"/>
    /// and, on success, remembers <paramref name="nick"/> as the last speaker.</summary>
    public MessageProcessResult ProcessIncoming(string nick, string text, bool isAction, string emotesTag,
        string? lastSpokenNick, bool introJustFired = false)
    {
        if (CheckPreFilters(nick, text) is { } reason) return new MessageProcessResult(reason);

        string speakBody = BuildSpeechBody(text, emotesTag);
        if (speakBody.Length == 0) return new MessageProcessResult("empty_body");

        if (CheckDuplicate(speakBody)) return new MessageProcessResult("duplicate");

        // Sticky speaker: compare on the original nick.
        bool sameSpeaker = nick == lastSpokenNick;
        string spokenNick = ResolveSpokenName(nick);
        string speakText;
        if (isAction)
            speakText = sameSpeaker || introJustFired ? speakBody : $"{spokenNick} {speakBody}";
        else if (sameSpeaker)
            speakText = speakBody;
        else if (introJustFired)
            speakText = $"says {speakBody}";
        else
            speakText = $"{spokenNick} says {speakBody}";

        RecordSpoken(speakBody);
        return new MessageProcessResult(null, speakText, AdvanceLastSpoken: true);
    }

    /// <summary>Apply every word-level filter and return the text for TTS
    /// (possibly empty).</summary>
    public string BuildSpeechBody(string text, string emotesTag)
    {
        string body = text;

        // 1) Native emote ranges: positions refer to the original message.
        if (FilterNative && !string.IsNullOrEmpty(emotesTag))
            body = Filters.StripNativeEmoteRanges(body, emotesTag);

        // 2) Emoji.
        if (SkipEmoji) body = Filters.StripEmoji(body);

        // 3) Word loop: third-party emotes, blocked words, swears, length cap.
        // Entries are trimmed like the message words are ("wtf!" blocks
        // "wtf"); one that is all punctuation (":)") matches the raw word.
        // An entry with spaces is a phrase: removed as a whole, before the
        // message is split into words.
        var blockedLower = new HashSet<string>(StringComparer.Ordinal);
        foreach (var w in BlockedWords)
        {
            string lower = w.Trim().ToLowerInvariant();
            if (lower.Any(char.IsWhiteSpace))
            {
                body = BlockedPhraseRegex(lower).Replace(body, " ");
                continue;
            }
            string trimmed = lower.Trim(Filters.EmotePunctChars);
            if (trimmed.Length > 0) blockedLower.Add(trimmed);
            else if (lower.Length > 0) blockedLower.Add(lower);
        }
        if (FilterSwears) blockedLower.UnionWith(Filters.Swears);
        bool applyEmoteFilter = FilterFfz || FilterBttv || Filter7Tv;
        bool charLimitOn = WordCharLimit > 0;
        if (applyEmoteFilter || blockedLower.Count > 0 || charLimitOn)
        {
            // Tags (which may contain spaces) ride through as placeholders.
            var stashed = new List<string>();
            string stashedBody = TagSyntax.Stash(body, stashed);
            var kept = new List<string>();
            foreach (var word in PyText.Split(stashedBody))
            {
                string cleaned = word.Trim(Filters.EmotePunctChars);
                // Some emote codes are punctuation themselves ("D:", ":tf:",
                // "(ditto)"): try the word as typed as well as trimmed.
                bool IsIn(HashSet<string> codes) => codes.Contains(cleaned) || codes.Contains(word);
                bool isEmote = applyEmoteFilter && (
                    (FilterFfz && IsIn(FfzEmotes))
                    || (FilterBttv && IsIn(BttvEmotes))
                    || (Filter7Tv && IsIn(SevenTvEmotes)));
                bool isBlocked = blockedLower.Contains((cleaned.Length > 0 ? cleaned : word).ToLowerInvariant());
                bool isTag = cleaned.Contains(TagSyntax.Placeholder);
                bool isTooLong = charLimitOn && !isTag && PyText.Length(cleaned) > WordCharLimit;
                if (!isEmote && !isBlocked && !isTooLong) kept.Add(word);
            }
            body = TagSyntax.Restore(string.Join(" ", kept), stashed);
        }

        // 4) User word replacements (whole word, case-insensitive).
        if (Replacements.Count > 0) body = TagSyntax.ApplyWithTagsPreserved(body, ApplyUserReplacements);

        // 5) Autocorrect, 6) normalization, 7) pronunciation.
        if (AutocorrectText) body = TagSyntax.ApplyWithTagsPreserved(body, Autocorrect.Apply);
        if (NormalizeText) body = TagSyntax.ApplyWithTagsPreserved(body, TextNormalizer.Normalize);
        if (UsePronunciation || Pronunciations.Count > 0)
        {
            body = TagSyntax.ApplyWithTagsPreserved(body,
                b => Pronunciation.Apply(b, Pronunciations, includeBuiltins: UsePronunciation));
        }

        return body.Trim();
    }

    /// <summary>A blocked phrase as a whole-word, case-insensitive match;
    /// any run of spaces in the message matches a space in the phrase.</summary>
    private static Regex BlockedPhraseRegex(string phrase)
    {
        var words = phrase.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).Select(Regex.Escape);
        return new Regex(@"(?<!\w)" + string.Join(@"\s+", words) + @"(?!\w)",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    }

    private string ApplyUserReplacements(string body)
    {
        foreach (var (find, replace) in Replacements)
        {
            if (find.Length == 0) continue;
            if (!PythonTemplate.TryParse(replace, out var template, out var error))
            {
                // Report a bad rule once, not on every chat line.
                if (_warnedBadReplacements.Add((find, replace)))
                    AppLog.Warn($"Skipping invalid replacement '{find}' -> '{replace}': {error}");
                continue;
            }
            // Not \b: it needs a letter at the rule's edge, so "<3" or
            // "c++" would never match.
            var pattern = new Regex(@"(?<!\w)" + Regex.Escape(find) + @"(?!\w)",
                RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
            body = pattern.Replace(body, m => template!.Expand(m.Value));
        }
        return body;
    }

    // ---- Voice mood -------------------------------------------------------

    /// <summary>An implicit tag prefix for shouty or whispery messages,
    /// or "" when the toggle is off, the chatter typed their own tag, or
    /// nothing matches. The prefix ends with a space.</summary>
    public string InferMoodTag(string text)
    {
        if (!InferVoiceMood || string.IsNullOrEmpty(text)) return "";
        if (TagSyntax.TagRegex().IsMatch(text)) return "";
        if (PyText.Count(text, "...") >= 2) return "*whisper,slow* ";

        var words = PyText.Split(text);
        var multiChar = words.Where(w => PyText.Length(w) > 1).ToList();
        if (words.Length >= 4 && multiChar.Count > 0)
        {
            int upper = multiChar.Count(PyText.IsUpper);
            if ((double)upper / multiChar.Count >= 0.8) return "*megaphone,fast* ";
        }
        return "";
    }

    // ---- Voice pool -------------------------------------------------------

    /// <summary>Voice id for a chatter-typed shorthand: exact match first,
    /// then substring. Null when the pool is empty or nothing matches.</summary>
    public string? FindPoolVoiceId(string? name)
    {
        if (VoicePool.Count == 0 || string.IsNullOrEmpty(name)) return null;
        string q = name.Trim().ToLowerInvariant();
        if (q.Length == 0) return null;
        foreach (var (voiceId, shorthand) in VoicePool)
        {
            if (shorthand.ToLowerInvariant() == q) return voiceId;
        }
        foreach (var (voiceId, shorthand) in VoicePool)
        {
            if (shorthand.ToLowerInvariant().Contains(q)) return voiceId;
        }
        return null;
    }
}
