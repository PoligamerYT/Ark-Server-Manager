using System.Globalization;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.AspNetCore.Components.Server;
using ArkManager.Infrastructure;

namespace ArkManager.Web;

public sealed class CircuitAuthentication(ILoggerFactory loggerFactory, SessionRegistry sessions, AdminAccount account)
    : RevalidatingServerAuthenticationStateProvider(loggerFactory)
{
    protected override TimeSpan RevalidationInterval => TimeSpan.FromSeconds(20);

    protected override Task<bool> ValidateAuthenticationStateAsync(AuthenticationState authenticationState, CancellationToken cancellationToken)
    {
        var user = authenticationState.User;
        var id = user.FindFirst("ark-session")?.Value;
        var expires = user.FindFirst("ark-expiry")?.Value;
        return Task.FromResult(id is not null && long.TryParse(expires, NumberStyles.None, CultureInfo.InvariantCulture, out var ticks)
            && sessions.Valid(id, ticks) && account.IsCurrent(user.FindFirst("ark-account")?.Value));
    }
}

public sealed class SessionRegistry(Storage storage)
{
    private readonly object gate = new();
    private readonly string path = Path.Combine(storage.Data, "revoked-sessions.json");
    private Dictionary<string, long>? revoked;
    private Dictionary<string, long> Load() => revoked ??= Storage.Read<Dictionary<string, long>>(path) ?? [];

    public bool Valid(string id, long expires)
    {
        lock (gate)
            return expires > DateTimeOffset.UtcNow.ToUnixTimeSeconds() && !Load().ContainsKey(id);
    }

    public void Revoke(string id, long expires)
    {
        lock (gate)
        {
            var now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            var next = Load().Where(entry => entry.Value > now).ToDictionary();
            if (expires > now) next[id] = expires;
            Storage.Save(path, next);
            revoked = next;
        }
    }
}


