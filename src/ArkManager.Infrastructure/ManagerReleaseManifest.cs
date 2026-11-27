using System.Text.Json;
using ArkManager.Core;

namespace ArkManager.Infrastructure;

public sealed record ManagerRelease(Version Version, Uri Package, string Sha256);

public static class ManagerReleaseManifest
{
    public static ManagerRelease Read(string json, Uri manifest, string platform)
    {
        using var document = JsonDocument.Parse(json);
        var root = document.RootElement;
        if (!UriIsHttps(manifest) || root.ValueKind != JsonValueKind.Object ||
            !root.TryGetProperty("version", out var versionText) || versionText.ValueKind != JsonValueKind.String ||
            !Version.TryParse(versionText.GetString(), out var version) || version.Build < 0 || version.Revision >= 0 ||
            !root.TryGetProperty("assets", out var assets) || assets.ValueKind != JsonValueKind.Object ||
            !assets.TryGetProperty(platform, out var entry) || entry.ValueKind != JsonValueKind.Object ||
            !entry.TryGetProperty("url", out var url) || url.ValueKind != JsonValueKind.String ||
            !Uri.TryCreate(manifest, url.GetString(), out var package) || !UriIsHttps(package) ||
            package.IdnHost != manifest.IdnHost || package.Port != manifest.Port ||
            !entry.TryGetProperty("sha256", out var hash) || hash.ValueKind != JsonValueKind.String ||
            hash.GetString() is not { Length: 64 } checksum || !checksum.All(Uri.IsHexDigit))
            throw new ManagerException("The release manifest is invalid or has no package for this platform.");
        return new(version, package, checksum.ToUpperInvariant());
    }

    public static bool UriIsHttps(Uri address) => address.IsAbsoluteUri && address.Scheme == Uri.UriSchemeHttps &&
        address.UserInfo.Length == 0 && address.Fragment.Length == 0 && address.Host.Length > 0;
}
