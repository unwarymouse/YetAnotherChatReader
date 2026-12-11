using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Yacr.Core.Voices;

namespace Yacr.App.Dialogs;

/// <summary>Assign a voice, speed and volume to one chatter.</summary>
public sealed class AddCustomVoiceDialog : DialogBase
{
    private readonly AppServices _services;
    private readonly TextBox _nick = new() { MinWidth = 300, ToolTip = "e.g. unwarymouse" };
    private readonly TextBox _filter = new() { ToolTip = "Type to filter voices..." };
    private readonly ComboBox _voice = new() { DisplayMemberPath = nameof(VoiceInfo.Label) };
    private readonly Slider _speed = new() { Minimum = 50, Maximum = 200, TickFrequency = 1, IsSnapToTickEnabled = true, Width = 240 };
    private readonly Slider _volume = new() { Minimum = 1, Maximum = 200, TickFrequency = 1, IsSnapToTickEnabled = true, Width = 240 };
    private readonly TextBlock _speedLabel = new() { Width = 50, TextAlignment = TextAlignment.Right, VerticalAlignment = VerticalAlignment.Center };
    private readonly TextBlock _volumeLabel = new() { Width = 50, TextAlignment = TextAlignment.Right, VerticalAlignment = VerticalAlignment.Center };

    /// <summary>The chatter's saved voice when it is not in the voice list
    /// (engine off, Edge offline): kept as an entry so OK keeps it.</summary>
    private readonly VoiceInfo? _missing;

    public AddCustomVoiceDialog(AppServices services, int defaultSpeed, int defaultVolume,
        string initialNick = "", string initialVoice = "", int? initialSpeed = null, int? initialVolume = null,
        bool lockNick = false) : base(lockNick ? "Edit custom voice for user" : "Add custom voice for user")
    {
        _services = services;
        _missing = MissingVoice.For(initialVoice, services.Voices.Voices);
        _nick.Text = initialNick;
        _nick.IsReadOnly = lockNick;

        _speed.ValueChanged += (_, e) =>
            _speedLabel.Text = string.Create(CultureInfo.InvariantCulture, $"{e.NewValue / 100:0.00}x");
        _volume.ValueChanged += (_, e) =>
            _volumeLabel.Text = string.Create(CultureInfo.InvariantCulture, $"{(int)e.NewValue}%");
        _speed.Value = Math.Clamp(initialSpeed ?? defaultSpeed, 50, 200);
        _volume.Value = Math.Clamp(initialVolume ?? defaultVolume, 1, 200);
        _speedLabel.Text = string.Create(CultureInfo.InvariantCulture, $"{_speed.Value / 100:0.00}x");
        _volumeLabel.Text = string.Create(CultureInfo.InvariantCulture, $"{(int)_volume.Value}%");

        PopulateVoices(initialVoice);
        _filter.TextChanged += (_, _) => PopulateVoices("");

        var preview = Ui.Btn("Preview voice", OnPreview);
        bool noVoices = services.Voices.Voices.Count == 0 && _missing is null;
        var body = new List<UIElement>
        {
            Ui.Form(
                ("Chatter name:", _nick),
                ("Filter:", _filter),
                ("Voice:", _voice),
                ("Speed:", Ui.Row(_speed, _speedLabel)),
                ("Volume:", Ui.Row(_volume, _volumeLabel))),
        };
        if (noVoices)
        {
            body.Add(new TextBlock
            {
                Text = "No voices available. Drop Piper .onnx files into the voices folder\n" +
                       "(or enable SAPI5 in TTS Settings) and click Refresh.",
                Foreground = new SolidColorBrush(Color.FromRgb(0xD9, 0x9C, 0x9C)),
                Margin = new Thickness(0, 0, 0, 8),
            });
            OkButton.IsEnabled = false;
            preview.IsEnabled = false;
        }
        body.Add(Buttons(preview));
        SetBody(body.ToArray());

        Loaded += (_, _) =>
        {
            if (lockNick) _voice.Focus();
            else _nick.Focus();
        };
    }

    public (string Nick, string VoiceName, int Speed, int Volume) Values => (
        _nick.Text.Trim().ToLowerInvariant(),
        (_voice.SelectedItem as VoiceInfo)?.FullId ?? "",
        (int)_speed.Value,
        (int)_volume.Value);

    protected override bool Validate() => Require(_nick, "Chatter name");

    private void PopulateVoices(string preferredId)
    {
        string filter = _filter.Text.Trim().ToLowerInvariant();
        string targetId = preferredId.Length > 0 ? preferredId : (_voice.SelectedItem as VoiceInfo)?.FullId ?? "";
        var visible = _services.Voices.Voices
            .Where(v => filter.Length == 0 || v.Label.ToLowerInvariant().Contains(filter))
            .ToList();
        if (_missing != null) visible.Insert(0, _missing);
        _voice.ItemsSource = visible;
        var target = visible.FirstOrDefault(v => v.FullId == targetId);
        if (target != null) _voice.SelectedItem = target;
        else if (visible.Count > 0) _voice.SelectedIndex = 0;
        // A filter that matches nothing leaves no voice: OK would save nothing.
        OkButton.IsEnabled = _voice.SelectedItem is VoiceInfo;
    }

    private void OnPreview()
    {
        if (_voice.SelectedItem is VoiceInfo voice)
            _services.ChatSpeaker.PreviewVoice(voice, (int)_speed.Value, (float)(_volume.Value / 100.0));
    }
}

/// <summary>Stand-in list entry for a saved voice that is not available now.</summary>
internal static class MissingVoice
{
    public static VoiceInfo? For(string fullId, IReadOnlyList<VoiceInfo> voices)
    {
        if (string.IsNullOrWhiteSpace(fullId) || voices.Any(v => v.FullId == fullId)) return null;
        var (kind, id) = VoiceIds.Parse(fullId);
        var voice = new VoiceInfo(kind, id, $"(not available) {fullId}");
        return voice.FullId == fullId ? voice : null;
    }
}
