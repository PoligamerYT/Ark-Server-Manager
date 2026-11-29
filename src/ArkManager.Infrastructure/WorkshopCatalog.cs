using System.Globalization;
using System.Net;
using System.Text.Json;
using System.Text.RegularExpressions;
using ArkManager.Core;

namespace ArkManager.Infrastructure;

public sealed record WorkshopPage(IReadOnlyList<WorkshopDetail> Items, int Total);

public sealed class WorkshopCatalog(Storage storage)
{
    public const int PageSize = 30;
    public const int MaxPage = 1000;
    public const int MaxCacheBytes = 32_000_000;
    private const string Endpoint = "https://steamcommunity.com/workshop/browse/";
    private static readonly Regex PageData = new("""<script\b[^>]*\bid="valve-ssr-data"[^>]*>(.*?)</script>""",
        RegexOptions.Singleline | RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1));
    private static readonly HttpClient Client = new(new HttpClientHandler
    {
        AllowAutoRedirect = false, UseCookies = false, AutomaticDecompression = DecompressionMethods.All
    })
    {
        Timeout = TimeSpan.FromSeconds(20),
        MaxResponseContentBufferSize = 4_000_000
    };
    private readonly object gate = new();
    private readonly Dictionary<int, WorkshopDetail[]> cached = new();
    private string CachePath(int game) => Path.Combine(storage.Data,
        game == ServerProfile.SurvivalEvolvedApp ? "workshop-catalog.json" : FormattableString.Invariant($"workshop-catalog-{game}.json"));

    public static string CommunityUrl(string query, int page = 1, int game = ServerProfile.SurvivalEvolvedApp)
    {
        var sort = string.IsNullOrWhiteSpace(query) ? "mostrecent" : "textsearch";
        return FormattableString.Invariant($"{Endpoint}?appid={game}&browsesort={sort}&searchtext={Uri.EscapeDataString(query)}&numperpage={PageSize}&p={page}");
    }

    public async Task<int> ImportAsync(Stream input, CancellationToken token, int game = ServerProfile.SurvivalEvolvedApp)
    {
        using var json = await JsonDocument.ParseAsync(input, cancellationToken: token);
        if (json.RootElement.ValueKind != JsonValueKind.Object ||
            !json.RootElement.TryGetProperty("publishedfiledetails", out var entries) || entries.ValueKind != JsonValueKind.Array)
            throw new ManagerException(FormattableString.Invariant($"Select a desktop ASM workshopcache_{game}.json file."));
        var items = ReadItems(entries, game);
        if (items.Length == 0)
            throw new ManagerException("The cache contains no Workshop items for this ARK edition.");
        lock (gate)
        {
            Storage.Save(CachePath(game), items);
            cached[game] = items;
        }
        return items.Length;
    }

    public async Task<WorkshopPage> SearchAsync(string query, int page, bool steam, CancellationToken token,
        int game = ServerProfile.SurvivalEvolvedApp)
    {
        query = query.Trim();
        if (query.Length > 120 || query.Any(char.IsControl) || page is < 1 or > MaxPage)
            throw new ManagerException("Use a search of up to 120 characters and a valid page number.");
        if (!steam)
        {
            WorkshopDetail[] items;
            lock (gate)
            {
                if (!cached.TryGetValue(game, out items!))
                    cached[game] = items = Storage.Read<WorkshopDetail[]>(CachePath(game)) ?? [];
            }
            var matches = items.Where(item => item.Title.Contains(query, StringComparison.OrdinalIgnoreCase) ||
                item.Id.Contains(query, StringComparison.Ordinal)).OrderByDescending(item => item.Updated).ThenBy(item => item.Title).ToArray();
            return new(matches.Skip((page - 1) * PageSize).Take(PageSize).ToArray(), matches.Length);
        }
        var content = await Client.GetStringAsync(CommunityUrl(query, page, game), token);
        return ReadCommunityPage(content, game);
    }

    private static WorkshopPage ReadCommunityPage(string content, int game)
    {
        const string unavailable = "Steam Community did not return a readable Workshop page. Open the search in Steam or browse an imported cache.";
        var match = PageData.Match(content);
        if (!match.Success) throw new ManagerException(unavailable);
        try
        {
            using var page = JsonDocument.Parse(match.Groups[1].Value);
            var json = page.RootElement.GetProperty("renderContext").GetProperty("queryData").GetString();
            using var cache = JsonDocument.Parse(json ?? "{}");
            foreach (var entry in cache.RootElement.GetProperty("queries").EnumerateArray())
            {
                if (!entry.TryGetProperty("queryKey", out var key) || key.ValueKind != JsonValueKind.Array || key.GetArrayLength() == 0 ||
                    key[0].ValueKind != JsonValueKind.String || key[0].GetString() != "workshop_browse") continue;
                var data = entry.GetProperty("state").GetProperty("data");
                var rows = ReadItems(data.GetProperty("results"), game);
                return new(rows, Math.Max(data.GetProperty("total_count").GetInt32(), rows.Length));
            }
        }
        catch (Exception exception) when (exception is JsonException or KeyNotFoundException or InvalidOperationException or FormatException)
        {
            throw new ManagerException(unavailable);
        }
        throw new ManagerException(unavailable);
    }

    private static WorkshopDetail[] ReadItems(JsonElement files, int game)
    {
        var appText = game.ToString(CultureInfo.InvariantCulture);
        var items = new Dictionary<string, WorkshopDetail>(StringComparer.Ordinal);
        foreach (var entry in files.EnumerateArray())
        {
            if (entry.ValueKind != JsonValueKind.Object || !entry.TryGetProperty("publishedfileid", out var idValue) ||
                idValue.ValueKind != JsonValueKind.String || idValue.GetString() is not { } id ||
                !ulong.TryParse(id, NumberStyles.None, CultureInfo.InvariantCulture, out var numericId) || numericId == 0 ||
                numericId.ToString(CultureInfo.InvariantCulture) != id || !entry.TryGetProperty("consumer_appid", out var app) ||
                !(app.ValueKind == JsonValueKind.Number && app.TryGetInt32(out var appId) && appId == game ||
                  app.ValueKind == JsonValueKind.String && app.GetString() == appText)) continue;
            if (entry.TryGetProperty("result", out var status) && status.ValueKind == JsonValueKind.Number &&
                status.TryGetInt32(out var success) && success != 1) continue;
            if (entry.TryGetProperty("file_type", out var type) && type.ValueKind == JsonValueKind.Number &&
                type.TryGetInt32(out var fileType) && fileType != 0) continue;
            var title = entry.TryGetProperty("title", out var label) && label.ValueKind == JsonValueKind.String &&
                label.GetString()?.Trim() is { Length: > 0 and <= 512 } text ? text : id;
            DateTimeOffset? updated = entry.TryGetProperty("time_updated", out var time) && time.ValueKind == JsonValueKind.Number &&
                time.TryGetInt64(out var value) && value is > 0 and <= 253402300799 ? DateTimeOffset.FromUnixTimeSeconds(value) : null;
            var preview = WorkshopDetail.Preview(WorkshopDetail.StringProperty(entry, "preview_url"));
            var summary = WorkshopDetail.Summary(WorkshopDetail.StringProperty(entry, "short_description") ?? WorkshopDetail.StringProperty(entry, "description"));
            items.TryAdd(id, new(id, title, game, updated, preview, summary));
        }
        return items.Values.ToArray();
    }
}
