namespace Yacr.Core;

/// <summary>Watches folders and raises one <see cref="Changed"/> event
/// per burst of file activity. Copying a large voice file produces many
/// write notifications; each one restarts the debounce timer, so the
/// event fires once the copy has settled.</summary>
public sealed class DebouncedFolderWatcher : IDisposable
{
    private readonly int _debounceMs;
    private readonly List<FileSystemWatcher> _watchers = new();
    private readonly HashSet<string> _pending = new(StringComparer.OrdinalIgnoreCase);
    private readonly object _gate = new();
    private readonly Timer _timer;
    private readonly HashSet<FileSystemWatcher> _rearming = new();   // one retry loop each
    private readonly HashSet<FileSystemWatcher> _enabling = new();   // inside TryEnable
    private readonly HashSet<FileSystemWatcher> _enableFailed = new();
    private bool _disposed;

    public DebouncedFolderWatcher(int debounceMs = 500)
    {
        _debounceMs = debounceMs;
        _timer = new Timer(_ => Fire(), null, Timeout.Infinite, Timeout.Infinite);
    }

    /// <summary>The watched directories that changed in this burst.</summary>
    public event Action<IReadOnlyCollection<string>>? Changed;

    public void Watch(string dir, bool recursive = false)
    {
        if (!Directory.Exists(dir)) return;
        lock (_gate)
        {
            if (_disposed) return;
        }
        var watcher = new FileSystemWatcher(dir)
        {
            IncludeSubdirectories = recursive,
            NotifyFilter = NotifyFilters.FileName | NotifyFilters.DirectoryName
                           | NotifyFilters.LastWrite | NotifyFilters.Size,
        };
        watcher.Created += (_, _) => Touch(dir);
        watcher.Deleted += (_, _) => Touch(dir);
        watcher.Changed += (_, _) => Touch(dir);
        watcher.Renamed += (_, _) => Touch(dir);
        // Overflowed buffer, or the folder went away: changes may have been
        // missed, so report one, and start watching again.
        watcher.Error += (_, e) =>
        {
            lock (_gate)
            {
                // Raised from inside our own EnableRaisingEvents = true (a
                // drive that cannot report changes fails at once, on this
                // thread): TryEnable reports it. Turning the watcher back on
                // from here would fail again and recurse without end.
                if (_enabling.Contains(watcher))
                {
                    _enableFailed.Add(watcher);
                    return;
                }
            }
            AppLog.Warn($"Folder watch interrupted for {dir}: {e.GetException().Message}");
            Touch(dir);
            Rearm(watcher, dir);
        };
        lock (_gate)
        {
            if (_disposed)
            {
                watcher.Dispose();
                return;
            }
            bool enabled;
            try
            {
                enabled = TryEnable(watcher);
            }
            catch
            {
                watcher.Dispose();
                throw;
            }
            _watchers.Add(watcher);
            if (enabled) return;
            AppLog.Warn($"Folder {dir} cannot be watched for changes; trying again every few seconds.");
            _rearming.Add(watcher);
        }
        ScheduleRearm(watcher, dir);
    }

    /// <summary>Turn <paramref name="watcher"/> on; false (and left off)
    /// when its Error event fired inside the call. Call under the gate.</summary>
    private bool TryEnable(FileSystemWatcher watcher)
    {
        _enabling.Add(watcher);
        try
        {
            watcher.EnableRaisingEvents = true;
        }
        finally
        {
            _enabling.Remove(watcher);
        }
        if (!_enableFailed.Remove(watcher)) return true;
        watcher.EnableRaisingEvents = false;
        return false;
    }

    /// <summary>Turn a failed watcher back on, trying again every few
    /// seconds while its folder is missing or cannot be watched. The folder is reported changed
    /// once more when it comes back.</summary>
    private void Rearm(FileSystemWatcher watcher, string dir, bool retrying = false)
    {
        lock (_gate)
        {
            if (_disposed) return;
            if (!retrying && _rearming.Contains(watcher)) return;   // a retry loop is already running
            try
            {
                watcher.EnableRaisingEvents = false;
                if (Directory.Exists(dir) && TryEnable(watcher))
                {
                    _rearming.Remove(watcher);
                    if (retrying) Touch(dir);
                    return;
                }
            }
            catch (Exception ex) when (ex is IOException or ArgumentException or UnauthorizedAccessException)
            {
                // Folder not usable yet: try again below.
            }
            _rearming.Add(watcher);
        }
        ScheduleRearm(watcher, dir);
    }

    private void ScheduleRearm(FileSystemWatcher watcher, string dir) =>
        _ = Task.Delay(RearmRetryMs).ContinueWith(_ => Rearm(watcher, dir, retrying: true), TaskScheduler.Default);

    private const int RearmRetryMs = 5000;

    private void Touch(string dir)
    {
        lock (_gate)
        {
            if (_disposed) return;
            _pending.Add(dir);
            _timer.Change(_debounceMs, Timeout.Infinite);
        }
    }

    private void Fire()
    {
        string[] dirs;
        lock (_gate)
        {
            if (_disposed || _pending.Count == 0) return;
            dirs = _pending.ToArray();
            _pending.Clear();
        }
        Changed?.Invoke(dirs);
    }

    public void Dispose()
    {
        lock (_gate)
        {
            if (_disposed) return;
            _disposed = true;
            foreach (var w in _watchers) w.Dispose();
            _watchers.Clear();
        }
        _timer.Dispose();
    }
}
