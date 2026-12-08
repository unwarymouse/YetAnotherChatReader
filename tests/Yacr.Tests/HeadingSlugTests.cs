using Xunit;
using Yacr.Core.Text;

namespace Yacr.Tests;

public class HeadingSlugTests
{
    [Theory]
    [InlineData("Quick start", "quick-start")]
    [InlineData("Why inline tags?", "why-inline-tags")]
    [InlineData("1. Soundbites — *name*", "1-soundbites--name")]
    [InlineData("4. Speed — *slow* / *fast*", "4-speed--slow--fast")]
    [InlineData("10. Compound tags — *a,b,c*", "10-compound-tags--abc")]
    [InlineData("11. Closing tags — */name*", "11-closing-tags--name")]
    [InlineData("Soundbites + inline tags", "soundbites--inline-tags")]
    [InlineData("Import / Export settings", "import--export-settings")]
    [InlineData("Custom voices, names, mutes", "custom-voices-names-mutes")]
    [InlineData("Chat-driven voice setting (!setvoice / !resetvoice)", "chat-driven-voice-setting-setvoice--resetvoice")]
    [InlineData("  FAQ  ", "faq")]
    [InlineData("snake_case kept", "snake_case-kept")]
    public void Matches_the_github_rule(string heading, string expected)
    {
        Assert.Equal(expected, HeadingSlug.Make(heading));
    }

    [Fact]
    public void Repeated_headings_get_numbered()
    {
        var used = new HashSet<string>();

        Assert.Equal("setup", HeadingSlug.Unique("setup", used));
        Assert.Equal("setup-1", HeadingSlug.Unique("setup", used));
        Assert.Equal("setup-2", HeadingSlug.Unique("setup", used));
        Assert.Equal("other", HeadingSlug.Unique("other", used));
    }
}
