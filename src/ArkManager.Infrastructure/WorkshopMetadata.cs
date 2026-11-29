using System.Globalization;
using System.Net;
using System.Text.Json;
using System.Text.RegularExpressions;
using ArkManager.Core;

namespace ArkManager.Infrastructure;

public sealed record WorkshopDetail(string Id, string Title, int? AppId, DateTimeOffset? Updated,
    string? PreviewUrl = null, string? Description = null)
{
    private static readonly Regex Markup = new(@"\[/?(?:b|i|u|s|spoiler|noparse|h[1-3]|url|img|list|olist|\*|quote|code|table|tr|th|td)(?:=[^\]\r\n]*)?\]",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.NonBacktracking);

    [System.Text.Json.Serialization.JsonIgnore]
    public string? SafePreviewUrl => Preview(PreviewUrl);

    internal static string? Preview(string? raw)
    {
        if (raw is not { Length: <= 2048 } || !Uri.TryCreate(raw, UriKind.Absolute, out var uri) ||
            uri.Scheme != Uri.UriSchemeHttps || !uri.IsDefaultPort || uri.UserInfo.Length > 0) return null;
        return uri.IdnHost.Equals("steamusercontent.com", StringComparison.OrdinalIgnoreCase) ||
            uri.IdnHost.EndsWith(".steamusercontent.com", StringComparison.OrdinalIgnoreCase) ||
            uri.IdnHost.EndsWith(".steamstatic.com", StringComparison.OrdinalIgnoreCase) ||
            uri.IdnHost is "steamuserimages-a.akamaihd.net" or "steamcdn-a.akamaihd.net" ? uri.AbsoluteUri : null;
    }

    internal static string? Summary(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return null;
        var cleaned = Markup.Replace(WebUtility.HtmlDecode(raw[..Math.Min(raw.Length, 4096)]), "").Trim();
        return cleaned.Length switch { 0 => null, > 1500 => cleaned[..1500] + "…", _ => cleaned };
    }

    internal static string? StringProperty(JsonElement item, string name) =>
        item.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;
}

public sealed class WorkshopMetadata
{
    private static readonly HttpClient Client = new() { Timeout = TimeSpan.FromSeconds(15) };
    private const string Endpoint =
        "https://api.steampowered.com/ISteamRemoteStorage/GetPublishedFileDetails/v1/";

    public async Task<IReadOnlyList<WorkshopDetail>> ReadAsync(IEnumerable<string> ids, CancellationToken token)
    {
        var items = new List<WorkshopDetail>();
        foreach (var batch in WorkshopInstaller.Parse(string.Join(",", ids)).Chunk(20))
        {
            var fields = batch.Select((id, index) => new KeyValuePair<string, string>($"publishedfileids[{index}]", id)).ToList();
            fields.Add(new("itemcount", batch.Length.ToString(CultureInfo.InvariantCulture)));
            using var form = new FormUrlEncodedContent(fields);
            using var response = await Client.PostAsync(Endpoint, form, token);
            response.EnsureSuccessStatusCode();
            await using var payload = await response.Content.ReadAsStreamAsync(token);
            using var document = await JsonDocument.ParseAsync(payload, cancellationToken: token);
            if (!document.RootElement.TryGetProperty("response", out var body) ||
                !body.TryGetProperty("publishedfiledetails", out var files) || files.ValueKind != JsonValueKind.Array)
                throw new ManagerException("Steam did not return Workshop details.");
            foreach (var item in files.EnumerateArray())
            {
                if (!item.TryGetProperty("publishedfileid", out var rawId) || rawId.GetString() is not { } id ||
                    !batch.Contains(id, StringComparer.Ordinal) ||
                    !item.TryGetProperty("result", out var status) || status.GetInt32() != 1)
                    continue;

                var title = item.TryGetProperty("title", out var name) ? name.GetString() ?? id : id;
                int? app = item.TryGetProperty("consumer_app_id", out var appId) ? appId.GetInt32() : null;
                DateTimeOffset? update = item.TryGetProperty("time_updated", out var time) &&
                    time.TryGetInt64(out var seconds) && seconds is > 0 and <= 253402300799L
                        ? DateTimeOffset.FromUnixTimeSeconds(seconds) : null;
                items.Add(new(id, title, app, update, WorkshopDetail.Preview(WorkshopDetail.StringProperty(item, "preview_url")),
                    WorkshopDetail.Summary(WorkshopDetail.StringProperty(item, "description"))));
            }
        }
        return items;
    }
}

