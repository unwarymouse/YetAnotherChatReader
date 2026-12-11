using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Yacr.App.Controls;
using Yacr.Core.InlineTags;

namespace Yacr.App.Dialogs;

/// <summary>A combo of names that keeps a saved value no longer in the
/// list (shown as "(missing)"), so editing something else in the dialog
/// does not silently swap it for the first item.</summary>
internal static class SavedChoice
{
    public static void Fill(ComboBox combo, IEnumerable<string> items, string initial)
    {
        int index = -1, i = 0;
        foreach (var item in items)
        {
            combo.Items.Add(item);
            if (index < 0 && initial.Length > 0 && string.Equals(item, initial, StringComparison.OrdinalIgnoreCase))
                index = i;
            i++;
        }
        if (index < 0 && initial.Length > 0)
        {
            combo.Items.Insert(0, new ComboBoxItem { Content = $"(missing) {initial}", Tag = initial });
            index = 0;
        }
        combo.SelectedIndex = index >= 0 ? index : (combo.Items.Count > 0 ? 0 : -1);
    }

    public static string Selected(ComboBox combo) => combo.SelectedItem switch
    {
        ComboBoxItem { Tag: string saved } => saved,
        string item => item,
        _ => "",
    };
}

/// <summary>Why a name typed into an editor can never be triggered from
/// chat, or null when it is fine.</summary>
internal static class TagNames
{
    /// <param name="bare">Used on its own as *name* (soundbites), where an
    /// effect or directive word would win.</param>
    public static string? Problem(string name, bool bare)
    {
        if (name.IndexOfAny(['*', ':', ',']) >= 0)
            return "Names cannot contain * : or , -- chat tags use them as separators.";
        if (name.StartsWith('/')) return "Names cannot start with / -- that closes a tag in chat.";
        if (bare && EffectCatalog.ReservedBareDirectives.Contains(name.ToLowerInvariant()))
            return $"'{name}' is a built-in tag word (an effect or modifier), so *{name}* would never play this.";
        return null;
    }
}

/// <summary>A chatter-typed name mapped to a file from a folder, with an
/// optional pick weight: the Add/Edit dialog for soundbites and music.</summary>
public sealed class NameFileDialog : DialogBase
{
    private readonly TextBox _name = new() { MinWidth = 280 };
    private readonly ComboBox _file = new();
    private readonly IntBox? _weight;

    public NameFileDialog(string title, IReadOnlyList<string> files, string emptyHint, string nameHint,
        string nameTip, string fileTip, string initialName = "", string initialFile = "",
        int? initialWeight = null, string weightTip = "", Func<string, string?>? nameProblem = null) : base(title)
    {
        _nameProblem = nameProblem;
        _name.Text = initialName;
        _name.ToolTip = $"{nameTip}\n\n{nameHint}";
        _file.ToolTip = fileTip;
        SavedChoice.Fill(_file, files, initialFile);

        var rows = new List<(string, FrameworkElement)> { ("Name:", _name), ("File:", _file) };
        if (initialWeight is { } weight)
        {
            _weight = new IntBox(1, 100, Math.Max(1, weight)) { ToolTip = weightTip, HorizontalAlignment = HorizontalAlignment.Left };
            rows.Add(("Weight:", _weight));
        }

        var body = new List<UIElement>();
        if (files.Count == 0)
        {
            body.Add(new TextBlock
            {
                Text = emptyHint,
                Foreground = new SolidColorBrush(Color.FromRgb(0xD9, 0x9C, 0x9C)),
                TextWrapping = TextWrapping.Wrap,
                MaxWidth = 420,
                Margin = new Thickness(0, 0, 0, 10),
            });
            OkButton.IsEnabled = _file.Items.Count > 0;   // a saved, missing file can still be kept
        }
        body.Add(Ui.Form(rows.ToArray()));
        body.Add(Buttons());
        SetBody(body.ToArray());
        Loaded += (_, _) => _name.Focus();
    }

    private readonly Func<string, string?>? _nameProblem;

    public (string Name, string FileName, int Weight) Values =>
        (_name.Text.Trim(), SavedChoice.Selected(_file), _weight?.Value ?? 1);

    protected override bool Validate()
    {
        if (!Require(_name, "Name")) return false;
        if (_nameProblem?.Invoke(Values.Name) is not { } problem) return true;
        MessageBox.Show(this, problem, "Invalid name", MessageBoxButton.OK, MessageBoxImage.Warning);
        _name.Focus();
        _name.SelectAll();
        return false;
    }
}

/// <summary>An alias that redirects to an existing soundbite name.</summary>
public sealed class AliasDialog : DialogBase
{
    private readonly TextBox _alias = new() { MinWidth = 280 };
    private readonly ComboBox _target = new();

    public AliasDialog(string title, IReadOnlyList<string> targets, string initialAlias = "",
        string initialTarget = "") : base(title)
    {
        _alias.Text = initialAlias;
        _alias.ToolTip =
            "Name a chatter types to fire the target soundbite (e.g. farts). Case-insensitive. Each alias " +
            "must be unique within the alias list AND must not match any existing soundbite name (if it " +
            "did, the soundbite would always win and the alias would be unreachable).";
        _target.ToolTip =
            "Soundbite name this alias redirects to. Same lookup as a direct *target* tag or !target " +
            "command -- if the target has multiple entries, the alias picks from the same pool.";
        SavedChoice.Fill(_target, targets, initialTarget);

        var body = new List<UIElement>();
        if (targets.Count == 0)
        {
            body.Add(new TextBlock
            {
                Text = "There are no soundbites in the list yet.\n\nAliases redirect a chatter-typed name to " +
                       "an existing soundbite. Add at least one soundbite first, then come back here to alias it.",
                Foreground = new SolidColorBrush(Color.FromRgb(0xD9, 0x9C, 0x9C)),
                TextWrapping = TextWrapping.Wrap,
                MaxWidth = 420,
                Margin = new Thickness(0, 0, 0, 10),
            });
            OkButton.IsEnabled = _target.Items.Count > 0;
        }
        body.Add(Ui.Form(("Alias name:", _alias), ("Soundbite:", _target)));
        body.Add(Buttons());
        SetBody(body.ToArray());
        Loaded += (_, _) => _alias.Focus();
    }

    public (string Alias, string Target) Values => (_alias.Text.Trim(), SavedChoice.Selected(_target));

    protected override bool Validate()
    {
        if (!Require(_alias, "Alias name")) return false;
        if (TagNames.Problem(Values.Alias, bare: true) is not { } problem) return true;
        MessageBox.Show(this, problem, "Invalid alias", MessageBoxButton.OK, MessageBoxImage.Warning);
        _alias.Focus();
        _alias.SelectAll();
        return false;
    }
}

/// <summary>An inline preset macro: a name and the tag body it expands to.</summary>
public sealed class PresetDialog : DialogBase
{
    private readonly TextBox _name = new() { MinWidth = 340 };
    private readonly TextBox _body = new() { MinWidth = 340, MaxLength = PresetsController.BodyMaxLength };

    public PresetDialog(string title, string initialName = "", string initialBody = "") : base(title)
    {
        _name.Text = initialName;
        _name.ToolTip =
            "e.g. hype\n\nAlphanumeric + underscore only. Case-insensitive on lookup. Each name must be " +
            "unique within the preset list.";
        _body.Text = initialBody;
        _body.ToolTip =
            "Comma-separated list of inline directives -- exactly the syntax that goes between asterisks " +
            "in chat. Examples:\n    voice:announcer,fast,megaphone\n    voice:demon,cave,slow\n" +
            "    radio,pitch:low\n    pause:1.5\nSoundbite names work too (e.g. 'volume:50,fart').\n\n" +
            "No asterisks allowed -- the body gets wrapped in asterisks during expansion.";

        var hint = Ui.Hint(
            "An inline preset macro. Chatters type *preset:<name>* and the body text gets expanded inline " +
            "as a compound tag.\n\nExample: name hype with body voice:announcer,fast,megaphone -- typing " +
            "*preset:hype* in chat behaves identically to typing *voice:announcer,fast,megaphone*.\n\n" +
            "Names are case-insensitive. Bodies cannot contain asterisks.");
        hint.MaxWidth = 460;
        SetBody(hint, Ui.Form(("Name:", _name), ("Body:", _body)), Buttons());
        Loaded += (_, _) => _name.Focus();
    }

    public (string Name, string Body) Values => (_name.Text.Trim(), _body.Text.Trim());

    protected override bool Validate()
    {
        var (name, body) = Values;
        if (!PresetsController.ValidateName(name))
        {
            MessageBox.Show(this,
                "Name must be alphanumeric (letters, digits, underscore). No spaces, asterisks, or colons.",
                "Invalid name", MessageBoxButton.OK, MessageBoxImage.Warning);
            _name.Focus();
            _name.SelectAll();
            return false;
        }
        if (!PresetsController.ValidateBody(body))
        {
            MessageBox.Show(this,
                $"Body must be non-empty, contain no asterisks, and be under {PresetsController.BodyMaxLength} characters.",
                "Invalid body", MessageBoxButton.OK, MessageBoxImage.Warning);
            _body.Focus();
            return false;
        }
        return true;
    }
}
