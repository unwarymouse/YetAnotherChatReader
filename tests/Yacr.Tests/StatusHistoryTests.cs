using Xunit;
using Yacr.Core;

namespace Yacr.Tests;

public class StatusHistoryTests
{
    [Fact]
    public void Add_records_and_notifies()
    {
        var h = new StatusHistory();
        (string Ts, string Msg)? seen = null;
        h.NewMessage += (ts, msg) => seen = (ts, msg);

        h.Add("Settings saved.");

        Assert.Equal("Settings saved.", Assert.Single(h.Items).Message);
        Assert.NotNull(seen);
        Assert.Equal("Settings saved.", seen!.Value.Msg);
        Assert.Matches(@"^\d\d:\d\d:\d\d$", seen.Value.Ts);
    }

    [Fact]
    public void Empty_messages_are_ignored()
    {
        var h = new StatusHistory();

        h.Add("");

        Assert.Empty(h.Items);
    }

    [Fact]
    public void History_is_capped()
    {
        var h = new StatusHistory();
        for (int i = 0; i < StatusHistory.MaxHistory + 10; i++) h.Add($"m{i}");

        Assert.Equal(StatusHistory.MaxHistory, h.Items.Count);
        Assert.Equal("m10", h.Items[0].Message);
    }

    [Fact]
    public void Clear_empties_history()
    {
        var h = new StatusHistory();
        h.Add("x");

        h.Clear();

        Assert.Empty(h.Items);
    }
}
