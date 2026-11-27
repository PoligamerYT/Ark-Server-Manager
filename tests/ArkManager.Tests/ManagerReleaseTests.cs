using ArkManager.Core;
using ArkManager.Infrastructure;

namespace ArkManager.Tests;

public sealed class ManagerReleaseTests
{
    [Fact]
    public void ManifestSelectsPlatformAndResolvesPackageOnTheFeedOrigin()
    {
        var manifest = new Uri("https://updates.example/ark/current.json");
        var hash = new string('a', 64);
        var json = $$"""
            {
              "version":"1.4.0",
              "assets":{
                "win-x64":{"url":"ark.zip","sha256":"{{hash}}"},
                "linux-x64":{"url":"ark.tar.gz","sha256":"{{hash}}"}
              }
            }
            """;
        var release = ManagerReleaseManifest.Read(json, manifest, "linux-x64");
        Assert.Equal(new Version(1, 4, 0), release.Version);
        Assert.Equal(new Uri("https://updates.example/ark/ark.tar.gz"), release.Package);
        Assert.Equal(hash.ToUpperInvariant(), release.Sha256);
    }

    [Theory]
    [InlineData("http://updates.example/ark.zip")]
    [InlineData("https://a.example/ark.zip")]
    [InlineData("https://someone@updates.example/ark.zip")]
    [InlineData("https://updates.example:9443/ark.zip")]
    public void ManifestRejectsPackagesOutsideTheFeedOrigin(string package)
    {
        var manifest = new Uri("https://updates.example/ark/current.json");
        var json = System.Text.Json.JsonSerializer.Serialize(new
        {
            version = "1.4.0",
            assets = new Dictionary<string, object>
            {
                ["win-x64"] = new { url = package, sha256 = new string('a', 64) }
            }
        });
        Assert.Throws<ManagerException>(() => ManagerReleaseManifest.Read(json, manifest, "win-x64"));
    }
}
