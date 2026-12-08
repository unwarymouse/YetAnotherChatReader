using System.Windows;
using System.Windows.Controls;
using Yacr.Core;

namespace Yacr.App.Tabs;

public partial class LogTab : UserControl
{
    private const int MaxChars = 400_000;

    public LogTab()
    {
        InitializeComponent();
        // Subscribe first, so nothing written in between is lost (a line
        // may show twice instead).
        AppLog.TextWritten += OnText;
        LogView.Text = AppLog.Snapshot();
        _length = LogView.Text.Length;
    }

    private int _length;   // LogView.Text.Length, without building the string per append

    private void OnText(string text)
    {
        if (!Dispatcher.CheckAccess())
        {
            Dispatcher.BeginInvoke(() => OnText(text));
            return;
        }
        LogView.AppendText(text);
        _length += text.Length;
        if (_length > MaxChars)
        {
            LogView.Text = LogView.Text[^(MaxChars / 2)..];
            _length = LogView.Text.Length;
        }
        LogView.ScrollToEnd();
    }

    private void OnClear(object sender, RoutedEventArgs e)
    {
        LogView.Clear();
        _length = 0;
    }
}
