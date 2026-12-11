using System.Globalization;
using System.Text.RegularExpressions;
using Yacr.Core.Soundbites;
using Yacr.Core.Text;
using Yacr.Core.Voices;

namespace Yacr.Core.Chat;

/// <summary>Whole-message chat commands: <c>!setvoice</c> and
/// <c>!resetvoice</c> (when enabled) and <c>!name</c> soundbite triggers.
/// A handled command is never spoken.</summary>
public sealed partial class ChatCommandHandler
{
    private const int SpeedMin = 50;
    private const int SpeedMax = 200;
    private const int VolumeMin = 1;
    private const int VolumeMax = 100;

    private readonly ChatFilterPipeline _filter;
    private readonly VoiceController _voices;
    private readonly SoundbitesController? _soundbites;

    public ChatCommandHandler(ChatFilterPipeline filter, VoiceController voices,
        SoundbitesController? soundbites = null)
    {
        _filter = filter;
        _voices = voices;
        _soundbites = soundbites;
    }

    /// <summary>(message, timeout ms) for the status bar.</summary>
    public Action<string, int>? OnStatus { get; set; }

    /// <summary>Called after the custom-voice map changes.</summary>
    public Action? OnDialogRefresh { get; set; }

    /// <summary>Called with the file to play for a <c>!name</c> command.</summary>
    public Action<string>? OnSoundbitePlay { get; set; }

    [GeneratedRegex(@"^[+-]?[0-9](?:_?[0-9])*$")]
    private static partial Regex IntegerRegex();

    private static string F(FormattableString text) => FormattableString.Invariant(text);

    /// <summary>Returns true when <paramref name="text"/> was a command
    /// this handler acted on (or deliberately swallowed).</summary>
    public bool Handle(string nick, string? text)
    {
        string stripped = (text ?? "").Trim();
        if (stripped.Length == 0 || !stripped.StartsWith('!')) return false;

        var parts = stripped.Split((char[]?)null, 2, StringSplitOptions.RemoveEmptyEntries);
        string cmd = parts[0].ToLowerInvariant();

        if (_filter.VoiceCommandEnabled)
        {
            if (cmd == "!setvoice")
            {
                HandleSetVoice(nick, parts.Length > 1 ? parts[1].Trim() : "");
                return true;
            }
            if (cmd == "!resetvoice")
            {
                HandleResetVoice(nick);
                return true;
            }
        }

        // "!name" alone on the line plays a soundbite.
        if (_soundbites is { Enabled: true } && parts.Length == 1)
        {
            string name = cmd[1..];
            if (_soundbites.FindPath(name) is { } path && OnSoundbitePlay != null)
            {
                var (blocked, remaining) = _soundbites.IsOnCooldown(nick);
                if (blocked)
                {
                    OnStatus?.Invoke(F($"!{name} from {nick} on cooldown ({remaining:F0}s left)."), 3000);
                    return true;
                }
                OnSoundbitePlay(path);
                _soundbites.MarkTriggered(nick);
                string resolved = _soundbites.ResolveName(name);
                string file = Path.GetFileName(path);
                OnStatus?.Invoke(resolved.ToLowerInvariant() != name.ToLowerInvariant()
                    ? $"Soundbite !{name} (alias -> {resolved}) from {nick} -> {file}"
                    : $"Soundbite !{name} from {nick} -> {file}", 3000);
                return true;
            }
        }
        return false;
    }

    /// <summary>A whole number as typed ("150"), or a multiplier with a
    /// decimal point ("1.5" = 150); null when it is not a number. A number
    /// too big for an int is still a number (Python's int has no limit):
    /// it saturates, and the caller's clamp brings it into range.</summary>
    private static int? ParseNumber(string token)
    {
        // int() and float() read any Unicode decimal digit ("\uFF11\uFF15\uFF10").
        token = PyNumber.ToAsciiDigits(token);
        if (!token.Contains('.'))
        {
            if (!IntegerRegex().IsMatch(token)) return null;
            string digits = token.Replace("_", "");
            if (int.TryParse(digits, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out int n)) return n;
            return digits.StartsWith('-') ? int.MinValue : int.MaxValue;
        }
        if (!PyNumber.TryFloat(token, out double f) || double.IsNaN(f) || double.IsInfinity(f)) return null;
        double scaled = PyNumber.Round(f * 100);
        if (!double.IsFinite(scaled)) return null;           // Python's round() refuses infinity
        return (int)Math.Clamp(scaled, int.MinValue, int.MaxValue);
    }

    /// <summary>Split "name [speed [volume]]". Numbers are peeled from the
    /// right so multi-word voice names survive.</summary>
    public static (string Name, int? Speed, int? Volume) ParseSetVoiceArgs(string? arg)
    {
        if (string.IsNullOrEmpty(arg)) return ("", null, null);
        var tokens = PyText.Split(arg).ToList();
        int? speed = null;
        int? volume = null;

        if (tokens.Count >= 2)
        {
            int? last = ParseNumber(tokens[^1]);
            int? previous = ParseNumber(tokens[^2]);
            if (last != null && previous != null)
            {
                volume = last;
                speed = previous;
                tokens.RemoveRange(tokens.Count - 2, 2);
            }
            else if (last != null)
            {
                speed = last;
                tokens.RemoveAt(tokens.Count - 1);
            }
        }
        else if (tokens.Count == 1)
        {
            int? last = ParseNumber(tokens[0]);
            if (last != null)
            {
                speed = last;
                tokens.Clear();
            }
        }
        return (string.Join(" ", tokens).Trim(), speed, volume);
    }

    private void HandleSetVoice(string nick, string arg)
    {
        string key = nick.Trim().ToLowerInvariant();
        var (name, speed, volume) = ParseSetVoiceArgs(arg);
        if (name.Length == 0)
        {
            OnStatus?.Invoke($"!setvoice from {nick}: no voice specified.", 4000);
            return;
        }

        VoiceInfo? voice;
        if (_filter.VoicePool.Count > 0)
        {
            // A pool restricts chatters to its shorthands.
            if (_filter.FindPoolVoiceId(name) is not { } voiceId)
            {
                OnStatus?.Invoke($"!setvoice from {nick}: {PyText.Repr(name)} is not in the setVoice pool.", 4000);
                return;
            }
            voice = _voices.FindById(voiceId);
            if (voice is null)
            {
                OnStatus?.Invoke(
                    $"!setvoice from {nick}: pool entry {PyText.Repr(name)} resolves to missing voice {PyText.Repr(voiceId)}.",
                    6000);
                return;
            }
        }
        else
        {
            voice = _voices.FindByChatName(name);
            if (voice is null)
            {
                OnStatus?.Invoke($"!setvoice from {nick}: no voice matching {PyText.Repr(name)}.", 4000);
                return;
            }
        }

        // Values left out keep whatever the chatter had before.
        _filter.CustomVoices.TryGetValue(key, out var existing);
        int newSpeed = speed is { } s ? Math.Clamp(s, SpeedMin, SpeedMax) : existing?.Speed ?? 100;
        int newVolume = volume is { } v ? Math.Clamp(v, VolumeMin, VolumeMax) : existing?.Volume ?? 100;

        _filter.CustomVoices[key] = new CustomVoice(voice.FullId, newSpeed, newVolume);
        _filter.SaveCustomVoices();
        OnDialogRefresh?.Invoke();

        string message = $"!setvoice: {nick} -> {voice.Label}";
        if (newSpeed != 100 || newVolume != 100) message += $" (speed={newSpeed}, vol={newVolume})";
        OnStatus?.Invoke(message, 5000);
    }

    private void HandleResetVoice(string nick)
    {
        string key = nick.Trim().ToLowerInvariant();
        if (!_filter.CustomVoices.Remove(key))
        {
            OnStatus?.Invoke($"!resetvoice from {nick}: no custom voice to remove.", 4000);
            return;
        }
        _filter.SaveCustomVoices();
        OnDialogRefresh?.Invoke();
        OnStatus?.Invoke($"!resetvoice: {nick} reset to default voice.", 5000);
    }
}
