using System.Net;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace FixErrors.Core;

/// <summary>A newer Windows version published on GitHub Releases.</summary>
public sealed record AppRelease(Version Version, string PageUrl);

/// <summary>
/// Looks for a newer version when the user asks for it. Nothing about the user or the app is sent:
/// it is a plain request for the public list of releases.
/// </summary>
public static partial class Updates
{
    // The repository also holds the Android app (tags vX.Y.Z), so GitHub's "latest" release is not ours.
    private const string ReleasesUrl = "https://api.github.com/repos/SanekxArcs/fix-errors-ai/releases?per_page=100";

    [GeneratedRegex(@"^windows-v(\d+\.\d+\.\d+)$")]
    private static partial Regex WindowsTag();

    /// <summary>The newest published version if it is newer than <paramref name="current"/>, otherwise null.</summary>
    public static async Task<AppRelease?> CheckAsync(string current, CancellationToken ct, HttpClient? http = null)
    {
        using var own = http == null ? new HttpClient { Timeout = TimeSpan.FromSeconds(20) } : null;
        using var request = new HttpRequestMessage(HttpMethod.Get, ReleasesUrl);
        request.Headers.Add("Accept", "application/vnd.github+json");
        // GitHub refuses requests without a user agent.
        request.Headers.Add("User-Agent", "fix-errors-ai");
        using var response = await (http ?? own!).SendAsync(request, ct);
        if (response.StatusCode is HttpStatusCode.Forbidden or HttpStatusCode.TooManyRequests)
            throw new HttpRequestException("GitHub is limiting requests right now. Try again in a few minutes.");
        if (!response.IsSuccessStatusCode)
            throw new HttpRequestException($"GitHub answered with error {(int)response.StatusCode}.");
        var newest = Newest(await response.Content.ReadAsStringAsync(ct));
        return newest != null && newest.Version > Version.Parse(current) ? newest : null;
    }

    /// <summary>The Windows release with the highest version, ignoring the other apps, drafts and pre-releases.</summary>
    public static AppRelease? Newest(string json)
    {
        using var document = JsonDocument.Parse(json);
        AppRelease? newest = null;
        foreach (var release in document.RootElement.EnumerateArray())
        {
            if (release.GetProperty("draft").GetBoolean() || release.GetProperty("prerelease").GetBoolean()) continue;
            var match = WindowsTag().Match(release.GetProperty("tag_name").GetString() ?? "");
            if (!match.Success || !Version.TryParse(match.Groups[1].Value, out var version)) continue;
            if (newest == null || version > newest.Version) newest = new AppRelease(version, $"{Catalog.RepositoryUrl}/releases/tag/{match.Value}");
        }
        return newest;
    }
}
