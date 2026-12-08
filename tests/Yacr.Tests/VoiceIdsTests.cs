using Xunit;
using Yacr.Core.Voices;

namespace Yacr.Tests;

public class VoiceIdsTests
{
    [Theory]
    [InlineData("piper:en_US-x.onnx", "piper", "en_US-x.onnx")]
    [InlineData("SAPI:Microsoft David Desktop", "sapi", "Microsoft David Desktop")]
    [InlineData("bare-file.onnx", "piper", "bare-file.onnx")]
    [InlineData("", "piper", "")]
    [InlineData(null, "piper", "")]
    [InlineData("sapi:Name: With Colon", "sapi", "Name: With Colon")]
    public void Parse_splits_kind_and_id(string? input, string kind, string id)
    {
        Assert.Equal((kind, id), VoiceIds.Parse(input));
    }

    [Fact]
    public void Make_and_FullId_agree()
    {
        var v = new VoiceInfo("sapi", "Zira", "[SAPI] Zira");

        Assert.Equal("sapi:Zira", VoiceIds.Make("sapi", "Zira"));
        Assert.Equal("sapi:Zira", v.FullId);
    }
}
