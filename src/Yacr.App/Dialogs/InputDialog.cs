using System.Windows;
using System.Windows.Controls;

namespace Yacr.App.Dialogs;

/// <summary>One-line text prompt (stand-in for QInputDialog.getText).</summary>
public sealed class InputDialog : DialogBase
{
    private readonly TextBox _edit = new() { MinWidth = 280 };

    public InputDialog(string title, string label, string initial = "") : base(title)
    {
        _edit.Text = initial;
        SetBody(Ui.Form((label, _edit)), Buttons());
        Loaded += (_, _) =>
        {
            _edit.Focus();
            _edit.SelectAll();
        };
    }

    public string Value => _edit.Text;
}
