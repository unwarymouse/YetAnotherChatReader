using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace Yacr.Audio.Edge;

/// <summary>The wire format of the Edge read-aloud service, ported from
/// edge-tts 7.3.1 (<c>constants.py</c>, <c>communicate.py</c>,
/// <c>data_classes.py</c>). No network code here.</summary>
public static partial class EdgeProtocol
{
    public const string TrustedClientToken = "6A5AA1D4EAFF4E9FB37E23D68491D6F4";
    private const string BaseUrl = "speech.platform.bing.com/consumer/speech/synthesize/readaloud";
    public const string WssUrl = $"wss://{BaseUrl}/edge/v1?TrustedClientToken={TrustedClientToken}";
    public const string VoiceListUrl = $"https://{BaseUrl}/voices/list?trustedclienttoken={TrustedClientToken}";

    private const string ChromiumFullVersion = "143.0.3650.75";
    private const string ChromiumMajorVersion = "143";
    public const string SecMsGecVersion = $"2-{ChromiumFullVersion}";
    public const string OutputFormat = "audio-24khz-48kbitrate-mono-mp3";

    /// <summary>The service rejects SSML messages with more text than this.</summary>
    public const int MaxChunkBytes = 4096;

    private const string UserAgent =
        "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) " +
        $"Chrome/{ChromiumMajorVersion}.0.0.0 Safari/537.36 Edg/{ChromiumMajorVersion}.0.0.0";

    private static readonly Dictionary<string, string> BaseHeaders = new()
    {
        ["User-Agent"] = UserAgent,
        ["Accept-Encoding"] = "gzip, deflate, br, zstd",
        ["Accept-Language"] = "en-US,en;q=0.9",
    };

    /// <summary>Headers for the synthesis WebSocket handshake.</summary>
    public static readonly IReadOnlyDictionary<string, string> WssHeaders = new Dictionary<string, string>(BaseHeaders)
    {
        ["Pragma"] = "no-cache",
        ["Cache-Control"] = "no-cache",
        ["Origin"] = "chrome-extension://jdiccldimpdaibmpdkjnbmckianbfold",
    };

    /// <summary>Headers for the voice-list request.</summary>
    public static readonly IReadOnlyDictionary<string, string> VoiceHeaders = new Dictionary<string, string>(BaseHeaders)
    {
        ["Authority"] = "speech.platform.bing.com",
        ["Sec-CH-UA"] = $"\" Not;A Brand\";v=\"99\", \"Microsoft Edge\";v=\"{ChromiumMajorVersion}\", " +
                        $"\"Chromium\";v=\"{ChromiumMajorVersion}\"",
        ["Sec-CH-UA-Mobile"] = "?0",
        ["Accept"] = "*/*",
        ["Sec-Fetch-Site"] = "none",
        ["Sec-Fetch-Mode"] = "cors",
        ["Sec-Fetch-Dest"] = "empty",
    };

    [GeneratedRegex(@"^([a-z]{2,})-([A-Z]{2,})-(.+Neural)$")]
    private static partial Regex ShortNameRegex();

    [GeneratedRegex(@"^Microsoft Server Speech Text to Speech Voice \(.+,.+\)$")]
    private static partial Regex ServerNameRegex();

    // ---- Voices and rate -------------------------------------------------

    /// <summary>Turn a short name (<c>en-US-AvaNeural</c>) into the name
    /// the service addresses the voice by; null when the name has neither
    /// form and so cannot be used.</summary>
    public static string? ServerVoiceName(string voice)
    {
        var match = ShortNameRegex().Match(voice);
        if (match.Success)
        {
            string lang = match.Groups[1].Value;
            string region = match.Groups[2].Value;
            string name = match.Groups[3].Value;
            int dash = name.IndexOf('-');
            if (dash != -1)
            {
                region = $"{region}-{name[..dash]}";
                name = name[(dash + 1)..];
            }
            voice = $"Microsoft Server Speech Text to Speech Voice ({lang}-{region}, {name})";
        }
        return ServerNameRegex().IsMatch(voice) ? voice : null;
    }

    /// <summary>Map the 50..200 slider (100 = normal) to a rate such as
    /// <c>+0%</c>, <c>-50%</c>, <c>+100%</c>.</summary>
    public static string SliderToRate(int sliderValue)
    {
        int percent = sliderValue - 100;
        return (percent >= 0 ? "+" : "") + percent.ToString(CultureInfo.InvariantCulture) + "%";
    }

    // ---- Text ------------------------------------------------------------

    /// <summary>Blank out the control characters the service rejects,
    /// then XML-escape.</summary>
    public static string CleanText(string text)
    {
        var sb = new StringBuilder(text.Length + 16);
        foreach (char c in text)
        {
            bool incompatible = c <= 8 || c is (char)11 or (char)12 || (c >= 14 && c <= 31);
            switch (incompatible ? ' ' : c)
            {
                case '&': sb.Append("&amp;"); break;
                case '<': sb.Append("&lt;"); break;
                case '>': sb.Append("&gt;"); break;
                case var other: sb.Append(other); break;
            }
        }
        return sb.ToString();
    }

    private static bool IsAsciiSpace(byte b) => b is (byte)' ' or (byte)'\t' or (byte)'\n' or (byte)'\r' or 0x0B or 0x0C;

    private static string TrimmedText(ReadOnlySpan<byte> bytes)
    {
        int start = 0, end = bytes.Length;
        while (start < end && IsAsciiSpace(bytes[start])) start++;
        while (end > start && IsAsciiSpace(bytes[end - 1])) end--;
        return Encoding.UTF8.GetString(bytes[start..end]);
    }

    /// <summary>Clean <paramref name="text"/> and cut it into pieces of at
    /// most <paramref name="maxBytes"/> UTF-8 bytes, preferring to cut at
    /// a line break, else a space, and never inside an XML entity. A
    /// piece with nowhere to cut stays whole.</summary>
    public static List<string> SplitText(string text, int maxBytes = MaxChunkBytes)
    {
        if (maxBytes <= 0) throw new ArgumentOutOfRangeException(nameof(maxBytes));
        var chunks = new List<string>();
        ReadOnlySpan<byte> rest = Encoding.UTF8.GetBytes(CleanText(text));

        while (rest.Length > maxBytes)
        {
            var window = rest[..maxBytes];
            int splitAt = window.LastIndexOf((byte)'\n');
            if (splitAt < 0) splitAt = window.LastIndexOf((byte)' ');
            if (splitAt < 0) splitAt = rest.Length;              // no break in reach: take it all

            // Do not cut between an "&" and its ";".
            while (splitAt > 0)
            {
                int ampersand = rest[..splitAt].LastIndexOf((byte)'&');
                if (ampersand < 0 || rest[ampersand..splitAt].IndexOf((byte)';') >= 0) break;
                splitAt = ampersand;
            }

            string chunk = TrimmedText(rest[..splitAt]);
            if (chunk.Length > 0) chunks.Add(chunk);
            rest = rest[(splitAt > 0 ? splitAt : 1)..];
        }

        string last = TrimmedText(rest);
        if (last.Length > 0) chunks.Add(last);
        return chunks;
    }

    // ---- Messages we send ------------------------------------------------

    public static string MakeSsml(string serverVoiceName, string rate, string escapedText) =>
        "<speak version='1.0' xmlns='http://www.w3.org/2001/10/synthesis' xml:lang='en-US'>" +
        $"<voice name='{serverVoiceName}'>" +
        $"<prosody pitch='+0Hz' rate='{rate}' volume='+0%'>" +
        escapedText +
        "</prosody></voice></speak>";

    /// <summary>JavaScript-style UTC date, as the browser client sends it.</summary>
    public static string DateToString(DateTime utc) =>
        utc.ToString("ddd MMM dd yyyy HH:mm:ss", CultureInfo.InvariantCulture) +
        " GMT+0000 (Coordinated Universal Time)";

    public static string SsmlMessage(string requestId, string timestamp, string ssml) =>
        $"X-RequestId:{requestId}\r\n" +
        "Content-Type:application/ssml+xml\r\n" +
        $"X-Timestamp:{timestamp}Z\r\n" +
        "Path:ssml\r\n\r\n" +
        ssml;

    public static string SpeechConfigMessage(string timestamp) =>
        $"X-Timestamp:{timestamp}\r\n" +
        "Content-Type:application/json; charset=utf-8\r\n" +
        "Path:speech.config\r\n\r\n" +
        "{\"context\":{\"synthesis\":{\"audio\":{\"metadataoptions\":{" +
        "\"sentenceBoundaryEnabled\":\"true\",\"wordBoundaryEnabled\":\"false\"" +
        "}," +
        $"\"outputFormat\":\"{OutputFormat}\"" +
        "}}}}\r\n";

    // ---- Messages we receive ---------------------------------------------

    private static Dictionary<string, string> HeaderLines(string block)
    {
        var headers = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (string line in block.Split("\r\n", StringSplitOptions.RemoveEmptyEntries))
        {
            int colon = line.IndexOf(':');
            if (colon < 0) throw new InvalidDataException("Malformed header line in a message from the Edge service.");
            headers[line[..colon]] = line[(colon + 1)..];
        }
        return headers;
    }

    /// <summary>The headers of a text message (everything before the
    /// blank line).</summary>
    public static Dictionary<string, string> ParseHeaders(string textMessage)
    {
        int end = textMessage.IndexOf("\r\n\r\n", StringComparison.Ordinal);
        return HeaderLines(end < 0 ? textMessage : textMessage[..end]);
    }

    /// <summary>Split a binary message: a two-byte big-endian header
    /// length, the header lines, then the payload.</summary>
    public static byte[] ParseAudioFrame(ReadOnlySpan<byte> frame, out Dictionary<string, string> headers)
    {
        if (frame.Length < 2)
            throw new InvalidDataException("We received a binary message, but it is missing the header length.");
        int headerLength = frame[0] << 8 | frame[1];
        if (headerLength + 2 > frame.Length)
            throw new InvalidDataException("The header length is greater than the length of the data.");
        headers = HeaderLines(Encoding.ASCII.GetString(frame.Slice(2, headerLength)));
        return frame[(2 + headerLength)..].ToArray();
    }

    /// <summary>The MP3 bytes in a binary message, or null for the empty
    /// message that marks the end of the audio.</summary>
    public static byte[]? AudioFromFrame(ReadOnlySpan<byte> frame)
    {
        byte[] data = ParseAudioFrame(frame, out var headers);
        if (headers.GetValueOrDefault("Path") != "audio")
            throw new InvalidDataException("Received binary message, but the path is not audio.");
        headers.TryGetValue("Content-Type", out string? contentType);
        if (contentType is null)
        {
            if (data.Length == 0) return null;
            throw new InvalidDataException("Received binary message with no Content-Type, but with data.");
        }
        if (contentType != "audio/mpeg")
            throw new InvalidDataException("Received binary message, but with an unexpected Content-Type.");
        if (data.Length == 0)
            throw new InvalidDataException("Received binary message, but it is missing the audio data.");
        return data;
    }
}
