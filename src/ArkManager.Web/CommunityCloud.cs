using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.Caching.Memory;

namespace ArkManager.Web;

internal sealed class CommunityCloudException(int status) : Exception
{
    public int Status { get; } = status;
}

internal sealed class CommunityCloud(HttpClient client, IConfiguration config, IMemoryCache cache)
{
    public const string DefaultEndpoint = "https://nyc.cloud.appwrite.io/v1";
    public const string DefaultProject = "6b0ac5a30030d8f8bf9b";
    public const string DefaultFunction = "ark-community-v1";
    private const string DefaultCatalogCacheKey = "community-default-catalog-v1";
    private readonly string endpoint = (config["CommunityWorkshop:Endpoint"] ?? DefaultEndpoint).TrimEnd('/');
    private readonly string project = config["CommunityWorkshop:Project"] ?? DefaultProject;
    private readonly string function = config["CommunityWorkshop:Function"] ?? DefaultFunction;
    public bool Enabled => config.GetValue("CommunityWorkshop:Enabled", true);
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public async Task<string> BeginCode(string email, CancellationToken cancellation)
    {
        var result = await Account("/tokens/email", HttpMethod.Post,
            new { userId = Guid.NewGuid().ToString("N"), email }, null, cancellation);
        return result.Body.GetProperty("userId").GetString()!;
    }

    public async Task<(string Secret, DateTimeOffset Expiry)> ExchangeCode(string userId, string code, CancellationToken cancellation)
    {
        var result = await Account("/sessions/token", HttpMethod.Post, new { userId, secret = code }, null, cancellation);
        var expire = result.Body.GetProperty("expire").GetDateTimeOffset();
        var cookie = NormalizeCookie(result.Cookie);
        if (string.IsNullOrEmpty(cookie) || cookie.Length > 1800 || expire <= DateTimeOffset.UtcNow)
            throw new CommunityCloudException(502);
        // The keyless exchange returns an encoded Appwrite session cookie.
        return (cookie, expire);
    }

    public async Task SignOut(string session, CancellationToken cancellation) =>
        _ = await Account("/sessions/current", HttpMethod.Delete, null, session, cancellation);

    public async Task<T?> Run<T>(string action, object? data, string? session, CancellationToken cancellation)
    {
        if (!Enabled) throw new CommunityCloudException(503);
        using var request = NewRequest($"/functions/{Uri.EscapeDataString(function)}/executions", HttpMethod.Post, session);
        request.Content = JsonContent.Create(new { body = JsonSerializer.Serialize(new { action, data }, Json), async = false,
            path = "/", method = "POST", headers = new Dictionary<string, string> { ["content-type"] = "application/json" } });
        var execution = (await Send(request, cancellation)).Body;
        if (!execution.TryGetProperty("responseStatusCode", out var rawStatus) || !rawStatus.TryGetInt32(out var status) || status == 0)
            throw new CommunityCloudException(503);
        if (status >= 400) throw new CommunityCloudException(status);
        if (!execution.TryGetProperty("responseBody", out var body) || body.ValueKind != JsonValueKind.String)
            throw new CommunityCloudException(502);
        if (action is "delete" or "profile" or "subscribe" or "unsubscribe" or "subscribe-default") cache.Remove(DefaultCatalogCacheKey);
        try { return JsonSerializer.Deserialize<T>(body.GetString()!, Json); }
        catch (JsonException) { throw new CommunityCloudException(502); }
    }

    public async Task<CommunityBrowse?> Browse(string search, string category, string tag, string sort, string? cursor, CancellationToken cancellation)
    {
        var useCache = search.Length == 0 && category.Length == 0 && tag.Length == 0 &&
            sort is "" or "recent" && cursor is null;
        if (Enabled && useCache && cache.TryGetValue(DefaultCatalogCacheKey, out CommunityBrowse? cached)) return cached;
        var result = await Run<CommunityBrowse>("browse", new { search, category, tag, sort, cursor }, null, cancellation);
        if (useCache && result is not null) cache.Set(DefaultCatalogCacheKey, result, TimeSpan.FromSeconds(15));
        return result;
    }

    public Task<CommunityDetail?> Detail(string id, string? session, CancellationToken cancellation, string? commentsAfter = null) =>
        Run<CommunityDetail>("detail", new { id, commentsAfter }, session, cancellation);

    public async Task<CommunityDownload> Download(string id, string version, CancellationToken cancellation,
        CommunityRelease? release = null)
    {
        var key = ("community-package-v1", id, version);
        if (cache.TryGetValue(key, out CommunityDownload? cached) && cached is not null)
            return cached;
        var item = await Run<CommunityDownload>("download", new { id, version }, null, cancellation);
        if (item is null || item.Version != version || item.Hash != CommunityPreset.Hash(item.Package) ||
            release is not null && release.Hash != item.Hash) throw new CommunityCloudException(502);
        _ = CommunityPreset.Decode(item.Package);
        if (item.Package == CommunityPreset.EmptyPackageCarrier)
        {
            release ??= (await Detail(id, null, cancellation))?.ReleaseForVersion(item.Version);
            if (release is null || release.Version != item.Version || release.Hash != item.Hash)
                throw new CommunityCloudException(502);
            if (CommunityModList.Read(release.Changelog).NoOverrides)
                item = item with { Package = CommunityPreset.EmptyPackage, Hash = CommunityPreset.Hash(CommunityPreset.EmptyPackage) };
        }
        if (version.Length != 0)
            cache.Set(key, item, TimeSpan.FromSeconds(30));
        return item;
    }

    public async Task InstallSubscription(CommunityDetail detail, ProfileTemplateLibrary library, CancellationToken cancellation)
    {
        var item = detail.Item;
        if (item.Status != "published") throw new CommunityCloudException(404);
        var release = detail.ReleaseForVersion(item.Version);
        var package = await Download(item.Id, item.Version, cancellation, release);
        var mods = detail.ModsForVersion(item.Version);
        if (CommunityPreset.IsOfficial(item.Id))
            library.InstallOfficial(package.Version, package.Package, mods, subscribe: true);
        else
            library.Install(item.Id, package.Version, item.Title, package.Package, mods, subscribe: true);
    }

    public long StorageWarningBytes => config.GetValue("CommunityWorkshop:StorageWarningBytes", 1_000_000_000L);
    public bool MediaEnabled => Enabled && MediaDomain is not null;
    private string? MediaDomain => config["CommunityWorkshop:MediaDomain"] ??
        (project == DefaultProject && endpoint == DefaultEndpoint
            ? "https://ark-community-workshop-6b0ac5a3.nyc.appwrite.run" : null);

    public async Task<string> MediaToken(string session, CancellationToken cancellation)
    {
        var jwt = (await Account("/jwts", HttpMethod.Post, new { duration = 120 }, session, cancellation)).Body.GetProperty("jwt").GetString();
        return jwt ?? throw new CommunityCloudException(502);
    }

    public async Task<string> UploadMedia(IFormFile file, string kind, string jwt, CancellationToken cancellation)
    {
        if (file.Length is < 16 or > 350_000 || file.ContentType != "image/webp" ||
            !Path.GetExtension(file.FileName).Equals(".webp", StringComparison.OrdinalIgnoreCase))
            throw new CommunityCloudException(413);
        using var request = MediaRequest("/media/" + kind, HttpMethod.Post, jwt);
        using var stream = file.OpenReadStream();
        request.Content = new StreamContent(stream);
        request.Content.Headers.ContentType = new("image/webp");
        using var response = await SendMedia(request, cancellation);
        var result = await response.Content.ReadFromJsonAsync<JsonElement>(cancellation);
        return CommunityEndpoints.SafeId(result.GetProperty("id").GetString()) ?? throw new CommunityCloudException(502);
    }

    public async Task<byte[]> ReadMedia(string id, string? item, string? version, bool thumbnail, string? session, CancellationToken cancellation)
    {
        var query = "/media/file?id=" + id + (item is null ? "" : "&template=" + item + "&version=" + version) +
            (thumbnail ? "&thumbnail=1" : "");
        using var request = MediaRequest(query, HttpMethod.Get, session is null ? null : await MediaToken(session, cancellation));
        using var response = await SendMedia(request, cancellation);
        if (response.Content.Headers.ContentType?.MediaType != "image/webp")
            throw new CommunityCloudException(502);
        return await response.Content.ReadAsByteArrayAsync(cancellation);
    }

    private HttpRequestMessage MediaRequest(string resource, HttpMethod method, string? jwt)
    {
        if (!Enabled || !Uri.TryCreate(MediaDomain, UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttps ||
            uri.UserInfo.Length != 0 || uri.AbsolutePath != "/" || uri.Query.Length != 0 || uri.Fragment.Length != 0)
            throw new CommunityCloudException(503);
        var request = new HttpRequestMessage(method, new Uri(uri, resource));
        if (jwt is not null) request.Headers.Add("X-Workshop-JWT", jwt);
        return request;
    }

    private async Task<HttpResponseMessage> SendMedia(HttpRequestMessage request, CancellationToken cancellation)
    {
        try
        {
            var response = await client.SendAsync(request, cancellation);
            if (response.IsSuccessStatusCode) return response;
            var status = (int)response.StatusCode;
            response.Dispose();
            throw new CommunityCloudException(status);
        }
        catch (Exception exception) when (exception is HttpRequestException or
                                          OperationCanceledException && !cancellation.IsCancellationRequested)
        {
            throw new CommunityCloudException(503);
        }
    }

    private async Task<(JsonElement Body, string? Cookie)> Account(string route, HttpMethod method, object? body,
        string? session, CancellationToken cancellation)
    {
        if (!Enabled) throw new CommunityCloudException(503);
        using var request = NewRequest("/account" + route, method, session);
        if (body is not null) request.Content = JsonContent.Create(body);
        return await Send(request, cancellation);
    }

    private HttpRequestMessage NewRequest(string route, HttpMethod method, string? session)
    {
        if (!Uri.TryCreate(endpoint, UriKind.Absolute, out var root) || root.Scheme != Uri.UriSchemeHttps ||
            root.UserInfo.Length > 0 || root.Query.Length > 0 || root.Fragment.Length > 0)
            throw new CommunityCloudException(503);
        var request = new HttpRequestMessage(method, endpoint + route);
        request.Headers.Add("X-Appwrite-Project", project);
        if (session is not null) request.Headers.Add("X-Appwrite-Session", session);
        return request;
    }

    private async Task<(JsonElement Body, string? Cookie)> Send(HttpRequestMessage request, CancellationToken cancellation)
    {
        try
        {
            using var response = await client.SendAsync(request, HttpCompletionOption.ResponseContentRead, cancellation);
            if (!response.IsSuccessStatusCode) throw new CommunityCloudException((int)response.StatusCode);
            if (response.StatusCode == HttpStatusCode.NoContent) return (default, null);
            var json = await response.Content.ReadFromJsonAsync<JsonElement>(cancellation);
            var name = "a_session_" + project;
            if (response.Headers.TryGetValues("X-Fallback-Cookies", out var fallback))
            {
                using var doc = JsonDocument.Parse(fallback.First());
                if (doc.RootElement.TryGetProperty(name, out var raw)) return (json, raw.GetString());
            }
            if (response.Headers.TryGetValues("Set-Cookie", out var cookies))
                foreach (var cookie in cookies)
                    if (cookie.StartsWith(name + "=", StringComparison.Ordinal))
                        return (json, cookie[(name.Length + 1)..].Split(';', 2)[0]);
            return (json, null);
        }
        catch (Exception exception) when (exception is HttpRequestException or JsonException or
                                          OperationCanceledException && !cancellation.IsCancellationRequested)
        {
            throw new CommunityCloudException(503);
        }
    }

    private static string? NormalizeCookie(string? cookie)
    {
        if (string.IsNullOrEmpty(cookie)) return null;
        try
        {
            var encoded = Uri.UnescapeDataString(cookie);
            using var doc = JsonDocument.Parse(Convert.FromBase64String(encoded));
            return doc.RootElement.TryGetProperty("secret", out var secret) &&
                secret.ValueKind == JsonValueKind.String && !string.IsNullOrEmpty(secret.GetString()) ? encoded : null;
        }
        catch (Exception exception) when (exception is FormatException or JsonException or InvalidOperationException)
        {
            return null;
        }
    }
}

internal sealed record CommunityEntry(string Id, string OwnerId, string Creator, string Title, string Category, string[] Tags,
    string Description, string Version, string Status, int Subscribers, double Rating, int Ratings, string Compatibility, string? Cover);
internal sealed record CommunityBrowse(CommunityEntry[] Items, string? Next, CommunityEntry? Official = null, bool PublicProfiles = false);
internal sealed record CommunityRelease(string Version, string Changelog, string Hash, int Bytes, string Date, string Status, string[] Screenshots);
internal sealed record CommunityComment(string Id, string Creator, string Text, DateTimeOffset Date, bool IsTemplateAuthor = false,
    string? Avatar = null, string? CreatorId = null, bool CanRemove = false, bool CreatorModerator = false, string? CreatorRole = null);
internal sealed record CommunityDetail(CommunityEntry Item, CommunityRelease[] Versions, CommunityComment[] Comments, bool Pending,
    string? Avatar, int? ViewerRating = null, string? NextComments = null, bool PublicProfiles = false,
    bool CreatorModerator = false, string? CreatorRole = null, bool ViewerSubscribed = false)
{
    public CommunityRelease? ReleaseForVersion(string version) => Versions.FirstOrDefault(release => release.Version == version);

    public string[] ModsForVersion(string version) => ReleaseForVersion(version) is { } release
        ? CommunityModList.Read(release.Changelog).Mods : [];
}
internal sealed record CommunityDownload(string Package, string Hash, string Version);
internal sealed record CommunityAccount(string Id, string Name, string Bio, bool Moderator, CommunityEntry[] Uploads,
    string? Avatar, bool Suspended = false, string? Role = null);
internal sealed record CommunityPublicProfile(string Id, string Name, string Bio, string? Avatar, CommunityEntry[] Uploads,
    bool Moderator = false, string? Role = null);
internal sealed record CommunityModeration(CommunityEntry[] Pending, CommunityReport[] Reports, CommunityUsage Usage);
internal sealed record CommunityReport(string Id, string ItemId, string Reason, string Date);
internal sealed record CommunityUsage(long StoredBytes, int Releases, long LargestPackage, double AverageBytes, long StoredMediaBytes);
