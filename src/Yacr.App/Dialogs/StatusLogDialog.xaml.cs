using System.Text;
using System.Windows;
using Yacr.Core;

namespace Yacr.App.Dialogs;

/// <summary>Non-modal viewer of the status-bar history; updates live.</summary>
public partial class StatusLogDialog : Window
{
    private readonly StatusHistory _history;
    // Length of each shown entry, oldest first, so the view keeps the same
    // number of entries as the history does (StatusHistory.MaxHistory).
    private readonly Queue<int> _entryLengths = new();
    private WindowState _restoreState = WindowState.Normal;

    public StatusLogDialog(StatusHistory history)
    {
        InitializeComponent();
        _history = history;

        // One step, so a message added meanwhile is shown exactly once.
        var items = history.Subscribe(OnNewMessage);
        Closed += (_, _) => history.NewMessage -= OnNewMessage;

        var sb = new StringBuilder();
        foreach (var (ts, msg) in items)
        {
            string entry = Entry(ts, msg);
            sb.Append(entry);
            _entryLengths.Enqueue(entry.Length);
        }
        LogView.Text = sb.ToString();
        LogView.ScrollToEnd();

        StateChanged += (_, _) =>
        {
            if (WindowState != WindowState.Minimized) _restoreState = WindowState;
        };
    }

    /// <summary>Show the open log again: un-minimize it (Activate alone
    /// leaves a minimized window on the taskbar) and focus it.</summary>
    public void BringToFront()
    {
        if (WindowState == WindowState.Minimized) WindowState = _restoreState;
        Activate();
    }

    private static string Entry(string ts, string msg) => $"[{ts}]  {msg}{Environment.NewLine}";

    private void OnNewMessage(string ts, string msg)
    {
        if (!Dispatcher.CheckAccess())
        {
            Dispatcher.BeginInvoke(() => OnNewMessage(ts, msg));
            return;
        }
        string entry = Entry(ts, msg);
        LogView.AppendText(entry);
        _entryLengths.Enqueue(entry.Length);
        if (_entryLengths.Count > StatusHistory.MaxHistory) RemoveOldest(_entryLengths.Dequeue());
        LogView.ScrollToEnd();
    }

    /// <summary>Drop the first <paramref name="length"/> characters, keeping
    /// any selection the user made on the text that stays.</summary>
    private void RemoveOldest(int length)
    {
        int start = LogView.SelectionStart;
        int end = start + LogView.SelectionLength;
        LogView.Select(0, length);
        LogView.SelectedText = "";
        start = Math.Max(0, start - length);
        end = Math.Max(0, end - length);
        LogView.Select(start, end - start);
    }

    private void OnClear(object sender, RoutedEventArgs e)
    {
        _history.Clear();
        LogView.Clear();
        _entryLengths.Clear();
    }

    private void OnClose(object sender, RoutedEventArgs e) => Close();
}
