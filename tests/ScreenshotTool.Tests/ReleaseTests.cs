using System;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using ScreenshotTool.Core;
using Xunit;

namespace ScreenshotTool.Tests;

public class ReleaseTests
{
    private sealed class Handler(Func<HttpRequestMessage, HttpResponseMessage> respond) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            Assert.Equal(HttpMethod.Get, request.Method);
            Assert.Equal("https://api.github.com/repos/partynever3nd/win-snipmark/releases?per_page=100",
                request.RequestUri!.AbsoluteUri);
            Assert.Null(request.Content);
            Assert.Null(request.Headers.Authorization);
            Assert.Equal("WinSnipMark", request.Headers.UserAgent.ToString());
            return Task.FromResult(respond(request));
        }
    }

    private static async Task<ReleaseResult> Check(string current, string body)
    {
        using var client = new HttpClient(new Handler(_ => new(HttpStatusCode.OK) { Content = new StringContent(body) }));
        return await ReleaseChecker.CheckAsync(client, current, default);
    }

    [Theory]
    [InlineData("1.0.0", "v1.0.1", false, ReleaseStatus.Available)]
    [InlineData("1.0.0", "1.0.0", false, ReleaseStatus.Current)]
    [InlineData("1.0.0", "v0.9.9", false, ReleaseStatus.Current)]
    [InlineData("1.0.0", "v2.0.0-rc.1", false, ReleaseStatus.Current)]
    [InlineData("1.0.0", "v2.0.0", true, ReleaseStatus.Current)]
    [InlineData("1.0.0-rc.2", "v1.0.0-rc.10", true, ReleaseStatus.Available)]
    [InlineData("1.0.0-rc.2", "1.0.0-preview.10", true, ReleaseStatus.Current)]
    [InlineData("1.0.0-rc.2", "1.0.0", false, ReleaseStatus.Available)]
    [InlineData("1.0.0", "v2.0.0/../../unsafe", false, ReleaseStatus.Unavailable)]
    public async Task FiltersByVersionAndChannel(string current, string tag, bool prerelease, ReleaseStatus status)
    {
        var result = await Check(current, $$"""[{"tag_name":"{{tag}}","draft":false,"prerelease":{{prerelease.ToString().ToLowerInvariant()}}}]""");
        Assert.Equal(status, result.Status);
        Assert.Equal(status == ReleaseStatus.Available ? tag : null, result.Tag);
    }

    [Fact]
    public async Task SelectsHighestPublishedTagIgnoringDraftsAndRemoteLinks()
    {
        var result = await Check("1.0.0", """
            [{"tag_name":"v4.0.0","draft":true,"prerelease":false},
             {"tag_name":"v3.0.0","draft":false,"prerelease":false,"html_url":"file:///invalid"},
             {"tag_name":"v2.0.0","draft":false,"prerelease":false}]
            """);
        Assert.Equal(new ReleaseResult(ReleaseStatus.Available, "v3.0.0"), result);
    }

    [Theory]
    [InlineData("[]", ReleaseStatus.Empty)]
    [InlineData("{}", ReleaseStatus.Unavailable)]
    [InlineData("not json", ReleaseStatus.Unavailable)]
    [InlineData("[null,{}]", ReleaseStatus.Unavailable)]
    public async Task DistinguishesEmptyAndInvalid(string json, ReleaseStatus status) =>
        Assert.Equal(status, (await Check("1.0.0", json)).Status);

    [Theory]
    [InlineData("timeout", ReleaseStatus.Timeout)]
    [InlineData("offline", ReleaseStatus.Unavailable)]
    [InlineData("busy", ReleaseStatus.RateLimited)]
    [InlineData("limited", ReleaseStatus.RateLimited)]
    [InlineData("missing", ReleaseStatus.Unavailable)]
    public async Task NetworkFailuresAreNotReportedAsCurrent(string mode, ReleaseStatus expected)
    {
        using var client = new HttpClient(new Handler(_ => mode switch
        {
            "timeout" => throw new TaskCanceledException(),
            "offline" => throw new HttpRequestException(),
            "busy" => new(HttpStatusCode.TooManyRequests),
            "limited" => new(HttpStatusCode.Forbidden) { Headers = { { "X-RateLimit-Remaining", "0" } } },
            _ => new(HttpStatusCode.NotFound)
        }));
        Assert.Equal(expected, (await ReleaseChecker.CheckAsync(client, "1.0.0", default)).Status);
    }

    [Fact]
    public void ExistingSettingsAreOptInAndDailyScheduleSurvivesRestart()
    {
        var path = Path.GetTempFileName();
        try
        {
            File.WriteAllText(path, """{"History":["sample.png"]}""");
            var store = new PreferenceStore(path);
            var prefs = store.Read();
            Assert.False(prefs.CheckForUpdates);
            var now = DateTimeOffset.UtcNow;
            Assert.True(ReleaseChecker.Due(prefs.LastUpdateCheckUtc, now));
            prefs.CheckForUpdates = true;
            prefs.LastUpdateCheckUtc = now;
            store.Write(prefs);
            var restored = store.Read();
            Assert.True(restored.CheckForUpdates);
            Assert.Equal("sample.png", Assert.Single(restored.History));
            Assert.False(ReleaseChecker.Due(restored.LastUpdateCheckUtc, now.AddHours(23)));
            Assert.True(ReleaseChecker.Due(restored.LastUpdateCheckUtc, now.AddDays(1)));
        }
        finally { File.Delete(path); }
    }
}
