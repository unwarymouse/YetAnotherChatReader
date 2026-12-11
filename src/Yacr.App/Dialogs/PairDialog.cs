using System.Windows.Controls;

namespace Yacr.App.Dialogs;

/// <summary>Two text fields: the Add/Edit dialog for word replacements,
/// name replacements and pronunciations.</summary>
public sealed class PairDialog : DialogBase
{
    private readonly TextBox _find = new() { MinWidth = 280 };
    private readonly TextBox _replace = new() { MinWidth = 280 };

    public PairDialog(
        string title = "Add replacer",
        string initialFind = "",
        string initialReplace = "",
        string findLabel = "Word to replace:",
        string findHint = "e.g. cool",
        string replaceLabel = "Replacement word:",
        string replaceHint = "e.g. lame") : base(title)
    {
        _findLabel = findLabel.TrimEnd(':');
        _find.Text = initialFind;
        _find.ToolTip = findHint;
        _replace.Text = initialReplace;
        _replace.ToolTip = replaceHint;
        SetBody(Ui.Form((findLabel, _find), (replaceLabel, _replace)), Buttons());
        Loaded += (_, _) => _find.Focus();
    }

    private readonly string _findLabel;

    public (string Find, string Replace) Values => (_find.Text.Trim(), _replace.Text.Trim());

    // The replacement may be blank (say nothing); the word may not.
    protected override bool Validate() => Require(_find, _findLabel);
}
