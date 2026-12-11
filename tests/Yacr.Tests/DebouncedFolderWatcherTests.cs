using System.Reflection;
using Xunit;
using Yacr.Core;

namespace Yacr.Tests;

public class DebouncedFolderWatcherTests
{
    [Fact]
    public void A_burst_of_file_changes_raises_one_event()
    {
        var dir = TestDirs.NewTempDir();
        var events = new List<IReadOnlyCollection<string>>();
        // The quiet period is far longer than the gaps between writes: a
        // busy test run (parallel classes, a starved thread pool) can delay
        // a 30 ms sleep or a change notification by a few hundred ms, which
        // split the burst in two with a 200 ms period.
        using var watcher = new DebouncedFolderWatcher(1000);
        watcher.Changed += dirs => { lock (events) events.Add(dirs); };
        watcher.Watch(dir);

        for (int i = 0; i < 4; i++)
        {
            File.WriteAllText(Path.Combine(dir, $"f{i}.onnx"), "x");
            Thread.Sleep(30);
        }

        Assert.True(TestDirs.WaitFor(() => { lock (events) return events.Count >= 1; }, 5000));
        Thread.Sleep(1500);
        lock (events)
        {
            Assert.Single(events);
            Assert.Equal(dir, Assert.Single(events[0]));
        }
    }

    [Fact]
    public void Recursive_watch_sees_subfolder_changes()
    {
        var dir = TestDirs.NewTempDir();
        var sub = Path.Combine(dir, "sub");
        Directory.CreateDirectory(sub);
        int count = 0;
        using var watcher = new DebouncedFolderWatcher(100);
        watcher.Changed += _ => Interlocked.Increment(ref count);
        watcher.Watch(dir, recursive: true);

        File.WriteAllText(Path.Combine(sub, "voice.onnx"), "x");

        Assert.True(TestDirs.WaitFor(() => count >= 1, 5000));
    }

    [Fact]
    public void Watching_a_missing_folder_is_a_no_op()
    {
        using var watcher = new DebouncedFolderWatcher(100);

        watcher.Watch(Path.Combine(TestDirs.NewTempDir(), "missing"));
    }

    // A drive that cannot report changes makes FileSystemWatcher raise its
    // Error event synchronously, inside EnableRaisingEvents = true. The
    // error handler turned the watcher back on from inside that event, which
    // failed and raised Error again: unbounded recursion and a stack overflow.
    [Fact]
    public void A_folder_that_cannot_be_watched_again_does_not_recurse_on_error()
    {
        var dir = TestDirs.NewTempDir();
        int changes = 0;
        using var watcher = new DebouncedFolderWatcher(50);
        watcher.Changed += _ => Interlocked.Increment(ref changes);
        watcher.Watch(dir);
        var inner = Assert.Single((List<FileSystemWatcher>)typeof(DebouncedFolderWatcher)
            .GetField("_watchers", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(watcher)!);
        // An invalid filter makes the next ReadDirectoryChangesW call fail at once.
        typeof(FileSystemWatcher).GetField("_notifyFilters", BindingFlags.NonPublic | BindingFlags.Instance)!
            .SetValue(inner, (NotifyFilters)0);

        typeof(FileSystemWatcher).GetMethod("OnError", BindingFlags.NonPublic | BindingFlags.Instance)!
            .Invoke(inner, new object[] { new ErrorEventArgs(new InternalBufferOverflowException()) });

        Assert.True(TestDirs.WaitFor(() => Volatile.Read(ref changes) >= 1, 5000));
        Assert.False(inner.EnableRaisingEvents);   // left off, to be tried again later
    }
}
