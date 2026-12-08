using System.Globalization;
using System.Text.Json;
using Xunit;
using Yacr.Audio.Edge;

namespace Yacr.Tests;

public class EdgeGoldenTests
{
    private static readonly JsonElement Golden = Load();

    private static JsonElement Load()
    {
        var path = Path.Combine(AppContext.BaseDirectory, "Data", "edge_golden.json");
        using var doc = JsonDocument.Parse(File.ReadAllText(path));
        return doc.RootElement.Clone();
    }

    [Fact]
    public void Constants_match_edge_tts()
    {
        var c = Golden.GetProperty("constants");
        Assert.True(c.GetProperty("wss_url").GetString() == EdgeProtocol.WssUrl, "WssUrl");
        Assert.True(c.GetProperty("voice_list").GetString() == EdgeProtocol.VoiceListUrl, "VoiceListUrl");
        Assert.True(c.GetProperty("sec_ms_gec_version").GetString() == EdgeProtocol.SecMsGecVersion, "SecMsGecVersion");

        // The WebSocket client writes Sec-WebSocket-Version itself.
        var wss = c.GetProperty("wss_headers").EnumerateObject()
            .Where(p => p.Name != "Sec-WebSocket-Version").ToDictionary(p => p.Name, p => p.Value.GetString()!);
        Assert.Equal(wss.OrderBy(kv => kv.Key), EdgeProtocol.WssHeaders.OrderBy(kv => kv.Key));
        var voice = c.GetProperty("voice_headers").EnumerateObject().ToDictionary(p => p.Name, p => p.Value.GetString()!);
        Assert.Equal(voice.OrderBy(kv => kv.Key), EdgeProtocol.VoiceHeaders.OrderBy(kv => kv.Key));
    }

    [Fact]
    public void Request_tokens_match_edge_tts()
    {
        foreach (var c in Golden.GetProperty("tokens").EnumerateArray())
        {
            double unix = double.Parse(c[0].GetString()!, CultureInfo.InvariantCulture);
            Assert.True(c[1].GetString() == EdgeDrm.GenerateSecMsGec(unix), $"token for {c[0].GetString()}");
        }
    }

    [Fact]
    public void Token_hash_matches_edge_tts_for_any_input_length()
    {
        foreach (var c in Golden.GetProperty("hashes").EnumerateArray())
        {
            byte[] data = Convert.FromHexString(c[0].GetString()!);
            var (cs64, sha) = EdgeDrm.TokenHash(data);
            Assert.True(c[1][0].GetString() == cs64, $"cs64 for {data.Length} bytes");
            Assert.True(c[1][1].GetString() == sha, $"sha for {data.Length} bytes");
        }
    }

    [Fact]
    public void Voice_names_convert_like_edge_tts()
    {
        foreach (var c in Golden.GetProperty("voice_names").EnumerateArray())
            Assert.Equal(c[1].GetString(), EdgeProtocol.ServerVoiceName(c[0].GetString()!));
    }

    [Fact]
    public void Text_is_cleaned_and_split_like_edge_tts()
    {
        foreach (var c in Golden.GetProperty("clean").EnumerateArray())
            Assert.Equal(c[1].GetString(), EdgeProtocol.CleanText(c[0].GetString()!));

        var failures = new List<string>();
        foreach (var c in Golden.GetProperty("split").EnumerateArray())
        {
            string text = c[0].GetString()!;
            int limit = c[1].GetInt32();
            var expected = c[2].EnumerateArray().Select(e => e.GetString()!).ToList();
            var actual = EdgeProtocol.SplitText(text, limit);
            if (!expected.SequenceEqual(actual))
                failures.Add($"{GoldenData.Show(text)} @ {limit}: [{string.Join(" | ", actual)}] expected [{string.Join(" | ", expected)}]");
        }
        Assert.True(failures.Count == 0, string.Join("\n", failures));
    }

    [Fact]
    public void Rates_and_messages_match()
    {
        foreach (var c in Golden.GetProperty("rates").EnumerateArray())
            Assert.Equal(c[1].GetString(), EdgeProtocol.SliderToRate(c[0].GetInt32()));

        const string voice = "Microsoft Server Speech Text to Speech Voice (en-US, AvaNeural)";
        Assert.Equal(Golden.GetProperty("ssml").GetString(), EdgeProtocol.MakeSsml(voice, "+25%", "hello &amp; goodbye"));
        Assert.Equal(Golden.GetProperty("ssml_message").GetString(), EdgeProtocol.SsmlMessage("0123abcd",
            EdgeProtocol.DateToString(new DateTime(2026, 11, 26, 2, 3, 4, DateTimeKind.Utc)),
            EdgeProtocol.MakeSsml(voice, "+25%", "hi")));
    }

    [Fact]
    public void Speech_config_message_has_the_expected_shape()
    {
        string message = EdgeProtocol.SpeechConfigMessage("STAMP");

        Assert.StartsWith("X-Timestamp:STAMP\r\nContent-Type:application/json; charset=utf-8\r\nPath:speech.config\r\n\r\n", message);
        Assert.EndsWith("\r\n", message);
        using var json = JsonDocument.Parse(message[(message.IndexOf("\r\n\r\n", StringComparison.Ordinal) + 4)..]);
        var audio = json.RootElement.GetProperty("context").GetProperty("synthesis").GetProperty("audio");
        Assert.Equal("audio-24khz-48kbitrate-mono-mp3", audio.GetProperty("outputFormat").GetString());
        Assert.Equal("true", audio.GetProperty("metadataoptions").GetProperty("sentenceBoundaryEnabled").GetString());
        Assert.Equal("false", audio.GetProperty("metadataoptions").GetProperty("wordBoundaryEnabled").GetString());
    }

    [Fact]
    public void Frames_parse_like_edge_tts()
    {
        foreach (var c in Golden.GetProperty("text_frames").EnumerateArray())
        {
            var headers = EdgeProtocol.ParseHeaders(c[0].GetString()!);
            foreach (var expected in c[1].EnumerateObject())
                Assert.Equal(expected.Value.GetString(), headers[expected.Name]);
        }
        foreach (var c in Golden.GetProperty("binary_frames").EnumerateArray())
        {
            byte[] frame = Convert.FromHexString(c[0].GetString()!);
            byte[] data = EdgeProtocol.ParseAudioFrame(frame, out var headers);
            Assert.Equal(c[2].GetString(), Convert.ToHexString(data).ToLowerInvariant());
            // edge-tts leaves the two length bytes on the first header name; skip that one.
            foreach (var expected in c[1].EnumerateObject().Where(p => !p.Name.StartsWith('\0')))
                Assert.Equal(expected.Value.GetString(), headers[expected.Name]);
        }
    }

    [Fact]
    public void Audio_frames_are_validated()
    {
        static byte[] Frame(string headers, byte[] data)
        {
            byte[] block = System.Text.Encoding.ASCII.GetBytes(headers + "\r\n");
            return new[] { (byte)(block.Length >> 8), (byte)block.Length }.Concat(block).Concat(data).ToArray();
        }

        Assert.Equal(new byte[] { 1, 2 }, EdgeProtocol.AudioFromFrame(Frame("X-RequestId:a\r\nPath:audio\r\nContent-Type:audio/mpeg", new byte[] { 1, 2 })));
        Assert.Null(EdgeProtocol.AudioFromFrame(Frame("X-RequestId:a\r\nPath:audio", Array.Empty<byte>())));   // end marker
        Assert.Throws<InvalidDataException>(() => EdgeProtocol.AudioFromFrame(new byte[] { 0 }));
        Assert.Throws<InvalidDataException>(() => EdgeProtocol.AudioFromFrame(new byte[] { 0, 99, 1 }));
        Assert.Throws<InvalidDataException>(() => EdgeProtocol.AudioFromFrame(Frame("X-RequestId:a\r\nPath:other", new byte[] { 1 })));
        Assert.Throws<InvalidDataException>(() => EdgeProtocol.AudioFromFrame(Frame("X-RequestId:a\r\nPath:audio\r\nContent-Type:audio/wav", new byte[] { 1 })));
        Assert.Throws<InvalidDataException>(() => EdgeProtocol.AudioFromFrame(Frame("X-RequestId:a\r\nPath:audio", new byte[] { 1 })));
        Assert.Throws<InvalidDataException>(() => EdgeProtocol.AudioFromFrame(Frame("X-RequestId:a\r\nPath:audio\r\nContent-Type:audio/mpeg", Array.Empty<byte>())));
    }
}
