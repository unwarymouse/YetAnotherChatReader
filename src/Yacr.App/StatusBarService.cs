using System.Windows.Threading;
using Yacr.Core;

namespace Yacr.App;

/// <summary>Status-bar text with optional auto-clear, mirroring
/// QStatusBar.showMessage(message, timeout). Every non-empty message is
/// recorded in the <see cref="StatusHistory"/>.</summary>
public sealed class StatusBarService
{
    private readonly StatusHistory _history;
    private readonly Dispatcher _dispatcher;
    private readonly DispatcherTimer _timer;

    public StatusBarService(StatusHistory history, Dispatcher dispatcher)
    {
        _history = history;
        _dispatcher = dispatcher;
        _timer = new DispatcherTimer(DispatcherPriority.Normal, dispatcher);
        _timer.Tick += (_, _) =>
        {
            _timer.Stop();
            TextChanged?.Invoke("");
        };
    }

    public event Action<string>? TextChanged;

    /// <summary>Show a message. <paramref name="timeoutMs"/> 0 keeps it
    /// until the next message. Safe to call from any thread.</summary>
    public void Show(string message, int timeoutMs = 0)
    {
        if (!_dispatcher.CheckAccess())
        {
            _dispatcher.BeginInvoke(() => Show(message, timeoutMs));
            return;
        }
        _timer.Stop();
        TextChanged?.Invoke(message);
        if (message.Length == 0) return;
        _history.Add(message);
        if (timeoutMs > 0)
        {
            _timer.Interval = TimeSpan.FromMilliseconds(timeoutMs);
            _timer.Start();
        }
    }
}
