using System.Net.Http.Headers;
using System.Text.RegularExpressions;
using System.Threading.Channels;
using ArkManager.Core;
using ArkManager.Infrastructure;

namespace ArkManager.Web;

public sealed record PluginStatus(string Code, string Name, bool Enabled, string Status, DateTimeOffset? Updated);

public sealed class PluginHub(ManagerOptions options, ServerManager manager, SteamQuery query, Storage storage, ILogger<PluginHub> logger) : BackgroundService
{
    private readonly object gate = new();
    private readonly Dictionary<string, PluginStatus> states = new(StringComparer.OrdinalIgnoreCase);
    private readonly Channel<PluginEvent> events = Channel.CreateBounded<PluginEvent>(new BoundedChannelOptions(128)
    {
        FullMode = BoundedChannelFullMode.DropOldest
    });

    public IReadOnlyList<PluginStatus> Status()
    {
        lock (gate)
            return states.Values.OrderBy(plugin => plugin.Name, StringComparer.OrdinalIgnoreCase).ToArray();
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var targets = Configure();
        if (targets.Length == 0)
            return;

        using var http = new HttpClient(new SocketsHttpHandler { AllowAutoRedirect = false, UseCookies = false });
        manager.OperationFinished += OnOperation;
        using var lifetime = CancellationTokenSource.CreateLinkedTokenSource(stoppingToken);
        var poll = Poll(lifetime.Token);
        try
        {
            await Publish(new("initialize", null, null, null, null), stoppingToken);
            await foreach (var notification in events.Reader.ReadAllAsync(stoppingToken))
                await Publish(notification, stoppingToken);
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { }
        finally
        {
            manager.OperationFinished -= OnOperation;
            lifetime.Cancel();
            try { await poll; }
            catch (OperationCanceledException) when (lifetime.IsCancellationRequested) { }
            using var shutdown = new CancellationTokenSource(TimeSpan.FromSeconds(3));
            await Publish(new("shutdown", null, null, null, null), shutdown.Token);
        }

        Task Publish(PluginEvent notification, CancellationToken token) =>
            Task.WhenAll(targets.Where(target => target.Accepts(notification.Type))
                .Select(target => Deliver(http, target, notification, token)));
    }

    private Target[] Configure()
    {
        var targets = new List<Target>();
        lock (gate)
        {
            foreach (var plugin in options.Plugins.Take(32))
            {
                if (string.IsNullOrEmpty(plugin.Code) || !Regex.IsMatch(plugin.Code, @"\A[A-Za-z0-9_-]{1,40}\z", RegexOptions.CultureInvariant) ||
                    states.ContainsKey(plugin.Code))
                    continue;
                var name = string.IsNullOrWhiteSpace(plugin.Name) ? plugin.Code : plugin.Name.Trim();
                var https = Uri.TryCreate(plugin.Endpoint, UriKind.Absolute, out var endpoint) && ManagerReleaseManifest.UriIsHttps(endpoint) &&
                    (string.IsNullOrEmpty(plugin.Token) || Regex.IsMatch(plugin.Token, @"\A[A-Za-z0-9._~+/\-=]{1,512}\z", RegexOptions.CultureInvariant));
                var valid = plugin.LegacyAlertSpool ? OperatingSystem.IsWindows() && string.IsNullOrWhiteSpace(plugin.Endpoint) : https;
                states.Add(plugin.Code, new(plugin.Code, name, plugin.Enabled, !plugin.Enabled ? "Disabled" :
                    valid ? "Waiting for initialization" : "Invalid endpoint or token", null));
                if (plugin.Enabled && valid)
                    targets.Add(new(plugin.Code, endpoint, plugin.LegacyAlertSpool, plugin.Token, plugin.Events.ToHashSet(StringComparer.OrdinalIgnoreCase)));
            }
        }
        return targets.ToArray();
    }

    private async Task Deliver(HttpClient http, Target target, PluginEvent notification, CancellationToken stoppingToken)
    {
        try
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(stoppingToken);
            timeout.CancelAfter(TimeSpan.FromSeconds(8));
            var profiles = notification.Type == "initialize" ? manager.Profiles().Select(profile => new { profile.Id, profile.Name }).ToArray() : null;
            var payload = new
            {
                schema = 1,
                plugin = target.Code,
                at = DateTimeOffset.UtcNow,
                type = notification.Type,
                profileId = notification.ProfileId,
                profile = notification.ProfileName,
                operation = notification.Operation,
                succeeded = notification.Succeeded,
                value = notification.Value,
                profiles
            };
            if (target.LegacySpool)
            {
                WriteSpool(target.Code, payload);
                Mark(target.Code, "Queued locally");
                return;
            }
            using var request = new HttpRequestMessage(HttpMethod.Post, target.Endpoint);
            if (!string.IsNullOrEmpty(target.Token))
                request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", target.Token);
            request.Content = JsonContent.Create(payload);
            using var response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, timeout.Token);
            Mark(target.Code, response.IsSuccessStatusCode ? "Connected" : $"HTTP {(int)response.StatusCode}");
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { }
        catch (Exception exception)
        {
            Mark(target.Code, "Delivery failed");
            logger.LogWarning("Plug-in {Plugin} event delivery failed ({ErrorType}).", target.Code, exception.GetType().Name);
        }
    }

    private void WriteSpool(string code, object payload)
    {
        var root = Storage.SafePath(Path.Combine(storage.Data, "legacy-plugin-events", code));
        Directory.CreateDirectory(root);
        var pending = new DirectoryInfo(root).EnumerateFiles("*.json").Where(file =>
            !file.Attributes.HasFlag(FileAttributes.ReparsePoint)).OrderBy(file => file.Name, StringComparer.Ordinal).ToArray();
        foreach (var expired in pending.Take(Math.Max(0, pending.Length - 511)))
            File.Delete(Storage.SafePath(expired.FullName));
        var name = DateTime.UtcNow.Ticks.ToString("D19", System.Globalization.CultureInfo.InvariantCulture) +
            "-" + Guid.NewGuid().ToString("N") + ".json";
        Storage.Save(Storage.SafePath(Path.Combine(root, name)), payload);
    }

    private void Mark(string code, string status)
    {
        lock (gate)
            states[code] = states[code] with { Status = status, Updated = DateTimeOffset.UtcNow };
    }

    private void OnOperation(OperationNotice notice)
    {
        var type = notice.Succeeded ? notice.Operation switch
        {
            Operation.Start => "startup",
            Operation.Stop or Operation.ForceStop => "shutdown",
            Operation.Restart or Operation.RestartIfRunning => "restart",
            Operation.Backup or Operation.BackupAndRestart or Operation.BackupLive => "backup",
            Operation.Update or Operation.UpdateAndRestart or Operation.StopAndUpdate or Operation.ShutdownUpdateRestart or Operation.InstallMods => "updateResults",
            Operation.Announce => "announcement",
            _ => "operation"
        } : "error";
        events.Writer.TryWrite(new(type, notice.ProfileId, notice.Profile, notice.Operation.ToString(), notice.Succeeded));
    }

    private async Task Poll(CancellationToken token)
    {
        var previous = new Dictionary<Guid, (string State, int? Players)>();
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(30));
        while (await timer.WaitForNextTickAsync(token))
        {
            try
            {
                var profiles = manager.Profiles();
                foreach (var removed in previous.Keys.Except(profiles.Select(profile => profile.Id)).ToArray())
                    previous.Remove(removed);
                foreach (var profile in profiles)
                {
                    var status = manager.Status(profile.Id);
                    int? players = null;
                    if (status.Pid is not null)
                    {
                        try { players = (await query.ReadAsync(ServerManager.LocalAddress(profile), profile.QueryPort, token))?.Players; }
                        catch (Exception exception) when (!token.IsCancellationRequested &&
                            exception is ManagerException or System.Net.Sockets.SocketException or OperationCanceledException) { }
                    }
                    if (previous.TryGetValue(profile.Id, out var old) && old.State != status.State)
                        events.Writer.TryWrite(new("serverStatusChange", profile.Id, profile.Name, null, null, status.State));
                    if (previous.TryGetValue(profile.Id, out old) && players is int count && old.Players != count)
                        events.Writer.TryWrite(new("onlinePlayerCountChanged", profile.Id, profile.Name, null, null, count));
                    previous[profile.Id] = (status.State, players);
                }
            }
            catch (Exception exception) when (!token.IsCancellationRequested)
            {
                logger.LogDebug("Plug-in status polling failed ({ErrorType}).", exception.GetType().Name);
            }
        }
    }

    private sealed record PluginEvent(string Type, Guid? ProfileId, string? ProfileName, string? Operation, bool? Succeeded, object? Value = null);

    private sealed record Target(string Code, Uri? Endpoint, bool LegacySpool, string? Token, HashSet<string> Events)
    {
        public bool Accepts(string type) => type is "initialize" or "shutdown" || Events.Count == 0 || Events.Contains(type);
    }
}
