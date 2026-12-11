using Xunit;
using Yacr.Core.Twitch;
using Yacr.Core.YouTube;

namespace Yacr.Tests;

/// <summary>Regression tests for the ninth bug sweep (network / chat sources).</summary>
public class NinthSweepNetworkTests
{
    // ---- Emote sets: one escaped lone surrogate must not lose the whole set ----
    //
    // "\ud83d" with no partner is valid JSON, but JsonElement.GetString()
    // throws InvalidOperationException on it; FetchAsync caught that and
    // reported the service as failed with an empty set.

    [Fact]
    public void Bttv_emote_with_a_lone_surrogate_does_not_lose_the_other_emotes()
    {
        var codes = EmoteFetcher.ParseBttv("[{\"code\":\"bad\\ud83d\"},{\"code\":\"catJAM\"}]");

        Assert.Contains("catJAM", codes);
        Assert.Contains("bad\uFFFD", codes);
    }

    [Fact]
    public void Ffz_emote_with_a_lone_surrogate_does_not_lose_the_other_emotes()
    {
        var codes = EmoteFetcher.ParseFfz(
            "{\"sets\":{\"3\":{\"emoticons\":[{\"name\":\"\\udc00x\"},{\"name\":\"LilZ\"}]}}}");

        Assert.Contains("LilZ", codes);
        Assert.Contains("\uFFFDx", codes);
    }

    [Fact]
    public void SevenTv_emote_with_a_lone_surrogate_does_not_lose_the_other_emotes()
    {
        var codes = EmoteFetcher.Parse7Tv("{\"emotes\":[{\"name\":\"\\ud83d\"},{\"name\":\"EZ\"}]}");

        Assert.Contains("EZ", codes);
        Assert.Contains("\uFFFD", codes);
    }

    [Fact]
    public async Task Fetch_keeps_a_service_whose_list_has_a_lone_surrogate()
    {
        using var http = new HttpClient(new StubHandler(url => url switch
        {
            EmoteFetcher.FfzUrl => "{\"sets\":{\"3\":{\"emoticons\":[{\"name\":\"LilZ\"}]}}}",
            EmoteFetcher.BttvUrl => "[{\"code\":\"x\\ud83d\"},{\"code\":\"catJAM\"}]",
            _ => "{\"emotes\":[{\"name\":\"EZ\"}]}",
        }));

        var result = await EmoteFetcher.FetchAsync(http);

        Assert.Equal("", result.Errors);
        Assert.Contains("catJAM", result.Bttv);
    }

    private sealed class StubHandler : HttpMessageHandler
    {
        private readonly Func<string, string> _reply;

        public StubHandler(Func<string, string> reply) => _reply = reply;

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(new HttpResponseMessage(System.Net.HttpStatusCode.OK)
            {
                Content = new StringContent(_reply(request.RequestUri!.ToString())),
            });
    }

    // ---- YouTube: a short link's host is case-insensitive ----------------------
    //
    // "Youtu.be/..." (a phone capitalises the first letter) was recognised
    // as a link, so it was not read as a handle, but the video pattern only
    // matched lower-case "youtu.be/", so the input was refused outright.

    [Theory]
    [InlineData("Youtu.be/4t4AQ15yj1M")]
    [InlineData("https://YOUTU.BE/4t4AQ15yj1M?si=abc")]
    [InlineData("https://Youtu.Be/4t4AQ15yj1M")]
    public void A_short_link_with_capitals_in_the_host_is_a_video(string input)
    {
        var target = YouTubeTarget.Parse(input);

        Assert.NotNull(target);
        Assert.Equal(YouTubeTargetKind.Video, target.Kind);
        Assert.Equal("4t4AQ15yj1M", target.Id);              // the id itself stays case-sensitive
    }
}
