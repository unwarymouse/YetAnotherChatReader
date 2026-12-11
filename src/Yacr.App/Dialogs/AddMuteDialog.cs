using System.Windows.Controls;
using Yacr.Core.Chat;

namespace Yacr.App.Dialogs;

/// <summary>Chatter name plus a mute duration.</summary>
public sealed class AddMuteDialog : DialogBase
{
    private readonly TextBox _nick = new() { MinWidth = 240, ToolTip = "Chatter name" };
    private readonly ComboBox _duration = new();

    public AddMuteDialog(string initialNick = "") : base("Mute user")
    {
        _nick.Text = initialNick;
        foreach (var (label, _) in ChatLog.MuteDurations) _duration.Items.Add(label);
        _duration.SelectedIndex = 0;
        SetBody(Ui.Form(("Nick:", _nick), ("Duration:", _duration)), Buttons());
        Loaded += (_, _) => _nick.Focus();
    }

    /// <summary>Seconds is null for "Indefinitely".</summary>
    public (string Nick, int? Seconds) Values =>
        (_nick.Text.Trim(), ChatLog.MuteDurations[Math.Max(0, _duration.SelectedIndex)].Seconds);

    protected override bool Validate() => Require(_nick, "Nick");
}
