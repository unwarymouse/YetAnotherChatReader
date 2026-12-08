using Xunit;
using Yacr.Core;

namespace Yacr.Tests;

public class AppLogTests
{
    [Fact]
    public void Info_raises_TextWritten_with_level_and_newline()
    {
        var seen = new List<string>();
        void Handler(string t) { lock (seen) seen.Add(t); }
        AppLog.TextWritten += Handler;
        try
        {
            AppLog.Info("hello-applog-test");
        }
        finally
        {
            AppLog.TextWritten -= Handler;
        }

        var line = Assert.Single(seen, t => t.Contains("hello-applog-test"));
        Assert.Contains("[INFO] hello-applog-test", line);
        Assert.EndsWith(Environment.NewLine, line);
    }

    [Fact]
    public void Snapshot_contains_earlier_output()
    {
        AppLog.Warn("snapshot-marker-123");

        Assert.Contains("[WARN] snapshot-marker-123", AppLog.Snapshot());
    }

    [Fact]
    public void Writer_forwards_text()
    {
        using var writer = new AppLogWriter();
        writer.Write("writer-marker-456");

        Assert.Contains("writer-marker-456", AppLog.Snapshot());
    }
}
