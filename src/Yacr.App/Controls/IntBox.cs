using System.ComponentModel;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;

namespace Yacr.App.Controls;

/// <summary>Whole-number spin box with a range: type a number, click the
/// up/down arrows (hold to repeat), turn the mouse wheel over it, or
/// press Up/Down. Shift steps by ten. A typed in-range number applies at
/// once.</summary>
public sealed class IntBox : UserControl
{
    private readonly int _minimum;
    private readonly int _maximum;
    private int _value;
    private bool _updating;
    private readonly TextBox _text = new();
    private Window? _window;

    public IntBox(int minimum, int maximum, int value)
    {
        _minimum = minimum;
        _maximum = maximum;
        _value = Math.Clamp(value, minimum, maximum);
        Width = 110;
        Focusable = false;

        _text.HorizontalContentAlignment = HorizontalAlignment.Right;
        _text.VerticalContentAlignment = VerticalAlignment.Center;
        _text.Text = _value.ToString(CultureInfo.InvariantCulture);

        var arrows = new Grid { Width = 24, Margin = new Thickness(2, 0, 0, 0) };
        arrows.RowDefinitions.Add(new RowDefinition());
        arrows.RowDefinitions.Add(new RowDefinition());
        var up = Arrow("", "Increase (mouse wheel or Up arrow also work; Shift for ten)", +1);
        var down = Arrow("", "Decrease (mouse wheel or Down arrow also work; Shift for ten)", -1);
        Grid.SetRow(down, 1);
        arrows.Children.Add(up);
        arrows.Children.Add(down);

        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        Grid.SetColumn(arrows, 1);
        grid.Children.Add(_text);
        grid.Children.Add(arrows);
        Content = grid;

        _text.PreviewTextInput += (_, e) => e.Handled = !e.Text.All(char.IsAsciiDigit);
        DataObject.AddPastingHandler(_text, (_, e) =>
        {
            if (e.DataObject.GetData(typeof(string)) is not string s || !s.All(char.IsAsciiDigit))
                e.CancelCommand();
        });
        _text.TextChanged += (_, _) =>
        {
            if (_updating) return;
            if (int.TryParse(_text.Text, NumberStyles.None, CultureInfo.InvariantCulture, out int n)
                && n >= _minimum && n <= _maximum)
                Commit(n, rewriteText: false);
        };
        _text.LostFocus += (_, _) => CommitTyped();
        // Closing the window (Esc, OK by keyboard, the X) does not move
        // focus, so LostFocus never runs: without this a half-typed "50" in
        // a 1-30 box would stay at the "5" applied on the way.
        Loaded += (_, _) =>
        {
            DetachWindow();
            _window = Window.GetWindow(this);
            if (_window != null) _window.Closing += OnWindowClosing;
        };
        Unloaded += (_, _) => DetachWindow();
        _text.PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Up) { Step(+1); e.Handled = true; }
            else if (e.Key == Key.Down) { Step(-1); e.Handled = true; }
            else if (e.Key == Key.Enter) { CommitTyped(); e.Handled = true; }
        };
        // The wheel changes the value instead of scrolling the page behind it.
        PreviewMouseWheel += (_, e) =>
        {
            if (!IsEnabled) return;
            Step(e.Delta > 0 ? +1 : -1);
            e.Handled = true;
        };
    }

    private void OnWindowClosing(object? sender, CancelEventArgs e) => CommitTyped();

    private void DetachWindow()
    {
        if (_window != null) _window.Closing -= OnWindowClosing;
        _window = null;
    }

    private RepeatButton Arrow(string glyph, string tip, int direction)
    {
        var button = new RepeatButton
        {
            Content = new TextBlock
            {
                Text = glyph,
                FontFamily = new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets"),
                FontSize = 11,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
            },
            Padding = new Thickness(0),
            MinWidth = 0,
            MinHeight = 0,
            Focusable = false,
            ToolTip = tip,
            Delay = 400,
            Interval = 60,
        };
        button.Click += (_, _) => Step(direction);
        return button;
    }

    /// <summary>Move by one, or by ten with Shift held.</summary>
    private void Step(int direction)
    {
        CommitTyped();
        int amount = Keyboard.Modifiers.HasFlag(ModifierKeys.Shift) ? 10 : 1;
        Commit((int)Math.Clamp((long)_value + direction * amount, _minimum, _maximum), rewriteText: true);
    }

    /// <summary>Finish typing: an out-of-range number clamps to the range
    /// ("50" in 1-30 is 30, not the "5" applied on the way); text that is
    /// not a number puts the current value back.</summary>
    private void CommitTyped()
    {
        string typed = _text.Text;
        if (long.TryParse(typed, NumberStyles.None, CultureInfo.InvariantCulture, out long n))
            Commit((int)Math.Clamp(n, _minimum, _maximum), rewriteText: true);
        else if (typed.Length > 0 && typed.All(char.IsAsciiDigit))
            Commit(_maximum, rewriteText: true);    // too many digits even for a long: far above the range
        else
            Commit(_value, rewriteText: true);
    }

    public event Action<int>? ValueChanged;

    public int Value
    {
        get => _value;
        set => Commit(value, rewriteText: true);
    }

    private void Commit(int value, bool rewriteText)
    {
        value = Math.Clamp(value, _minimum, _maximum);
        bool changed = value != _value;
        _value = value;
        if (rewriteText && _text.Text != value.ToString(CultureInfo.InvariantCulture))
        {
            _updating = true;
            _text.Text = value.ToString(CultureInfo.InvariantCulture);
            _text.CaretIndex = _text.Text.Length;
            _updating = false;
        }
        if (changed) ValueChanged?.Invoke(value);
    }
}
