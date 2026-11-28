using System.Runtime.InteropServices;
using System.Text.Json;
using ArkManager.Core;
using Microsoft.Extensions.Caching.Memory;

namespace ArkManager.Web;

public sealed record GitHubManagerRelease(Version Version, Uri Package, string Sha256, Uri Page, string Notes, DateTimeOffset? Published);

public sealed class GitHubManagerReleases(HttpClient client, IMemoryCache cache)
{
    public const string Repository = "PoligamerYT/Ark-Server-Manager";
    public static string Platform => (OperatingSystem.IsWindows(), RuntimeInformation.ProcessArchitecture) switch
    {
        (true, Architecture.X64) => "win-x64",
        (true, Architecture.Arm64) => "win-arm64",
        (false, Architecture.X64) when OperatingSystem.IsLinux() => "linux-x64",
        (false, Architecture.Arm64) when OperatingSystem.IsLinux() => "linux-arm64",
        _ => throw new ManagerException("The release feed does not support this OS and architecture.")
    };

    public async Task<GitHubManagerRelease> LatestAsync(CancellationToken token, bool forceRefresh = true)
    {
        const string cacheKey = "github-panel-release";
        if (!forceRefresh && cache.TryGetValue<GitHubManagerRelease>(cacheKey, out var cached) && cached is not null)
            return cached;
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
        timeout.CancelAfter(TimeSpan.FromSeconds(10));
        token = timeout.Token;
        var credential = Credential;
        using var request = new HttpRequestMessage(HttpMethod.Get, $"https://api.github.com/repos/{Repository}/releases/latest");
        request.Headers.UserAgent.ParseAdd("ArkManagerWeb/1.0");
        request.Headers.Accept.ParseAdd("application/vnd.github+json");
        if (credential is not null) request.Headers.Authorization = new("Bearer", credential);
        using var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, token);
        if (!response.IsSuccessStatusCode)
            throw new ManagerException($"GitHub release discovery returned HTTP {(int)response.StatusCode}. Check repository visibility and release availability.");
        await response.Content.LoadIntoBufferAsync(2_000_000, token);
        var release = Read(await response.Content.ReadAsStringAsync(token), Platform, authenticated: credential is not null);
        return cache.Set(cacheKey, release, TimeSpan.FromMinutes(15));
    }

    internal static string? Credential => Environment.GetEnvironmentVariable("ARK_MANAGER_GITHUB_TOKEN") is { Length: > 0 } value ? value : null;

    public static GitHubManagerRelease Read(string json, string platform, bool authenticated = false)
    {
        if (platform is not ("win-x64" or "linux-x64" or "win-arm64" or "linux-arm64"))
            throw new ManagerException("Unsupported release platform.");
        using var document = JsonDocument.Parse(json);
        var entry = document.RootElement;
        var tag = entry.GetProperty("tag_name").GetString();
        if (entry.GetProperty("draft").GetBoolean() || entry.GetProperty("prerelease").GetBoolean() ||
            tag is null || !tag.StartsWith('v') || !Version.TryParse(tag[1..], out var version) ||
            version.Build < 0 || version.Revision >= 0 || tag != "v" + version.ToString(3))
            throw new ManagerException("GitHub did not return an eligible stable release.");
        var name = $"ark-manager-web-{platform}." + (platform.StartsWith("win-", StringComparison.Ordinal) ? "zip" : "tar.gz");
        var assets = entry.GetProperty("assets").EnumerateArray().Where(item => item.GetProperty("name").GetString() == name).ToArray();
        var package = $"https://github.com/{Repository}/releases/download/{tag}/{name}";
        if (assets.Length != 1 || assets[0].GetProperty("browser_download_url").GetString() != package ||
            !assets[0].TryGetProperty("digest", out var digestNode) || digestNode.GetString() is not { Length: 71 } digest ||
            !digest.StartsWith("sha256:", StringComparison.Ordinal) || !digest[7..].All(char.IsAsciiHexDigit))
            throw new ManagerException("The release lacks a verified package for this platform.");
        if (authenticated)
        {
            var assetId = assets[0].GetProperty("id").GetInt64();
            if (assetId <= 0) throw new ManagerException("GitHub returned an invalid asset ID.");
            package = FormattableString.Invariant($"https://api.github.com/repos/{Repository}/releases/assets/{assetId}");
        }
        return new(version, new Uri(package), digest[7..], new Uri($"https://github.com/{Repository}/releases/tag/{tag}"),
            entry.TryGetProperty("body", out var body) ? body.GetString() ?? "" : "",
            entry.TryGetProperty("published_at", out var published) && published.TryGetDateTimeOffset(out var date) ? date : null);
    }
}
