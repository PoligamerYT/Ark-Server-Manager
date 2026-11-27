using System.Globalization;
using System.Text.Json;
using ArkManager.Core;

namespace ArkManager.Infrastructure;

public sealed record WorkshopDetail(string Id, string Title, int? AppId, DateTimeOffset? Updated);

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
                items.Add(new(id, title, app, update));
            }
        }
        return items;
    }
}

