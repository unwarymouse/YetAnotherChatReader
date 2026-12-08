namespace Yacr.Core;

/// <summary>Timestamped history of status-bar messages (port of the
/// history kept by the Python <c>LoggingStatusBar</c>).</summary>
public sealed class StatusHistory
{
    public const int MaxHistory = 1000;

    private readonly List<(string Timestamp, string Message)> _items = new();
    private readonly object _gate = new();

    /// <summary>(timestamp HH:mm:ss, message)</summary>
    public event Action<string, string>? NewMessage;

    public IReadOnlyList<(string Timestamp, string Message)> Items
    {
        get { lock (_gate) return _items.ToList(); }
    }

    public void Add(string message)
    {
        if (string.IsNullOrEmpty(message)) return;
        var ts = DateTime.Now.ToString("HH':'mm':'ss");
        lock (_gate)
        {
            _items.Add((ts, message));
            if (_items.Count > MaxHistory)
                _items.RemoveRange(0, _items.Count - MaxHistory);
        }
        NewMessage?.Invoke(ts, message);
    }

    public void Clear()
    {
        lock (_gate) _items.Clear();
    }
}
