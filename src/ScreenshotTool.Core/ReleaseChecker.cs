using System;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace ScreenshotTool.Core;

public enum ReleaseStatus { Available, Current, Empty, Timeout, RateLimited, Unavailable }

public sealed record ReleaseResult(ReleaseStatus Status, string? Tag = null);

public static partial class ReleaseChecker
{
    private const string Endpoint = "https://api.github.com/repos/partynever3nd/win-snipmark/releases?per_page=100";
    private static readonly HttpClient Client = new(new HttpClientHandler
    {
        AllowAutoRedirect = false, UseCookies = false
    }) { Timeout = TimeSpan.FromSeconds(8), MaxResponseContentBufferSize = 4 * 1024 * 1024 };

    public static bool Due(DateTimeOffset? last, DateTimeOffset now) =>
        last == null || last > now || now - last >= TimeSpan.FromDays(1);

    public static Task<ReleaseResult> CheckAsync(string current, CancellationToken token) =>
        CheckAsync(Client, current, token);

    internal static async Task<ReleaseResult> CheckAsync(HttpClient client, string current, CancellationToken token)
    {
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, Endpoint);
            request.Headers.UserAgent.ParseAdd("WinSnipMark");
            request.Headers.Accept.ParseAdd("application/vnd.github+json");
            using var response = await client.SendAsync(request, token).ConfigureAwait(false);
            if (response.StatusCode == HttpStatusCode.TooManyRequests ||
                (response.StatusCode == HttpStatusCode.Forbidden &&
                 response.Headers.TryGetValues("X-RateLimit-Remaining", out var remaining) && remaining.Contains("0")))
                return new(ReleaseStatus.RateLimited);
            response.EnsureSuccessStatusCode();
            var bytes = await response.Content.ReadAsByteArrayAsync(token).ConfigureAwait(false);
            using var document = JsonDocument.Parse(bytes);
            return SelectRelease(document.RootElement, current);
        }
        catch (OperationCanceledException) when (!token.IsCancellationRequested)
        { return new(ReleaseStatus.Timeout); }
        catch (HttpRequestException) { return new(ReleaseStatus.Unavailable); }
        catch (JsonException) { return new(ReleaseStatus.Unavailable); }
    }

    // Accept only this project's published tag conventions. Never open a URL from the response.
    [GeneratedRegex(@"\Av?([0-9]{1,8})\.([0-9]{1,8})\.([0-9]{1,8})(?:-(preview|rc)\.([0-9]{1,8}))?\z")]
    private static partial Regex TagPattern();

    private static (Version Number, int Channel, int Build)? Parse(string tag)
    {
        var match = TagPattern().Match(tag);
        if (!match.Success) return null;
        var g = match.Groups;
        return (new Version(int.Parse(g[1].Value), int.Parse(g[2].Value), int.Parse(g[3].Value)),
            g[4].Value switch { "preview" => 0, "rc" => 1, _ => 2 },
            g[5].Success ? int.Parse(g[5].Value) : 0);
    }

    private static ReleaseResult SelectRelease(JsonElement list, string current)
    {
        if (list.ValueKind != JsonValueKind.Array || Parse(current) is not { } installed)
            return new(ReleaseStatus.Unavailable);
        var best = installed;
        string? latest = null;
        bool valid = false;
        foreach (var item in list.EnumerateArray())
        {
            if (item.ValueKind != JsonValueKind.Object ||
                !item.TryGetProperty("draft", out var draft) || draft.ValueKind != JsonValueKind.False ||
                !item.TryGetProperty("prerelease", out var pre) || pre.ValueKind is not (JsonValueKind.True or JsonValueKind.False) ||
                !item.TryGetProperty("tag_name", out var name) || name.ValueKind != JsonValueKind.String ||
                name.GetString() is not { } tag || Parse(tag) is not { } candidate) continue;
            valid = true;
            if (installed.Channel == 2 && (pre.GetBoolean() || candidate.Channel != 2)) continue;
            if (candidate.CompareTo(best) <= 0) continue;
            best = candidate;
            latest = tag;
        }
        if (latest != null) return new(ReleaseStatus.Available, latest);
        if (list.GetArrayLength() == 0) return new(ReleaseStatus.Empty);
        return new(valid ? ReleaseStatus.Current : ReleaseStatus.Unavailable);
    }
}
