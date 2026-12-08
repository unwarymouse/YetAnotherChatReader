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
        using var watcher = new DebouncedFolderWatcher(200);
        watcher.Changed += dirs => { lock (events) events.Add(dirs); };
        watcher.Watch(dir);

        for (int i = 0; i < 4; i++)
        {
            File.WriteAllText(Path.Combine(dir, $"f{i}.onnx"), "x");
            Thread.Sleep(30);
        }

        Assert.True(TestDirs.WaitFor(() => { lock (events) return events.Count >= 1; }, 5000));
        Thread.Sleep(500);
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
}
