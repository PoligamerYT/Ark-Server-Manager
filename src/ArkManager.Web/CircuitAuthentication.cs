using System.Globalization;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.AspNetCore.Components.Server;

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

public sealed class SessionRegistry
{
    private readonly System.Collections.Concurrent.ConcurrentDictionary<string, long> revoked = new();

    public bool Valid(string id, long expires) =>
        expires > DateTimeOffset.UtcNow.ToUnixTimeSeconds() && !revoked.ContainsKey(id);

    public void Revoke(string id, long expires)
    {
        var now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        foreach (var entry in revoked.Where(entry => entry.Value <= now))
            revoked.TryRemove(entry.Key, out _);
        if (expires > now)
            revoked[id] = expires;
    }
}


