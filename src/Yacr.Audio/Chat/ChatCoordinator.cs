using Yacr.Audio.Playback;
using Yacr.Core.Chat;
using Yacr.Core.InlineTags;
using Yacr.Core.Settings;
using Yacr.Core.Text;
using Yacr.Core.Twitch;
using Yacr.Core.Voices;

namespace Yacr.Audio.Chat;

/// <summary>What happens to an incoming chat message: it is logged
/// verbatim, run through the filter pipeline and, when it survives,
/// queued for speech. Holds no UI types; the UI subscribes to the events
/// and calls <see cref="HandleMessage"/> on its own thread.</summary>
public sealed class ChatCoordinator
{
    private readonly SettingsStore _settings;
    private readonly ChatFilterPipeline _filter;
    private readonly TwitchChatController _twitch;
    private readonly ChatSpeaker _speaker;
    private readonly SpeakWorker _worker;
    private readonly IntroStingersController? _stingers;
    private readonly ChatCommandHandler? _commands;

    public ChatCoordinator(SettingsStore settings, ChatFilterPipeline filter, TwitchChatController twitch,
        ChatSpeaker speaker, SpeakWorker worker, IntroStingersController? stingers = null,
        ChatCommandHandler? commands = null)
    {
        _stingers = stingers;
        _commands = commands;
        _settings = settings;
        _filter = filter;
        _twitch = twitch;
        _speaker = speaker;
        _worker = worker;
        LoadSwitches();
        _worker.ItemDone += OnItemDone;
        _worker.ItemDropped += OnItemDropped;
    }

    private void LoadSwitches()
    {
        ChatSpeakEnabled = _settings.GetBool("twitch_speak", true);
        ShareNamesAcrossPlatforms = _settings.GetBool(ShareNamesKey, false);
        SkipDeletedMessages = _settings.GetBool(SkipDeletedKey, true);
        SpeechDelaySeconds = Math.Clamp(_settings.GetInt(SpeechDelayKey, 0), 0, MaxSpeechDelaySeconds);
    }

    /// <summary>The "Enable TTS for chat" switch.</summary>
    public bool ChatSpeakEnabled { get; private set; }

    public string EmoteStatus { get; private set; } = "Not loaded yet.";

    /// <summary>A formatted line for the chat log (always the raw text).</summary>
    public event Action<string>? LogLine;

    public event Action<string>? EmoteStatusChanged;

    public void SetChatSpeakEnabled(bool on)
    {
        ChatSpeakEnabled = on;
        _settings.SetBool("twitch_speak", on);
        // Turning chat speech off means silence now, not after the backlog.
        if (!on) StopAllSpeech();
    }

    /// <summary>Cancel everything queued. What was cut may have included
    /// the sticky speaker's name, so their next message names them again.</summary>
    private void StopAllSpeech()
    {
        _worker.CancelAll();
        _twitch.LastSpokenNick = null;
    }

    public const string ShareNamesKey = "share_names_across_platforms";

    /// <summary>A YouTube chatter whose handle matches a Twitch name is
    /// the same chatter (one voice, mute, stinger...). Off: YouTube
    /// chatters are "@handle", kept apart from Twitch names.</summary>
    public bool ShareNamesAcrossPlatforms { get; private set; }

    public void SetShareNamesAcrossPlatforms(bool on)
    {
        ShareNamesAcrossPlatforms = on;
        _settings.SetBool(ShareNamesKey, on);
    }

    public const string SkipDeletedKey = "skip_deleted_messages";
    public const string SpeechDelayKey = "chat_speech_delay";
    public const int MaxSpeechDelaySeconds = 60;

    /// <summary>A message a moderator deletes (or whose author is timed
    /// out or banned) is not read, or stops being read.</summary>
    public bool SkipDeletedMessages { get; private set; }

    public void SetSkipDeletedMessages(bool on)
    {
        SkipDeletedMessages = on;
        _settings.SetBool(SkipDeletedKey, on);
    }

    /// <summary>Seconds a message waits before it is acted on (spoken,
    /// commands run), giving moderators time to delete it. 0 = at once.</summary>
    public int SpeechDelaySeconds { get; private set; }

    public void SetSpeechDelaySeconds(int seconds)
    {
        SpeechDelaySeconds = Math.Clamp(seconds, 0, MaxSpeechDelaySeconds);
        _settings.SetInt(SpeechDelayKey, SpeechDelaySeconds);
        ReleaseDue();
    }

    /// <summary>Settings key of a platform's "read aloud" switch.</summary>
    public static string ReadAloudKey(string sourceTag) =>
        (sourceTag == ChatLog.YouTubeTag ? "youtube" : "twitch") + "_read_aloud";

    /// <summary>Whether a platform's chat is read aloud. Off: its messages
    /// are still logged and its commands still work.</summary>
    public bool IsReadAloud(string sourceTag) => _settings.GetBool(ReadAloudKey(sourceTag), true);

    public void SetReadAloud(string sourceTag, bool on)
    {
        _settings.SetBool(ReadAloudKey(sourceTag), on);
        // Off means quiet now, not after what is already queued.
        if (!on) CancelSpoken(entry => entry.Source == sourceTag);
    }

    /// <summary>Re-read the chat switches after a settings import.</summary>
    public void ReloadFromSettings()
    {
        LoadSwitches();
        if (!ChatSpeakEnabled) StopAllSpeech();
        ReleaseDue();
    }

    /// <param name="sourceTag">Shown in the chat log: "" for Twitch,
    /// <see cref="ChatLog.YouTubeTag"/> for YouTube. Every source shares
    /// the filters, voices and commands. A chatter is known by name: a
    /// YouTube chatter is "@handle" unless <see cref="ShareNamesAcrossPlatforms"/>
    /// is on, in which case they are the Twitch chatter of the same name.</param>
    public void HandleMessage(IrcChatMessage message, string sourceTag = "")
    {
        message = message with { Nick = ChatterName(message.Nick, sourceTag) };

        LogLine?.Invoke(ChatLog.FormatLine(DateTime.Now, message.Nick, message.Text, message.IsAction, sourceTag));

        if (SpeechDelaySeconds > 0)
        {
            _held.Add(new HeldMessage(message, sourceTag, Clock() + TimeSpan.FromSeconds(SpeechDelaySeconds)));
            return;
        }
        Act(message, sourceTag);
    }

    /// <summary>The name a chatter is known by: a YouTube chatter is
    /// "@handle" unless names are shared across platforms.</summary>
    private string ChatterName(string nick, string sourceTag) =>
        sourceTag == ChatLog.YouTubeTag && !ShareNamesAcrossPlatforms && !nick.StartsWith('@') ? "@" + nick : nick;

    /// <summary>Clock for the speech delay (tests replace it).</summary>
    public Func<DateTime> Clock { get; set; } = () => DateTime.UtcNow;

    /// <summary>Act on the delayed messages whose wait is over. The UI
    /// calls this a few times a second.</summary>
    public void ReleaseDue()
    {
        var now = Clock();
        while (_held.Count > 0 && (SpeechDelaySeconds == 0 || _held[0].Due <= now))
        {
            var held = _held[0];
            _held.RemoveAt(0);
            Act(held.Message, held.Source);
        }
    }

    /// <summary>Messages waiting out the speech delay, oldest first.</summary>
    private readonly List<HeldMessage> _held = new();

    private sealed record HeldMessage(IrcChatMessage Message, string Source, DateTime Due);

    /// <summary>A message that queued speech, with the queue items not yet
    /// finished, so a moderator's deletion can stop them.</summary>
    private sealed record SpokenMessage(string Id, string Nick, string Source, HashSet<int> Pending);

    private const int MaxTracked = 200;
    private readonly object _spokenGate = new();
    private readonly LinkedList<SpokenMessage> _spoken = new();

    private void OnItemDone(int seq)
    {
        lock (_spokenGate)
        {
            if (seq >= _actingFromSeq) _doneWhileActing.Add(seq);
            for (var node = _spoken.First; node != null;)
            {
                var next = node.Next;
                if (node.Value.Pending.Remove(seq) && node.Value.Pending.Count == 0) _spoken.Remove(node);
                node = next;
            }
        }
    }

    /// <summary>A full queue dropped an item. If it was the sticky
    /// speaker's, their name may never be heard: their next message must
    /// name them again (as when their message is cancelled).</summary>
    private void OnItemDropped(int seq)
    {
        bool stickyDropped = false;
        lock (_spokenGate)
        {
            if (seq >= _actingFromSeq)
            {
                _droppedWhileActing = true;     // settled when Act finishes
                return;
            }
            foreach (var spoken in _spoken)
            {
                if (spoken.Pending.Contains(seq) && spoken.Source == _lastSpokenSource
                    && spoken.Nick == _twitch.LastSpokenNick)
                    stickyDropped = true;
            }
        }
        if (stickyDropped) _twitch.LastSpokenNick = null;
    }

    /// <summary>Cancel the queued speech of the matching messages. Returns
    /// how many messages were stopped.</summary>
    private int CancelSpoken(Func<SpokenMessage, bool> match)
    {
        var seqs = new List<int>();
        int count = 0;
        bool stickyStopped = false;
        lock (_spokenGate)
        {
            for (var node = _spoken.First; node != null;)
            {
                var next = node.Next;
                if (match(node.Value))
                {
                    seqs.AddRange(node.Value.Pending);
                    _spoken.Remove(node);
                    count++;
                    if (node.Value.Source == _lastSpokenSource && node.Value.Nick == _twitch.LastSpokenNick)
                        stickyStopped = true;
                }
                node = next;
            }
        }
        if (seqs.Count > 0) _worker.CancelItems(seqs);
        // The sticky speaker's name may never have been heard: their next
        // message must name them again.
        if (stickyStopped) _twitch.LastSpokenNick = null;
        return count;
    }

    /// <summary>A moderator removed messages on <paramref name="sourceTag"/>'s
    /// platform: note it in the log and, when <see cref="SkipDeletedMessages"/>
    /// is on, drop the matching messages that are waiting or being read.</summary>
    public void HandleModeration(ChatModeration moderation, string sourceTag = "")
    {
        string tag = sourceTag.Length == 0 ? "" : $"[{sourceTag}] ";
        string nick = moderation.Kind == ChatModerationKind.ClearUser
            ? ChatterName(moderation.Target, sourceTag)
            : "";

        bool Matches(string id, string messageNick, string source) =>
            source == sourceTag && moderation.Kind switch
            {
                ChatModerationKind.DeleteMessage => id.Length > 0 && id == moderation.Target,
                ChatModerationKind.ClearUser => string.Equals(messageNick, nick, StringComparison.OrdinalIgnoreCase),
                _ => true,
            };

        int stopped = 0;
        if (SkipDeletedMessages)
        {
            stopped += _held.RemoveAll(h => Matches(h.Message.Id, h.Message.Nick, h.Source));
            stopped += CancelSpoken(s => Matches(s.Id, s.Nick, s.Source));
        }

        string what = moderation.Kind switch
        {
            ChatModerationKind.DeleteMessage => "a message was deleted by a moderator",
            ChatModerationKind.ClearUser => $"{nick}'s messages were removed by a moderator",
            _ => "the chat was cleared by a moderator",
        };
        string skipped = stopped == 0 ? "" : stopped == 1 ? " (not read)" : $" ({stopped} messages not read)";
        LogLine?.Invoke($"--- {tag}{what}{skipped} ---");
    }

    /// <summary>A chatter was just muted: drop what they have waiting or
    /// being read. Returns how many messages were stopped.</summary>
    public int StopChatter(string nick)
    {
        nick = nick.Trim();
        if (nick.Length == 0) return 0;
        bool Matches(string messageNick) => string.Equals(messageNick, nick, StringComparison.OrdinalIgnoreCase);
        return _held.RemoveAll(h => Matches(h.Message.Nick)) + CancelSpoken(s => Matches(s.Nick));
    }

    /// <summary>Stinger, commands and speech for one message.</summary>
    private void Act(IrcChatMessage message, string sourceTag)
    {
        int firstSeq;
        lock (_spokenGate)
        {
            firstSeq = _worker.NextSeq;
            _actingFromSeq = firstSeq;
            _droppedWhileActing = false;
        }
        try
        {
            ActCore(message, sourceTag);
        }
        finally
        {
            int endSeq = _worker.NextSeq;
            bool dropped;
            lock (_spokenGate)
            {
                dropped = _droppedWhileActing;
                _droppedWhileActing = false;
                // Items can finish on the worker before this message is
                // tracked; those are not pending any more.
                var pending = Enumerable.Range(firstSeq, endSeq - firstSeq).ToHashSet();
                pending.ExceptWith(_doneWhileActing);
                _doneWhileActing.Clear();
                _actingFromSeq = int.MaxValue;
                if (pending.Count > 0)
                {
                    _spoken.AddLast(new SpokenMessage(message.Id, message.Nick, sourceTag, pending));
                    while (_spoken.Count > MaxTracked) _spoken.RemoveFirst();
                }
            }
            // A full queue dropped part of this message: if it just made
            // its chatter the sticky speaker, their name may not be heard.
            if (dropped && _lastSpokenSource == sourceTag && _twitch.LastSpokenNick == message.Nick)
                _twitch.LastSpokenNick = null;
        }
    }

    /// <summary>While <see cref="Act"/> runs: the first sequence number it
    /// may queue, those of its items that already finished, and whether a
    /// full queue dropped one of them.</summary>
    private int _actingFromSeq = int.MaxValue;
    private readonly HashSet<int> _doneWhileActing = new();
    private bool _droppedWhileActing;

    private void ActCore(IrcChatMessage message, string sourceTag)
    {
        bool readAloud = IsReadAloud(sourceTag);

        // The stinger is "X has entered the chat": it comes before whatever
        // they said, and before commands, even when chat TTS is off (but
        // not when their platform is not being read).
        string? stingerKind = readAloud ? MaybeFireIntroStinger(message.Nick) : null;
        bool introJustFiredWithTts = stingerKind == IntroStingersController.KindTts;

        // A muted chatter is silent in every way: no soundbite commands,
        // no !setvoice.
        if (_filter.IsMuted(message.Nick)) return;

        // Commands work whether or not chat TTS is on, and are never spoken.
        if (_commands?.Handle(message.Nick, message.Text) == true) return;

        if (!ChatSpeakEnabled || !readAloud) return;

        // The same name on another platform is a different person, so it
        // does not continue the sticky speaker's run.
        string? lastSpoken = _lastSpokenSource == sourceTag ? _twitch.LastSpokenNick : null;
        var result = _filter.ProcessIncoming(message.Nick, message.Text, message.IsAction,
            message.EmotesTag, lastSpoken, introJustFiredWithTts);
        if (result.Skip != null) return;
        if (_speaker.EnqueueChatSpeech(result.SpeakText, message.Nick) && result.AdvanceLastSpoken)
        {
            _twitch.LastSpokenNick = message.Nick;
            _lastSpokenSource = sourceTag;
        }
    }

    /// <summary>The source tag of <see cref="TwitchChatController.LastSpokenNick"/>.</summary>
    private string _lastSpokenSource = "";

    /// <summary>A source's connection ended: its chatter no longer
    /// continues a run. Call on the thread that handles messages, so
    /// messages that arrived before the drop are handled first.</summary>
    public void ResetStickySpeaker(string sourceTag)
    {
        if (_lastSpokenSource == sourceTag) _twitch.LastSpokenNick = null;
    }

    /// <summary>Fire the chatter's intro stinger if this is their first
    /// message of the session. Returns the stinger kind that fired, or null
    /// (also when it was skipped, e.g. no voice, so the message that
    /// follows still names the chatter). A skipped stinger still counts
    /// as seen.</summary>
    public string? MaybeFireIntroStinger(string nick)
    {
        if (_stingers is not { Enabled: true } stingers) return null;
        if (stingers.IsSeen(nick)) return null;
        if (_filter.IsMuted(nick)) return null;
        if (stingers.FindForNick(nick) is not { } stinger) return null;
        bool fired = _speaker.FireIntroStinger(nick, stinger.Kind, stinger.Content);
        stingers.MarkSeen(nick);
        return fired ? stinger.Kind : null;
    }

    /// <summary>Nick used by the Test button's chat-style mode: never a
    /// real chatter, so it cannot collide with custom voices or mutes.</summary>
    public const string TestNick = "_test_user_";

    /// <summary>Treat each line of <paramref name="text"/> as a chat
    /// message: apply the pre-filters and word filters, then queue it
    /// through the inline-tag orchestrator in the given voice. Lines
    /// that a pre-filter rejects are skipped individually.</summary>
    public ChatStyleTestResult EnqueueChatStyleTest(string text, VoiceInfo voice, int speed, double volume)
    {
        var lines = text.Split('\n').Select(l => l.Trim()).Where(l => l.Length > 0).ToList();
        var notices = new List<string>();
        int startSeq = _worker.NextSeq;

        for (int i = 0; i < lines.Count; i++)
        {
            string line = lines[i];
            int number = i + 1;
            if (_filter.SkipUrls && Filters.UrlRegex().IsMatch(line))
            {
                notices.Add($"Test line {number} skipped: URL filter matched.");
                continue;
            }
            if (PyText.Split(TagSyntax.StripTags(line)).Length > _filter.WordLimit)
            {
                notices.Add($"Test line {number} skipped: over word count ({_filter.WordLimit}).");
                continue;
            }
            if (_filter.FilterRepetitive && Filters.HasRepetitiveWords(line))
            {
                notices.Add($"Test line {number} skipped: repetitive word filter.");
                continue;
            }
            string body = _filter.BuildSpeechBody(line, "");
            if (body.Length == 0) continue;

            // Each line plays "as if fresh": an earlier line's soundbite
            // must not put the test nick on cooldown for this one.
            _speaker.Soundbites.ClearCooldownFor(TestNick);
            _speaker.EnqueueChatSpeech(body, TestNick, (voice, speed, volume));
        }
        _speaker.Soundbites.ClearCooldownFor(TestNick);

        int endSeq = _worker.NextSeq;
        return new ChatStyleTestResult(Enumerable.Range(startSeq, endSeq - startSeq).ToList(), lines.Count, notices);
    }

    /// <summary>Start an emote fetch unless one is already running.</summary>
    public void RefreshEmotes()
    {
        if (_twitch.RefreshEmotes()) SetEmoteStatus("Fetching emotes...");
    }

    public void OnEmotesFetched(EmoteFetchResult result)
    {
        _filter.UpdateEmotes(result.Ffz, result.Bttv, result.SevenTv);
        string status = $"Loaded: FFZ {result.Ffz.Count}, BTTV {result.Bttv.Count}, 7TV {result.SevenTv.Count}";
        if (result.Errors.Length > 0) status += $"  (errors: {result.Errors})";
        SetEmoteStatus(status);
    }

    private void SetEmoteStatus(string text)
    {
        EmoteStatus = text;
        EmoteStatusChanged?.Invoke(text);
    }
}

/// <summary>What a chat-style test queued: the sequence numbers to
/// track or cancel, how many lines the text had, and a notice for each
/// line a filter skipped.</summary>
public sealed record ChatStyleTestResult(IReadOnlyList<int> Seqs, int LineCount, IReadOnlyList<string> Notices);
