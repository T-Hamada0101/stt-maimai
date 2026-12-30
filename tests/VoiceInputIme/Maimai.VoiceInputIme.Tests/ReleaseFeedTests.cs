using System.Net;
using System.Net.Http;
using System.Text;
using Maimai.Updates;

namespace Maimai.VoiceInputIme.Tests;

public sealed class ReleaseFeedTests
{
    private sealed class Server(Func<HttpRequestMessage,HttpResponseMessage> reply) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
            => Task.FromResult(reply(request));
    }

    [Fact]
    public async Task LatestAndPackageComeFromTheSameRepository()
    {
        var requests = new List<string>();
        using var client = new HttpClient(new Server(r =>
        {
            requests.Add(r.RequestUri!.AbsoluteUri);
            return new(HttpStatusCode.OK) { Content = new StringContent("0.3.3.0\n") };
        }));
        var latest = ReleaseFeed.VersionFrom(await ReleaseFeed.Download(client, "owner/repo", "latest.txt", 64, default));
        await ReleaseFeed.Download(client, "owner/repo", $"VoiceInputIME-{latest}.pkg", 1024, default);
        Assert.Equal(new[] { "https://github.com/owner/repo/releases/latest/download/latest.txt",
            "https://github.com/owner/repo/releases/latest/download/VoiceInputIME-0.3.3.0.pkg" }, requests);
    }

    [Theory]
    [InlineData("../repo")]
    [InlineData("https://example.org")]
    [InlineData("org/repo?x")]
    [InlineData("org/repo/extra")]
    public async Task RejectsInvalidSource(string source)
    {
        using var client = new HttpClient(new Server(_ => throw new Exception("unexpected request")));
        await Assert.ThrowsAsync<InvalidDataException>(() => ReleaseFeed.Download(client, source, "latest.txt", 64, default));
    }

    [Theory]
    [InlineData("")]
    [InlineData("1.2.3")]
    [InlineData("0.1.2.3/other")]
    public void InvalidVersion(string text) =>
        Assert.Throws<InvalidDataException>(() => ReleaseFeed.VersionFrom(Encoding.UTF8.GetBytes(text)));

    [Fact]
    public async Task HandlesHttpErrorsAndBoundsUnknownLength()
    {
        using var client = new HttpClient(new Server(_ => new(HttpStatusCode.NotFound)));
        await Assert.ThrowsAsync<HttpRequestException>(() => ReleaseFeed.Download(client,"a/b","latest.txt",64,default));
        using var large = new HttpClient(new Server(_ => new(HttpStatusCode.OK)
        {
            Content = new StreamContent(new MemoryStream(new byte[65])) { Headers = { ContentLength = null } }
        }));
        await Assert.ThrowsAsync<InvalidDataException>(() => ReleaseFeed.Download(large,"a/b","latest.txt",64,default));
    }
}
