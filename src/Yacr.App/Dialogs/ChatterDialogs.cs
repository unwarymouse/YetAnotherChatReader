using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Yacr.Core.Chat;
using Yacr.Core.Voices;

namespace Yacr.App.Dialogs;

/// <summary>One setVoice pool entry: a voice and the shorthand chatters
/// type after <c>!setvoice</c>.</summary>
public sealed class VoicePoolEntryDialog : DialogBase
{
    private readonly ComboBox _voice = new() { DisplayMemberPath = nameof(VoiceInfo.Label), MinWidth = 340 };
    private readonly TextBox _shorthand = new() { MinWidth = 340 };

    public VoicePoolEntryDialog(IReadOnlyList<VoiceInfo> voices, bool editing = false,
        string initialVoiceId = "", string initialShorthand = "")
        : base(editing ? "Edit setVoice pool entry" : "Add to setVoice pool")
    {
        // A saved voice that is not listed now stays selectable, so editing
        // just the shorthand does not swap it for the first voice.
        if (MissingVoice.For(initialVoiceId, voices) is { } missing)
            voices = voices.Prepend(missing).ToList();
        _voice.ItemsSource = voices;
        _voice.ToolTip =
            "Pick the underlying voice this pool entry resolves to. Same list as the Main Voice dropdown " +
            "on the TTS tab.";
        var initial = voices.FirstOrDefault(v => v.FullId == initialVoiceId);
        if (initial != null) _voice.SelectedItem = initial;
        else if (voices.Count > 0) _voice.SelectedIndex = 0;

        _shorthand.Text = initialShorthand;
        _shorthand.ToolTip =
            "e.g. Dagoth Ur\n\nName a chatter types after !setvoice to pick this voice. Case-insensitive. " +
            "Each shorthand must be unique within the pool.";

        var body = new List<UIElement>();
        if (voices.Count == 0)
        {
            body.Add(new TextBlock
            {
                Text = "No voices are currently discovered. Drop Piper .onnx files into the voices folder\n" +
                       "(or enable SAPI5 in TTS Settings), then click Refresh.",
                Foreground = new SolidColorBrush(Color.FromRgb(0xD9, 0x9C, 0x9C)),
                Margin = new Thickness(0, 0, 0, 10),
            });
            OkButton.IsEnabled = false;
        }
        body.Add(Ui.Form(("Voice:", _voice), ("Shorthand:", _shorthand)));
        body.Add(Buttons());
        SetBody(body.ToArray());
        Loaded += (_, _) => _shorthand.Focus();
    }

    public (string VoiceId, string Shorthand) Values =>
        ((_voice.SelectedItem as VoiceInfo)?.FullId ?? "", _shorthand.Text.Trim());

    protected override bool Validate() => Require(_shorthand, "Shorthand");
}

/// <summary>One intro stinger: a chatter, and either a soundbite to play
/// or a phrase to speak the first time they talk each session.</summary>
public sealed class IntroStingerEntryDialog : DialogBase
{
    private static readonly string[] Kinds = { IntroStingersController.KindSoundbite, IntroStingersController.KindTts };

    private readonly TextBox _nick = new() { MinWidth = 340 };
    private readonly ComboBox _kind = new();
    private readonly ComboBox _soundbite = new();
    private readonly TextBox _tts = new();
    private readonly TextBlock _emptyHint = new()
    {
        Text = "(No soundbites configured. Add some on the Soundbites tab or pick TTS instead.)",
        Foreground = new SolidColorBrush(Color.FromRgb(0xD9, 0x9C, 0x9C)),
        TextWrapping = TextWrapping.Wrap,
        MaxWidth = 440,
        Margin = new Thickness(0, 0, 0, 8),
    };

    public IntroStingerEntryDialog(IReadOnlyList<string> soundbiteNames, bool editing = false,
        string initialNick = "", string initialKind = IntroStingersController.KindSoundbite,
        string initialContent = "") : base(editing ? "Edit intro stinger" : "Add intro stinger")
    {
        _nick.Text = initialNick;
        _nick.ToolTip =
            "e.g. nosferatu\n\nTwitch nickname. Case-insensitive; the stinger fires the first time this " +
            "chatter speaks each session.";

        _kind.Items.Add("Soundbite (play an existing soundbite)");
        _kind.Items.Add("TTS announcement (synthesize a phrase)");
        _kind.SelectedIndex = Math.Max(0, Array.IndexOf(Kinds, initialKind));

        SavedChoice.Fill(_soundbite, soundbiteNames,
            initialKind == IntroStingersController.KindSoundbite ? initialContent : "");
        _soundbite.ToolTip =
            "Soundbite name to play when the chatter is first seen. Lookup matches '!name' / '*name*' " +
            "chat triggers.";

        if (initialKind == IntroStingersController.KindTts) _tts.Text = initialContent;
        _tts.ToolTip =
            "e.g. {nick} has entered the chat\n\nTTS announcement template. {nick} substitutes the chatter's " +
            "name (lowercase as typed in chat); {Nick} title-cases it; {NICK} uppercases it. The chatter's " +
            "own message TTS still plays after the stinger.";

        SetBody(
            Ui.Form(("Nick:", _nick), ("Kind:", _kind), ("Soundbite:", _soundbite), ("TTS template:", _tts)),
            _emptyHint,
            Buttons());
        _kind.SelectionChanged += (_, _) => UpdateEnabledState();
        UpdateEnabledState();
        Loaded += (_, _) => _nick.Focus();
    }

    private bool IsSoundbiteKind => _kind.SelectedIndex != 1;

    private void UpdateEnabledState()
    {
        bool noSoundbites = _soundbite.Items.Count == 0;
        _soundbite.IsEnabled = IsSoundbiteKind;
        _tts.IsEnabled = !IsSoundbiteKind;
        _emptyHint.Visibility = IsSoundbiteKind && noSoundbites ? Visibility.Visible : Visibility.Collapsed;
        OkButton.IsEnabled = !(IsSoundbiteKind && noSoundbites);
    }

    public (string Nick, string Kind, string Content) Values => (
        _nick.Text.Trim(),
        IsSoundbiteKind ? IntroStingersController.KindSoundbite : IntroStingersController.KindTts,
        IsSoundbiteKind ? SavedChoice.Selected(_soundbite) : _tts.Text.Trim());

    protected override bool Validate() =>
        Require(_nick, "Nick") && (IsSoundbiteKind || Require(_tts, "TTS template"));
}
