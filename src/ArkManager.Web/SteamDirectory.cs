using System.Net;
using System.Net.Sockets;
using System.Text.Json;
using ArkManager.Core;

namespace ArkManager.Web;

public sealed class SteamDirectory(ManagerOptions options, HttpClient client)
{
    public bool Configured => !string.IsNullOrWhiteSpace(options.PublicGameAddress);

    public async Task<bool> IsListedAsync(int queryPort, CancellationToken token, bool survivalOfTheFittest = false)
    {
        if (!IPAddress.TryParse(options.PublicGameAddress, out var ip) || ip.AddressFamily != AddressFamily.InterNetwork ||
            IPAddress.IsLoopback(ip) || ip.Equals(IPAddress.Any))
            throw new ManagerException("Configure the external IPv4 address used by Steam.");
        var endpoint = new IPEndPoint(ip, queryPort);
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
        timeout.CancelAfter(TimeSpan.FromSeconds(7));
        var address = "https://api.steampowered.com/ISteamApps/GetServersAtAddress/v1/?addr=" + Uri.EscapeDataString(endpoint.ToString());
        using var reply = await client.GetAsync(address, HttpCompletionOption.ResponseHeadersRead, timeout.Token);
        if (!reply.IsSuccessStatusCode)
            throw new ManagerException($"Steam directory returned HTTP {(int)reply.StatusCode}.");
        await reply.Content.LoadIntoBufferAsync(64 * 1024, timeout.Token);
        await using var stream = await reply.Content.ReadAsStreamAsync(timeout.Token);
        using var document = await JsonDocument.ParseAsync(stream, cancellationToken: timeout.Token);
        if (!document.RootElement.TryGetProperty("response", out var response) ||
            !response.TryGetProperty("success", out var success) || success.ValueKind != JsonValueKind.True ||
            !response.TryGetProperty("servers", out var servers) || servers.ValueKind != JsonValueKind.Array)
            throw new ManagerException("Steam did not return a usable server list.");
        return servers.EnumerateArray().Any(entry => entry.ValueKind == JsonValueKind.Object &&
            entry.TryGetProperty("addr", out var value) && value.ValueKind == JsonValueKind.String && value.GetString() is { } endpointText &&
            IPEndPoint.TryParse(endpointText, out var listed) && listed.Equals(endpoint) &&
            entry.TryGetProperty("appid", out var app) && app.ValueKind == JsonValueKind.Number &&
            app.TryGetInt32(out var appId) && (survivalOfTheFittest
                ? appId is ServerProfile.SurvivalOfTheFittestApp or ServerProfile.SurvivalOfTheFittestServerApp
                : appId is ServerProfile.SurvivalEvolvedApp or ServerProfile.SurvivalEvolvedServerApp));
    }
}
