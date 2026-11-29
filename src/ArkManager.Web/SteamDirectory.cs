using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Text.Json;
using ArkManager.Core;
using ArkManager.Infrastructure;
using Microsoft.Extensions.Caching.Memory;

namespace ArkManager.Web;

public sealed class SteamDirectory(ManagerOptions options, HttpClient client, Storage storage, IMemoryCache cache)
{
    private static readonly object DetectedAddressKey = new();
    private const string InvalidEndpoint = "Enter a public IPv4 address with a query port from 1 to 65535.";
    private string DefaultPath => Storage.SafePath(Path.Combine(storage.Data, "public-game-address.json"));
    public string? DefaultAddress => (ParsePublicAddress(Storage.Read<string>(DefaultPath)) ?? ParsePublicAddress(options.PublicGameAddress))?.ToString();

    public IPEndPoint SaveDefault(string value)
    {
        var endpoint = ParseEndpoint(value) ?? throw new ManagerException(InvalidEndpoint);
        Storage.Save(DefaultPath, endpoint.Address.ToString());
        return endpoint;
    }

    public async Task<string?> DetectAddressAsync(CancellationToken token)
    {
        if (cache.TryGetValue<string>(DetectedAddressKey, out var cached)) return cached;
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
        timeout.CancelAfter(TimeSpan.FromSeconds(4));
        try
        {
            using var reply = await client.GetAsync("https://api.ipify.org/", HttpCompletionOption.ResponseHeadersRead, timeout.Token);
            reply.EnsureSuccessStatusCode();
            await reply.Content.LoadIntoBufferAsync(64, timeout.Token);
            var address = ParsePublicAddress(await reply.Content.ReadAsStringAsync(timeout.Token))?.ToString();
            if (address is null) return null;
            cache.Set(DetectedAddressKey, address, TimeSpan.FromMinutes(5));
            return address;
        }
        catch (HttpRequestException) { return null; }
        catch (OperationCanceledException) when (!token.IsCancellationRequested) { return null; }
    }

    public async Task<(IPEndPoint Endpoint, bool Listed)> CheckAsync(string input, CancellationToken token, bool survivalOfTheFittest = false)
    {
        var endpoint = ParseEndpoint(input) ?? throw new ManagerException(InvalidEndpoint);
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
        timeout.CancelAfter(TimeSpan.FromSeconds(7));
        var url = "https://api.steampowered.com/ISteamApps/GetServersAtAddress/v1/?addr=" + Uri.EscapeDataString(endpoint.ToString());
        using var reply = await client.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, timeout.Token);
        if (!reply.IsSuccessStatusCode)
            throw new ManagerException($"Steam directory returned HTTP {(int)reply.StatusCode}.");
        await reply.Content.LoadIntoBufferAsync(64 * 1024, timeout.Token);
        await using var stream = await reply.Content.ReadAsStreamAsync(timeout.Token);
        using var document = await JsonDocument.ParseAsync(stream, cancellationToken: timeout.Token);
        if (!document.RootElement.TryGetProperty("response", out var response) ||
            !response.TryGetProperty("success", out var success) || success.ValueKind != JsonValueKind.True ||
            !response.TryGetProperty("servers", out var servers) || servers.ValueKind != JsonValueKind.Array)
            throw new ManagerException("Steam did not return a usable server list.");
        var listed = servers.EnumerateArray().Any(entry => entry.ValueKind == JsonValueKind.Object &&
            entry.TryGetProperty("addr", out var value) && value.ValueKind == JsonValueKind.String && value.GetString() is { } endpointText &&
            IPEndPoint.TryParse(endpointText, out var server) && server.Equals(endpoint) &&
            entry.TryGetProperty("appid", out var app) && app.ValueKind == JsonValueKind.Number &&
            app.TryGetInt32(out var appId) && (survivalOfTheFittest
                ? appId is ServerProfile.SurvivalOfTheFittestApp or ServerProfile.SurvivalOfTheFittestServerApp
                : appId is ServerProfile.SurvivalEvolvedApp or ServerProfile.SurvivalEvolvedServerApp));
        return (endpoint, listed);
    }

    internal static IPEndPoint? ParseEndpoint(string value)
    {
        var text = value.Trim();
        var separator = text.IndexOf(':');
        if (separator <= 0 || ParsePublicAddress(text[..separator]) is not { } address ||
            !int.TryParse(text.AsSpan(separator + 1), NumberStyles.None, CultureInfo.InvariantCulture, out var port) || port is < 1 or > 65535)
            return null;
        return new IPEndPoint(address, port);
    }

    private static IPAddress? ParsePublicAddress(string? address)
    {
        var text = address?.Trim();
        if (!IPAddress.TryParse(text, out var ip) || ip.AddressFamily != AddressFamily.InterNetwork || ip.ToString() != text ||
            PanelNetworkAccess.IsLocalNetwork(ip) || ip.GetAddressBytes()[0] is 0 or >= 224)
            return null;
        return ip;
    }
}
