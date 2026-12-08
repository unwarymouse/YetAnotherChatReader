using System.Windows.Controls;
using System.Windows.Input;

namespace Yacr.App.Controls;

/// <summary>Captures one key combination when a key is pressed while it
/// has focus (stand-in for QKeySequenceEdit).</summary>
public sealed class HotkeyBox : TextBox
{
    public HotkeyBox()
    {
        IsReadOnly = true;
        Width = 180;
        // A subclass does not pick up the theme's implicit TextBox style.
        SetResourceReference(StyleProperty, typeof(TextBox));
        PreviewKeyDown += OnPreviewKeyDown;
    }

    public event Action<string>? HotkeyChanged;

    public string HotkeyText
    {
        get => Text;
        set => Text = value;
    }

    public new void Clear()
    {
        if (Text.Length == 0) return;
        Text = "";
        HotkeyChanged?.Invoke("");
    }

    private void OnPreviewKeyDown(object sender, KeyEventArgs e)
    {
        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        if (key == Key.Tab) return;                         // keep keyboard navigation
        if (Yacr.App.HotkeyText.IsModifierKey(key)) return; // wait for the real key
        var modifiers = Keyboard.Modifiers;
        // Esc and Enter keep closing the dialog: as global hotkeys they
        // would be taken from every other program.
        if (modifiers == ModifierKeys.None && key is Key.Escape or Key.Enter) return;
        e.Handled = true;
        if (modifiers == ModifierKeys.None && key is Key.Back or Key.Delete)
        {
            Clear();
            return;
        }
        // A key that types something needs Ctrl, Alt or Win, or it could no
        // longer be typed anywhere.
        if ((modifiers & ~ModifierKeys.Shift) == ModifierKeys.None && !Yacr.App.HotkeyText.IsStandaloneKey(key))
            return;
        string text = Yacr.App.HotkeyText.Format(modifiers, key);
        if (text == Text) return;
        Text = text;
        HotkeyChanged?.Invoke(text);
    }
}
