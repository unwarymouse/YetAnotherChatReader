using Xunit;
using Yacr.Core.Chat;

namespace Yacr.Tests;

public class VoicePoolCsvTests
{
    [Fact]
    public void Writes_a_header_and_one_row_per_entry()
    {
        string csv = VoicePoolCsv.Build(new[] { ("Dagoth Ur", "[Piper] dagoth"), ("Zira", "[SAPI] Microsoft Zira") });

        Assert.Equal("shorthand,voice_label\r\nDagoth Ur,[Piper] dagoth\r\nZira,[SAPI] Microsoft Zira\r\n", csv);
    }

    [Fact]
    public void Quotes_fields_that_contain_commas_quotes_or_line_breaks()
    {
        string csv = VoicePoolCsv.Build(new[] { ("a,b", "say \"hi\""), ("plain", "two\nlines") });

        Assert.Equal("shorthand,voice_label\r\n\"a,b\",\"say \"\"hi\"\"\"\r\nplain,\"two\nlines\"\r\n", csv);
    }
}
