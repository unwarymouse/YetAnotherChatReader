using Xunit;
using Yacr.Core.Text;

namespace Yacr.Tests;

public class PythonTemplateTests
{
    private static string Expand(string template, string match = "M")
    {
        Assert.True(PythonTemplate.TryParse(template, out var parsed, out var error), error);
        return parsed!.Expand(match);
    }

    [Theory]
    [InlineData("plain", "plain")]
    [InlineData(@"a\\b", @"a\b")]
    [InlineData(@"a\tb", "a\tb")]
    [InlineData(@"a\nb", "a\nb")]
    [InlineData(@"dot\.", @"dot\.")]          // non-letter escapes keep the backslash
    [InlineData(@"[\g<0>]", "[M]")]           // whole match
    [InlineData(@"\101", "A")]                // octal escape
    [InlineData(@"\0", "\0")]
    [InlineData("$1 stays", "$1 stays")]      // .NET substitution syntax is literal
    public void Valid_templates_expand_like_python(string template, string expected)
    {
        Assert.Equal(expected, Expand(template));
    }

    [Theory]
    [InlineData(@"\9")]        // group reference with no groups
    [InlineData(@"\1")]
    [InlineData(@"\g<1>")]
    [InlineData(@"\g<name>")]
    [InlineData(@"\q")]        // unknown letter escape
    [InlineData(@"trailing\")]
    [InlineData(@"\g<0")]
    public void Invalid_templates_are_rejected(string template)
    {
        Assert.False(PythonTemplate.TryParse(template, out _, out var error));
        Assert.NotEqual("", error);
    }
}
