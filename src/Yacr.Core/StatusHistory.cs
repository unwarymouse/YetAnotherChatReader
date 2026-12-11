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
        Action<string, string>? handlers;
        lock (_gate)
        {
            _items.Add((ts, message));
            if (_items.Count > MaxHistory)
                _items.RemoveRange(0, _items.Count - MaxHistory);
            // Taken with the item, so a Subscribe either sees the item in
            // its snapshot or gets this notification, never both or neither.
            handlers = NewMessage;
        }
        handlers?.Invoke(ts, message);
    }

    /// <summary>Subscribe <paramref name="handler"/> to <see cref="NewMessage"/>
    /// and return the items so far, as one step: each message is either in
    /// the returned list or passed to the handler, exactly once.</summary>
    public IReadOnlyList<(string Timestamp, string Message)> Subscribe(Action<string, string> handler)
    {
        lock (_gate)
        {
            NewMessage += handler;
            return _items.ToList();
        }
    }

    public void Clear()
    {
        lock (_gate) _items.Clear();
    }
}
