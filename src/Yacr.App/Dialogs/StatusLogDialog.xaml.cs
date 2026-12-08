using System.Text;
using System.Windows;
using Yacr.Core;

namespace Yacr.App.Dialogs;

/// <summary>Non-modal viewer of the status-bar history; updates live.</summary>
public partial class StatusLogDialog : Window
{
    private readonly StatusHistory _history;

    public StatusLogDialog(StatusHistory history)
    {
        InitializeComponent();
        _history = history;

        var sb = new StringBuilder();
        foreach (var (ts, msg) in history.Items) sb.Append($"[{ts}]  {msg}{Environment.NewLine}");
        LogView.Text = sb.ToString();
        LogView.ScrollToEnd();

        history.NewMessage += OnNewMessage;
        Closed += (_, _) => history.NewMessage -= OnNewMessage;
    }

    private void OnNewMessage(string ts, string msg)
    {
        if (!Dispatcher.CheckAccess())
        {
            Dispatcher.BeginInvoke(() => OnNewMessage(ts, msg));
            return;
        }
        LogView.AppendText($"[{ts}]  {msg}{Environment.NewLine}");
        LogView.ScrollToEnd();
    }

    private void OnClear(object sender, RoutedEventArgs e)
    {
        _history.Clear();
        LogView.Clear();
    }

    private void OnClose(object sender, RoutedEventArgs e) => Close();
}
