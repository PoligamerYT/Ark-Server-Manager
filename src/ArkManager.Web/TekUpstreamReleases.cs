using System.Text.Json;
using ArkManager.Core;
using Microsoft.Extensions.Caching.Memory;

namespace ArkManager.Web;

public sealed record TekUpstreamAsset(string Name, long Size, Uri Download, string? Sha256);

public sealed record TekUpstreamRelease(Version Version, Uri Page, DateTimeOffset? Published, string Notes,
    IReadOnlyList<TekUpstreamAsset> Assets);

public sealed class TekUpstreamReleases(HttpClient client, IMemoryCache cache)
{
    public const string Repository = "Nuclearistt/TEKWrapper";
    private const string CacheKey = "tek-upstream-release";

    public async Task<TekUpstreamRelease> LatestAsync(CancellationToken token, bool forceRefresh = false)
    {
        if (!forceRefresh && cache.TryGetValue<TekUpstreamRelease>(CacheKey, out var cached) && cached is not null)
            return cached;

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
        timeout.CancelAfter(TimeSpan.FromSeconds(10));
        using var request = new HttpRequestMessage(HttpMethod.Get,
            $"https://api.github.com/repos/{Repository}/releases/latest");
        request.Headers.UserAgent.ParseAdd("ArkManagerWeb/1.0");
        request.Headers.Accept.ParseAdd("application/vnd.github+json");
        using var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, timeout.Token);
        if (!response.IsSuccessStatusCode)
            throw new ManagerException(
                $"TEKWrapper release discovery returned HTTP {(int)response.StatusCode}. Try again later or open the official releases page.");
        await response.Content.LoadIntoBufferAsync(2_000_000, timeout.Token);
        var release = Read(await response.Content.ReadAsStringAsync(timeout.Token));
        return cache.Set(CacheKey, release, TimeSpan.FromMinutes(15));
    }

    public static TekUpstreamRelease Read(string json)
    {
        try
        {
            using var document = JsonDocument.Parse(json, new JsonDocumentOptions { MaxDepth = 32 });
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object ||
                !root.TryGetProperty("tag_name", out var tagNode) || tagNode.GetString() is not { Length: > 1 } tag ||
                !tag.StartsWith('v') || !Version.TryParse(tag[1..], out var version) || version.Build < 0 ||
                !root.TryGetProperty("draft", out var draft) || draft.ValueKind != JsonValueKind.False ||
                !root.TryGetProperty("prerelease", out var prerelease) || prerelease.ValueKind != JsonValueKind.False)
                throw new ManagerException("GitHub did not return an eligible stable TEKWrapper release.");

            var page = $"https://github.com/{Repository}/releases/tag/{tag}";
            if (!root.TryGetProperty("html_url", out var pageNode) || pageNode.GetString() != page)
                throw new ManagerException("The TEKWrapper release did not come from the official repository.");

            var expected = new HashSet<string>(["steam_api64.dll", "libsteam_api.so"], StringComparer.Ordinal);
            if (!root.TryGetProperty("assets", out var assetsNode) || assetsNode.ValueKind != JsonValueKind.Array)
                throw new ManagerException("The TEKWrapper release does not contain an asset list.");
            var assets = new List<TekUpstreamAsset>();
            foreach (var asset in assetsNode.EnumerateArray())
            {
                if (asset.ValueKind != JsonValueKind.Object ||
                    !asset.TryGetProperty("name", out var nameNode) || nameNode.GetString() is not { } name ||
                    !expected.Contains(name))
                    continue;
                if (assets.Any(item => item.Name == name) ||
                    !asset.TryGetProperty("size", out var sizeNode) || !sizeNode.TryGetInt64(out var size) ||
                    size is <= 0 or > 10_000_000 ||
                    !asset.TryGetProperty("browser_download_url", out var urlNode) || urlNode.GetString() is not { } url ||
                    !Uri.TryCreate(url, UriKind.Absolute, out var download) ||
                    download.Scheme != Uri.UriSchemeHttps || download.Host != "github.com" ||
                    download.UserInfo.Length != 0 || download.Query.Length != 0 || download.Fragment.Length != 0 ||
                    download.AbsolutePath != $"/{Repository}/releases/download/{tag}/{name}")
                    throw new ManagerException("The TEKWrapper release contains an invalid official asset.");

                string? sha256 = null;
                if (asset.TryGetProperty("digest", out var digestNode) &&
                    digestNode.ValueKind == JsonValueKind.String && digestNode.GetString() is { } digest)
                {
                    if (!digest.StartsWith("sha256:", StringComparison.Ordinal) || digest.Length != 71 ||
                        !digest[7..].All(char.IsAsciiHexDigit))
                        throw new ManagerException("The TEKWrapper release contains an invalid asset digest.");
                    sha256 = digest[7..].ToLowerInvariant();
                }
                assets.Add(new(name, size, download, sha256));
            }
            if (assets.Count != expected.Count)
                throw new ManagerException(
                    "The TEKWrapper release does not contain both documented platform libraries.");

            return new(version, new Uri(page),
                root.TryGetProperty("published_at", out var published) &&
                published.TryGetDateTimeOffset(out var publishedAt) ? publishedAt : null,
                root.TryGetProperty("body", out var body) && body.ValueKind == JsonValueKind.String
                    ? body.GetString() ?? "" : "",
                assets.OrderBy(item => item.Name, StringComparer.Ordinal).ToArray());
        }
        catch (JsonException)
        {
            throw new ManagerException("GitHub returned malformed TEKWrapper release metadata.");
        }
        catch (InvalidOperationException)
        {
            throw new ManagerException("GitHub returned malformed TEKWrapper release metadata.");
        }
    }
}
