using ArkManager.Core;
using ArkManager.Web;

namespace ArkManager.Tests;

public sealed class DistributionTests
{
    [Fact]
    public void TekMetadataPreservesEmptyNameAndPublishesOnlyDocumentedFields()
    {
        var root = TekMetadata.PublicDocument("""
            { "ServerName":"", "Unknown":"sensitive", "ServerDescription":{"Taming":2.5,"Token":"sensitive"} }
            """, """{ "ServerName":"shared", "ClusterName":"Cluster", "ClusterDescription":{"Other":["One"]} }""");
        Assert.Equal("", root["ServerName"]!.GetValue<string>());
        Assert.Equal("Cluster", root["ClusterName"]!.GetValue<string>());
        Assert.DoesNotContain("sensitive", root.ToJsonString());
        Assert.Equal(2.5, root["ServerDescription"]!["Taming"]!.GetValue<double>());
    }

    [Theory]
    [InlineData("{\"ServerName\":\"a\",\"ServerName\":\"b\"}")]
    [InlineData("{\"Discord\":\"https://discord.gg.attacker.example/invite\"}")]
    [InlineData("{\"ServerDescription\":{\"Other\":[\"1\",\"2\",\"3\",\"4\",\"5\",\"6\",\"7\"]}}")]
    [InlineData("{\"ServerDescription\":{\"Taming\":\"2\"}}")]
    public void InvalidTekFieldsAreRejected(string json) => Assert.Throws<ManagerException>(() => TekMetadata.Parse(json));

    [Fact]
    public void GitHubUsesOnlyMatchingStableAssetsWithDigest()
    {
        var digest = new string('a', 64);
        var json = $$"""
            {"tag_name":"v2.10.0","draft":false,"prerelease":false,"assets":[{
            "id":42,"name":"ark-manager-web-linux-x64.tar.gz","digest":"sha256:{{digest}}",
            "browser_download_url":"https://github.com/PoligamerYT/Ark-Server-Manager/releases/download/v2.10.0/ark-manager-web-linux-x64.tar.gz"}]}
            """;
        var release = GitHubManagerReleases.Read(json, "linux-x64", authenticated: true);
        Assert.True(release.Version > new Version(2, 9, 1));
        Assert.Equal("api.github.com", release.Package.Host);
        Assert.Equal(digest, release.Sha256);
        Assert.Throws<ManagerException>(() => GitHubManagerReleases.Read(json, "linux-arm64"));
        Assert.Throws<ManagerException>(() => GitHubManagerReleases.Read(json.Replace("\"prerelease\":false", "\"prerelease\":true"), "linux-x64"));
        Assert.Throws<ManagerException>(() => GitHubManagerReleases.Read(json.Replace("sha256:", "sha512:"), "linux-x64"));
    }
}
