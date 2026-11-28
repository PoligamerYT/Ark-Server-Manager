using ArkManager.Core;
using ArkManager.Infrastructure;
using System.Reflection;

namespace ArkManager.Web;

public sealed class ManagerUpdates(ManagerOptions options, HttpClient client)
{
    private const int MaximumManifestBytes = 64 * 1024;

    public static Version Current { get; } = typeof(ManagerUpdates).Assembly.GetName().Version is { } version
        ? new(version.Major, version.Minor, version.Build) : new(1, 0, 0);
    public static string? Commit { get; } = typeof(ManagerUpdates).Assembly
        .GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion.Split('+').Skip(1).FirstOrDefault();

    public bool Configured => !string.IsNullOrWhiteSpace(options.ReleaseManifestUrl);

    public async Task<ManagerRelease> CheckAsync(CancellationToken token)
    {
        if (!Uri.TryCreate(options.ReleaseManifestUrl, UriKind.Absolute, out var manifest) || !ManagerReleaseManifest.UriIsHttps(manifest))
            throw new ManagerException("Set an HTTPS manager release manifest URL.");
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
        timeout.CancelAfter(TimeSpan.FromSeconds(8));
        using var response = await client.GetAsync(manifest, HttpCompletionOption.ResponseHeadersRead, timeout.Token);
        if (!response.IsSuccessStatusCode)
            throw new ManagerException($"The release manifest returned HTTP {(int)response.StatusCode}.");
        await response.Content.LoadIntoBufferAsync(MaximumManifestBytes, timeout.Token);
        var json = await response.Content.ReadAsStringAsync(timeout.Token);
        var platform = OperatingSystem.IsWindows() ? "win-x64" : "linux-x64";
        return ManagerReleaseManifest.Read(json, manifest, platform);
    }
}
