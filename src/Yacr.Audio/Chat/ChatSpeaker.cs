using System.Globalization;
using Yacr.Audio.Playback;
using Yacr.Core.Chat;
using Yacr.Core.InlineTags;
using Yacr.Core.Settings;
using Yacr.Core.Soundbites;
using Yacr.Core.Text;
using Yacr.Core.Voices;

namespace Yacr.Audio.Chat;

/// <summary>Turns filtered chat text into queued playback: picks the
/// voice for a chatter and, when soundbites are enabled, walks the
/// inline tags (soundbites, pauses, voice and modifier cursors, timed
/// mixes, music) and queues each piece in order. The UI supplies the
/// current main voice and the chat sliders through the delegates.</summary>
public sealed class ChatSpeaker
{
    public const string PreviewSample = "Hello, this is a voice preview.";

    private readonly VoiceController _voices;
    private readonly ChatFilterPipeline _filter;
    private readonly ISpeechQueue _queue;
    private readonly SettingsStore _settings;
    private readonly IMusicLibrary? _music;

    public ChatSpeaker(VoiceController voices, ChatFilterPipeline filter, ISpeechQueue queue,
        SettingsStore settings, SoundbitesController? soundbites = null, PresetsController? presets = null,
        IMusicLibrary? music = null)
    {
        _voices = voices;
        _filter = filter;
        _queue = queue;
        _settings = settings;
        Soundbites = soundbites ?? new SoundbitesController(settings, "");
        Presets = presets ?? new PresetsController(settings);
        _music = music;
    }

    public SoundbitesController Soundbites { get; }
    public PresetsController Presets { get; }

    /// <summary>The voice selected in the Main Voice dropdown, if any.</summary>
    public Func<VoiceInfo?> CurrentMainVoice { get; set; } = () => null;

    /// <summary>Chat speed slider (50-200).</summary>
    public Func<int> DefaultSpeed { get; set; } = () => 100;

    /// <summary>Chat volume slider as a 0-1 fraction.</summary>
    public Func<double> DefaultVolume { get; set; } = () => 1.0;

    /// <summary>(message, timeout in ms; 0 = sticky)</summary>
    public Action<string, int> ShowStatus { get; set; } = (_, _) => { };

    private static string F(FormattableString text) => FormattableString.Invariant(text);

    // ---- Voice resolution -------------------------------------------------

    /// <summary>Voice, speed and volume for <paramref name="nick"/>: the
    /// chatter's custom voice when it still exists, otherwise the main
    /// voice with the chat sliders. Voice is null only when no voice
    /// exists at all.</summary>
    public (VoiceInfo? Voice, int Speed, double Volume) ResolveVoiceForNick(string nick)
    {
        int defaultSpeed = DefaultSpeed();
        double defaultVolume = DefaultVolume();

        if (_filter.CustomVoices.TryGetValue(nick.ToLowerInvariant(), out var custom))
        {
            var customVoice = _voices.FindById(custom.VoiceName);
            if (customVoice != null)
                return (customVoice, custom.Speed, Math.Clamp(custom.Volume / 100.0, 0.0, 2.0));
            ShowStatus($"Custom voice '{custom.VoiceName}' for {nick} not found; using default.", 5000);
        }

        if (CurrentMainVoice() is { } main) return (main, defaultSpeed, defaultVolume);

        // The dropdown can be empty because the voice filter matches
        // nothing. Fall back to the saved voice, then the first voice.
        var voices = _voices.Voices;
        if (voices.Count > 0)
        {
            var saved = _voices.FindById(_settings.GetStr("voice_name", ""));
            return (saved ?? voices[0], defaultSpeed, defaultVolume);
        }
        return (null, defaultSpeed, defaultVolume);
    }

    /// <summary>The voice a chatter asked for with <c>*voice:name*</c>
    /// (or <c>!setvoice</c>): <c>main</c> is the default voice; with a
    /// setVoice Pool only its shorthands are accepted; otherwise any
    /// discovered voice by forgiving name match.</summary>
    public VoiceInfo? ResolveInlineVoice(string? name, VoiceInfo? defaultVoice = null)
    {
        if (defaultVoice != null && Directives.MainVoiceKeywords.Contains((name ?? "").Trim().ToLowerInvariant()))
            return defaultVoice;
        if (string.IsNullOrEmpty(name)) return null;
        if (_filter.VoicePool.Count > 0)
            return _filter.FindPoolVoiceId(name) is { } voiceId ? _voices.FindById(voiceId) : null;
        return _voices.FindByChatName(name);
    }

    // ---- Entry point ------------------------------------------------------

    /// <summary>Queue <paramref name="text"/> for <paramref name="nick"/>.
    /// <paramref name="overrideDefaults"/> replaces the per-chatter voice
    /// lookup (used by the Test button). Returns false when nothing was
    /// queued.</summary>
    public bool EnqueueChatSpeech(string text, string nick,
        (VoiceInfo Voice, int Speed, double Volume)? overrideDefaults = null)
    {
        VoiceInfo? defaultVoice;
        int defaultSpeed;
        double defaultVolume;
        if (overrideDefaults is { } given)
            (defaultVoice, defaultSpeed, defaultVolume) = given;
        else
            (defaultVoice, defaultSpeed, defaultVolume) = ResolveVoiceForNick(nick);

        if (defaultVoice is null)
        {
            ShowStatus("Chat speak: no voice available -- pick one on the TTS tab.", 0);
            return false;
        }

        bool enabled = Soundbites.Enabled;

        // Mood inference and preset expansion both add tags, so they
        // only run when tags will be acted on.
        if (enabled)
        {
            string mood = _filter.InferMoodTag(text);
            if (mood.Length > 0) text = mood + text;
        }
        if (enabled && Presets.Presets.Count > 0) text = Presets.ExpandInText(text);

        // Fast path: nothing to act on.
        if (!enabled || !TagSyntax.TagRegex().IsMatch(text))
        {
            string cleaned = enabled ? text : TagSyntax.StripTags(text).Trim();
            if (cleaned.Length == 0) return false;
            _queue.Enqueue(cleaned, defaultVoice, defaultSpeed, defaultVolume);
            return true;
        }

        // Cooldown: the text is still spoken, the tags are dropped.
        var (blocked, remaining) = Soundbites.IsOnCooldown(nick);
        if (blocked)
        {
            ShowStatus(F($"Inline tags from {nick} suppressed: cooldown ({remaining:F0}s left)."), 3000);
            string cleaned = TagSyntax.StripTags(text).Trim();
            if (cleaned.Length == 0) return false;
            _queue.Enqueue(cleaned, defaultVoice, defaultSpeed, defaultVolume);
            return true;
        }

        var ctx = new CursorState(defaultVoice, defaultSpeed, defaultVolume);
        // The pause cap is for the whole message: many *pause* tags must
        // not add up to minutes of silence ahead of everyone else.
        _pauseSecondsLeft = Soundbites.PauseMaxSeconds;
        bool anyEnqueued = false;
        bool anyInlineAction = false;
        bool skipNextText = false;
        var segments = TagParser.SplitMessage(text, Soundbites.MaxTagsPerMessage);

        for (int i = 0; i < segments.Count; i++)
        {
            switch (segments[i])
            {
                case TextSegment textSegment:
                    if (skipNextText)
                    {
                        skipNextText = false;      // already spoken inside a mix
                        break;
                    }
                    string content = textSegment.Text.Trim();
                    if (content.Length == 0) break;
                    _queue.Enqueue(content, ctx.CurVoice, ctx.CurSpeed, ctx.CurVolume,
                        ctx.CurEffects.ToList(), ctx.CurPan);
                    anyEnqueued = true;
                    break;

                case TagSegment { Part: SoundPart sound }:
                    if (FireInlineSound(sound.Name, defaultVolume, 100, null, 0.0, nick))
                    {
                        anyEnqueued = true;
                        anyInlineAction = true;
                    }
                    break;

                case TagSegment { Part: DirectivePart directive }:
                    if (HandleDirective(directive.Name, directive.Value, ctx, nick))
                    {
                        anyEnqueued = true;
                        anyInlineAction = true;
                    }
                    break;

                case TagSegment { Part: ClosePart close }:
                    string closeName = close.Name.ToLowerInvariant();
                    if (closeName == "voice") ctx.CloseVoice();
                    else if (closeName is "slow" or "fast") ctx.CloseSpeed();
                    else if (closeName == "volume") ctx.CloseVolume();
                    else if (closeName == "pan") ctx.ClosePan();
                    else if (closeName == "music") _queue.EnqueueMusicClear();
                    else if (EffectCatalog.CloseNames.Contains(closeName)) ctx.CloseEffect(closeName);
                    break;

                case CompoundSegment compound:
                    string? nextText = i + 1 < segments.Count && segments[i + 1] is TextSegment next
                        ? next.Text
                        : null;
                    var (firedAction, firedInline, consumedNext) =
                        ProcessCompound(compound.Parts, ctx, nick, defaultVolume, nextText);
                    if (firedAction) anyEnqueued = true;
                    if (firedInline) anyInlineAction = true;
                    if (consumedNext)
                    {
                        skipNextText = true;
                        anyEnqueued = true;
                    }
                    break;
            }
        }

        // Music is scoped to the message that started it.
        _queue.EnqueueMusicClear();
        if (anyInlineAction) Soundbites.MarkTriggered(nick);
        return anyEnqueued;
    }

    // ---- Single directives -----------------------------------------------

    /// <summary>Act on <c>*name:value*</c>. Returns true when something
    /// was queued that counts as an inline action (a pause); cursor and
    /// music-state changes return false.</summary>
    private bool HandleDirective(string name, string value, CursorState ctx, string nick)
    {
        switch (Directives.Dispatch(name, value))
        {
            case DelayAction delay:
                double seconds = TakePause(delay.Seconds);
                if (seconds <= 0) return false;
                _queue.EnqueueDelay(seconds);
                ShowStatus(F($"Pause {seconds:F1}s from {nick}"), 3000);
                return true;

            case SetVoiceAction voice:
                var newVoice = ResolveInlineVoice(voice.Name, ctx.DefaultVoice);
                if (newVoice is null)
                {
                    ShowStatus($"Voice *voice:{voice.Name}* from {nick} -- not found, ignored.", 3000);
                    return false;
                }
                ctx.ApplyVoiceChange(newVoice);
                ShowStatus($"Voice change from {nick} -> {newVoice.Label}", 3000);
                return false;

            case SetSpeedAction speed:
                ctx.SetSpeedCursor(speed.Preset);
                return false;

            case SetVolumeAction volume:
                ctx.SetVolumeCursor(Math.Min(volume.Fraction, Soundbites.VolumeMaxPct / 100.0));
                return false;

            case SetPanAction pan:
                ctx.SetPanCursor(pan.Pan);
                return false;

            case SetMusicAction music:
                // Starting music counts as an inline action (cooldown).
                return FireInlineMusic(music.Name, nick);

            case SetMusicVolumeAction musicVolume:
                _queue.EnqueueMusicState(new MusicStateChange
                {
                    VolumeOverride = Math.Min(musicVolume.Volume, Soundbites.MvolumeMaxPct / 100.0),
                });
                return false;

            case SetMusicPanAction musicPan:
                _queue.EnqueueMusicState(new MusicStateChange { Pan = musicPan.Pan });
                return false;

            case SetMusicSpeedAction musicSpeed:
                _queue.EnqueueMusicState(new MusicStateChange { SpeedMult = musicSpeed.Multiplier });
                return false;

            case SetMusicPitchAction musicPitch:
                _queue.EnqueueMusicState(new MusicStateChange { PitchMult = musicPitch.Multiplier });
                return false;

            case SetMusicDspAction musicDsp:
                _queue.EnqueueMusicState(new MusicStateChange
                {
                    Effects = musicDsp.Effect is { } effect ? new[] { effect } : Array.Empty<string>(),
                });
                return false;

            case MusicPauseAction musicPause:
                _queue.EnqueueMusicState(new MusicStateChange { StartPause = musicPause.Seconds });
                return false;

            case MusicFadeoutAction fadeout:
                _queue.EnqueueMusicState(new MusicStateChange { StartFadeout = fadeout.Seconds });
                return false;

            case MusicFadeinConfigAction fadein:
                _queue.EnqueueMusicState(new MusicStateChange { PendingFadein = fadein.Seconds });
                return false;

            case SetEffectAction effectAction:
                ctx.SetEffectCursor(new[] { effectAction.Name });
                return false;

            default:
                return false;
        }
    }

    /// <summary>Seconds left of the current message's pause allowance.</summary>
    private double _pauseSecondsLeft;

    /// <summary>Take up to <paramref name="seconds"/> from the message's
    /// pause allowance; returns how long the pause may be.</summary>
    private double TakePause(double seconds)
    {
        double granted = Math.Max(0.0, Math.Min(Math.Min(Soundbites.PauseMaxSeconds, seconds), _pauseSecondsLeft));
        _pauseSecondsLeft -= granted;
        return granted;
    }

    private bool FireInlineMusic(string name, string nick)
    {
        if (_music?.GetAudio(name) is not { } clip)
        {
            ShowStatus($"Music *music:{name}* from {nick} -- not found, ignored.", 3000);
            return false;
        }
        double gain = _music.Gain;
        _queue.EnqueueMusicSet(clip, gain);
        ShowStatus(F($"Music *music:{name}* from {nick} -> queued ({clip.Frames / (double)clip.SampleRate:F1}s clip @ {gain * 100:F0}% gain)"), 3000);
        return true;
    }

    private bool FireInlineSound(string name, double volume, int speed, IReadOnlyList<string>? effects,
        double pan, string nick)
    {
        if (Soundbites.FindPath(name) is not { } path) return false;
        _queue.EnqueueAudio(path, volume, speed, effects, pan);

        string resolved = Soundbites.ResolveName(name);
        var modifiers = new List<string>();
        if (speed != 100) modifiers.Add($"@{speed}%");
        if (effects is { Count: > 0 }) modifiers.Add(string.Join("+", effects));
        if (pan != 0) modifiers.Add(F($"pan {(pan < 0 ? "L" : "R")}{Math.Abs(pan):F2}"));
        string suffix = modifiers.Count > 0 ? $"  [{string.Join(", ", modifiers)}]" : "";
        string file = Path.GetFileName(path);

        ShowStatus(resolved.ToLowerInvariant() != name.ToLowerInvariant()
            ? $"Soundbite *{name}* (alias -> {resolved}) from {nick} -> {file}{suffix}"
            : $"Soundbite *{name}* from {nick} -> {file}{suffix}", 3000);
        return true;
    }

    // ---- Compound tags ---------------------------------------------------

    /// <summary>Everything one compound tag asks for, sorted by kind.</summary>
    private sealed class CompoundPlan
    {
        public string? VoiceValue;
        public string? SpeedValue;
        public double? VolumeValue;
        public double? PanValue;
        public readonly List<string> EffectValues = new();
        public readonly List<string> SoundNames = new();
        public readonly List<double> SoundOffsets = new();
        public double? TrailingTtsOffset;
        public string? MusicValue;
        public double? MusicVolume;
        public double? MusicPan;
        public double? MusicSpeedMult;
        public double? MusicPitchMult;
        public readonly List<string> MusicDspValues = new();
        public double? MusicPause;
        public double? MusicFadeout;
        public double? MusicFadein;
        public readonly List<double> PauseSeconds = new();
        public bool VoiceClose, SpeedClose, VolumeClose, PanClose, MusicClose;
        public readonly List<string> EffectCloseNames = new();
    }

    private CompoundPlan Categorize(IReadOnlyList<TagPart> parts)
    {
        var plan = new CompoundPlan();
        double curOffset = 0.0;           // advanced by wait:N
        double lastSoundOffset = -1.0;

        foreach (var part in parts)
        {
            switch (part)
            {
                case DirectivePart { Name: var name, Value: var value }:
                    if (name == "voice" && value.Length > 0)
                    {
                        plan.VoiceValue = value;
                    }
                    else if (name is "slow" or "fast")
                    {
                        plan.SpeedValue ??= name;
                    }
                    else if (name == "volume")
                    {
                        if (Directives.Dispatch("volume", value) is SetVolumeAction v)
                            plan.VolumeValue ??= Math.Min(v.Fraction, Soundbites.VolumeMaxPct / 100.0);
                    }
                    else if (name == "pan")
                    {
                        if (Directives.Dispatch("pan", value) is SetPanAction p) plan.PanValue ??= p.Pan;
                    }
                    else if (name == "music")
                    {
                        if (Directives.Dispatch("music", value) is SetMusicAction m) plan.MusicValue ??= m.Name;
                    }
                    else if (name is "mvolume" or "mpan" or "mspeed" or "mpitch" or "mdsp" or "mpause"
                             or "mfadeout" or "mfadein")
                    {
                        switch (Directives.Dispatch(name, value))
                        {
                            case SetMusicVolumeAction a:
                                plan.MusicVolume ??= Math.Min(a.Volume, Soundbites.MvolumeMaxPct / 100.0);
                                break;
                            case SetMusicPanAction a:
                                plan.MusicPan ??= a.Pan;
                                break;
                            case SetMusicSpeedAction a:
                                plan.MusicSpeedMult ??= a.Multiplier;
                                break;
                            case SetMusicPitchAction a:
                                plan.MusicPitchMult ??= a.Multiplier;
                                break;
                            case SetMusicDspAction { Effect: { } effect }:
                                plan.MusicDspValues.Add(effect);
                                break;
                            case MusicPauseAction a:
                                plan.MusicPause = (plan.MusicPause ?? 0.0) + a.Seconds;   // pauses add up
                                break;
                            case MusicFadeoutAction a:
                                plan.MusicFadeout ??= a.Seconds;
                                break;
                            case MusicFadeinConfigAction a:
                                plan.MusicFadein ??= a.Seconds;
                                break;
                        }
                    }
                    else if (name == "pause")
                    {
                        if (Directives.Dispatch("pause", value) is DelayAction d)
                            plan.PauseSeconds.Add(Math.Min(Soundbites.PauseMaxSeconds, d.Seconds));
                    }
                    else if (name == "wait")
                    {
                        if (Directives.Dispatch("wait", value) is SetWaitAction w)
                            // Capped in total, not per wait, so a chain of waits
                            // cannot build a mix minutes long.
                            curOffset = Math.Min(Soundbites.WaitMaxSeconds,
                                curOffset + Math.Min(Soundbites.WaitMaxSeconds, w.Seconds));
                    }
                    else if (Directives.Dispatch(name, value) is SetEffectAction e)
                    {
                        plan.EffectValues.Add(e.Name);
                    }
                    break;

                case SoundPart sound:
                    plan.SoundNames.Add(sound.Name);
                    plan.SoundOffsets.Add(curOffset);
                    lastSoundOffset = curOffset;
                    break;

                case ClosePart close:
                    string closeName = close.Name.ToLowerInvariant();
                    if (closeName == "voice") plan.VoiceClose = true;
                    else if (closeName is "slow" or "fast") plan.SpeedClose = true;
                    else if (closeName == "volume") plan.VolumeClose = true;
                    else if (closeName == "pan") plan.PanClose = true;
                    else if (closeName == "music") plan.MusicClose = true;
                    else if (EffectCatalog.CloseNames.Contains(closeName)) plan.EffectCloseNames.Add(closeName);
                    break;
            }
        }

        // A wait after the last sound schedules the text that follows. (No
        // wait at all, e.g. *voice:bob,slow*, leaves the text as plain TTS.)
        if (curOffset > 0 && curOffset > lastSoundOffset) plan.TrailingTtsOffset = curOffset;
        return plan;
    }

    /// <summary>Apply one compound tag. Returns (something was queued,
    /// it counts as an inline action, the following text was consumed
    /// into a mix).</summary>
    private (bool FiredAction, bool FiredInline, bool ConsumedNextText) ProcessCompound(
        IReadOnlyList<TagPart> parts, CursorState ctx, string nick, double defaultVolume, string? nextText)
    {
        var plan = Categorize(parts);

        // Closes first, so "*/voice,voice:bob*" ends up on bob.
        if (plan.VoiceClose) ctx.CloseVoice();
        if (plan.SpeedClose) ctx.CloseSpeed();
        if (plan.VolumeClose) ctx.CloseVolume();
        if (plan.PanClose) ctx.ClosePan();
        if (plan.MusicClose) _queue.EnqueueMusicClear();
        foreach (var effectClose in plan.EffectCloseNames) ctx.CloseEffect(effectClose);

        // Modifiers as they apply to sounds fired by this same tag.
        int soundSpeed = plan.SpeedValue is { } preset ? Directives.SpeedPresets.GetValueOrDefault(preset, 100) : 100;
        IReadOnlyList<string>? soundEffects = plan.EffectValues.Count > 0 ? plan.EffectValues.ToList() : null;
        double soundVolume = plan.VolumeValue ?? defaultVolume;
        double soundPan = plan.PanValue ?? 0.0;

        if (plan.VoiceValue != null)
        {
            var newVoice = ResolveInlineVoice(plan.VoiceValue, ctx.DefaultVoice);
            if (newVoice is null)
            {
                ShowStatus($"Voice *voice:{plan.VoiceValue}* from {nick} -- not found, ignored.", 3000);
            }
            else
            {
                // Modifiers in the same tag are tied to this voice.
                ctx.ApplyVoiceChange(newVoice, plan.SpeedValue, plan.VolumeValue, plan.PanValue,
                    plan.EffectValues.Count > 0 ? plan.EffectValues.ToList() : null);
                ShowStatus($"Voice change from {nick} -> {newVoice.Label}", 3000);
            }
        }
        else
        {
            // With no sound or pause to attach to, modifiers become cursors.
            bool modifierAlone = plan.SoundNames.Count == 0 && plan.PauseSeconds.Count == 0;
            if (plan.SpeedValue != null && modifierAlone) ctx.SetSpeedCursor(plan.SpeedValue);
            if (plan.VolumeValue is { } volume && modifierAlone) ctx.SetVolumeCursor(volume);
            if (plan.PanValue is { } pan && modifierAlone) ctx.SetPanCursor(pan);
            if (plan.EffectValues.Count > 0 && modifierAlone) ctx.SetEffectCursor(plan.EffectValues.ToList());
        }

        // Fade-out and pause act on the music playing, so they go after this
        // tag's music:x; the other modifiers are picked up by it.
        bool startsAfterMusic = plan.MusicValue != null;
        if (plan.MusicVolume != null || plan.MusicPan != null || plan.MusicSpeedMult != null
            || plan.MusicPitchMult != null || plan.MusicDspValues.Count > 0 || plan.MusicFadein != null
            || (!startsAfterMusic && (plan.MusicFadeout != null || plan.MusicPause != null)))
        {
            _queue.EnqueueMusicState(new MusicStateChange
            {
                VolumeOverride = plan.MusicVolume,
                Pan = plan.MusicPan,
                SpeedMult = plan.MusicSpeedMult,
                PitchMult = plan.MusicPitchMult,
                Effects = plan.MusicDspValues.Count > 0 ? plan.MusicDspValues.ToList() : null,
                PendingFadein = plan.MusicFadein,
                StartFadeout = startsAfterMusic ? null : plan.MusicFadeout,
                StartPause = startsAfterMusic ? null : plan.MusicPause,
            });
        }
        bool firedAction = false;
        bool firedInline = false;
        if (plan.MusicValue != null && FireInlineMusic(plan.MusicValue, nick))
        {
            firedAction = true;
            firedInline = true;
        }
        if (startsAfterMusic && (plan.MusicFadeout != null || plan.MusicPause != null))
        {
            _queue.EnqueueMusicState(new MusicStateChange
            {
                StartFadeout = plan.MusicFadeout,
                StartPause = plan.MusicPause,
            });
        }
        bool consumedNextText = false;

        bool anySoundOffset = plan.SoundOffsets.Any(o => o > 0);
        bool hasTrailingTts = plan.TrailingTtsOffset != null && !string.IsNullOrWhiteSpace(nextText);
        bool useMixPath = (plan.SoundNames.Count >= 2 && anySoundOffset) || hasTrailingTts;

        if (useMixPath)
        {
            var resolved = new List<(string Path, string Name, double Offset)>();
            for (int i = 0; i < plan.SoundNames.Count; i++)
            {
                if (Soundbites.FindPath(plan.SoundNames[i]) is { } path)
                    resolved.Add((path, plan.SoundNames[i], plan.SoundOffsets[i]));
            }

            TrailingTts? trailing = null;
            if (hasTrailingTts)
            {
                trailing = new TrailingTts(nextText!.Trim(), ctx.CurVoice, ctx.CurSpeed, ctx.CurVolume,
                    ctx.CurEffects.Count > 0 ? ctx.CurEffects.ToList() : null, ctx.CurPan,
                    plan.TrailingTtsOffset!.Value);
                consumedNextText = true;
            }

            if (resolved.Count > 0 || trailing != null)
            {
                _queue.EnqueueAudioMix(resolved.Select(r => r.Path).ToList(), resolved.Select(r => r.Offset).ToList(),
                    soundVolume, soundSpeed, soundEffects, soundPan, trailing);
                firedAction = true;
                firedInline = true;

                var bits = new List<string>();
                if (resolved.Count > 0) bits.Add(string.Join(",", resolved.Select(r => r.Name)));
                if (trailing != null) bits.Add(F($"+TTS@{plan.TrailingTtsOffset!.Value:F2}s"));
                ShowStatus($"Mixed *{string.Join(" ", bits)}* from {nick}", 3000);
            }
        }
        else
        {
            foreach (var name in plan.SoundNames)
            {
                if (FireInlineSound(name, soundVolume, soundSpeed, soundEffects, soundPan, nick))
                {
                    firedAction = true;
                    firedInline = true;
                }
            }
        }

        foreach (double wanted in plan.PauseSeconds)
        {
            double seconds = TakePause(wanted);
            if (seconds <= 0) continue;
            _queue.EnqueueDelay(seconds);
            ShowStatus(F($"Pause {seconds:F1}s from {nick}"), 3000);
            firedAction = true;
            firedInline = true;
        }

        return (firedAction, firedInline, consumedNextText);
    }

    // ---- Other entry points ----------------------------------------------

    /// <summary>Nick used when a TTS stinger is spoken, so its inline tags
    /// run through the orchestrator without touching the real chatter's
    /// cooldown.</summary>
    public const string IntroStingerNick = "_intro_stinger_";

    /// <summary>Play a chatter's announcement: a soundbite, or a spoken
    /// template (which may itself contain inline tags). Uses the main
    /// voice and the chat sliders. Returns false when it was skipped and
    /// nothing was queued.</summary>
    public bool FireIntroStinger(string nick, string kind, string content, string logLabel = "Intro stinger")
    {
        double volume = DefaultVolume();
        if (kind == IntroStingersController.KindSoundbite)
        {
            if (Soundbites.FindPath(content) is not { } path)
            {
                ShowStatus($"{logLabel} for {nick}: soundbite {PyText.Repr(content)} missing -- skipped.", 4000);
                return false;
            }
            _queue.EnqueueAudio(path, volume);
            ShowStatus($"{logLabel}: {nick} -> soundbite {PyText.Repr(content)} ({Path.GetFileName(path)})", 3000);
            return true;
        }
        if (kind == IntroStingersController.KindTts)
        {
            string text = IntroStingersController.FormatTtsTemplate(content, nick);
            if (string.IsNullOrWhiteSpace(text)) return false;
            if (CurrentMainVoice() is not { } voice)
            {
                ShowStatus($"{logLabel} for {nick}: no default voice available -- skipped.", 4000);
                return false;
            }
            Soundbites.ClearCooldownFor(IntroStingerNick);
            bool queued = EnqueueChatSpeech(text, IntroStingerNick, (voice, DefaultSpeed(), volume));
            ShowStatus($"{logLabel}: {nick} -> TTS {PyText.Repr(text)}", 3000);
            return queued;
        }
        return false;
    }

    /// <summary>Play one soundbite file at the chat volume (the
    /// <c>!name</c> command path).</summary>
    public void EnqueueSoundbite(string path) => _queue.EnqueueAudio(path, DefaultVolume());

    /// <summary>Speak a short sample line; queues behind current speech.</summary>
    public void PreviewVoice(VoiceInfo voice, int sliderSpeed, double volume)
    {
        _queue.Enqueue(PreviewSample, voice, sliderSpeed, volume);
        ShowStatus($"Previewing {voice.Label}...", 3000);
    }

    /// <summary>Skip whatever is playing right now.</summary>
    public void SkipCurrent()
    {
        (_queue as SpeakWorker)?.SkipCurrent();
        ShowStatus("Skipped current speech.", 2000);
    }
}
