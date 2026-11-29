using ArkManager.Core;
using ArkManager.Web;
using System.Net;

namespace ArkManager.Tests;

public sealed class DistributionTests
{
    [Fact]
    public void GitHubReleaseNotesRenderMarkdownWithSafeLinks()
    {
        const string markdown = """
            ## Changes

            - **Ready** with `RCON`
            - [Details](https://example.com/changes)
            - [Unsafe URL](javascript:example)

            <script>example</script>
            """;
        var rendered = ReleaseNotesMarkdown.Render(markdown, new Uri("https://github.com/example/repo/releases/tag/v1.0.0"));
        Assert.Contains("<h2>Changes</h2>", rendered);
        Assert.Contains("<li><strong>Ready</strong> with <code>RCON</code></li>", rendered);
        Assert.Contains("href=\"https://example.com/changes\"", rendered);
        Assert.DoesNotContain("href=\"javascript:", rendered);
        Assert.DoesNotContain("<script>", rendered);
    }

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

    [Fact]
    public void TekUpstreamReleaseAcceptsOnlyTheDocumentedOfficialLibraries()
    {
        var json = """
            {
              "tag_name":"v1.1.1.0",
              "draft":false,
              "prerelease":false,
              "published_at":"2022-10-29T12:12:00Z",
              "html_url":"https://github.com/Nuclearistt/TEKWrapper/releases/tag/v1.1.1.0",
              "body":"Release notes",
              "assets":[
                {"name":"libsteam_api.so","size":24584,"digest":null,
                 "browser_download_url":"https://github.com/Nuclearistt/TEKWrapper/releases/download/v1.1.1.0/libsteam_api.so"},
                {"name":"steam_api64.dll","size":93872,"digest":null,
                 "browser_download_url":"https://github.com/Nuclearistt/TEKWrapper/releases/download/v1.1.1.0/steam_api64.dll"},
                {"name":"unrelated.zip","size":10,"digest":null,
                 "browser_download_url":"https://github.com/Nuclearistt/TEKWrapper/releases/download/v1.1.1.0/unrelated.zip"}
              ]
            }
            """;
        var release = TekUpstreamReleases.Read(json);
        Assert.Equal(new Version(1, 1, 1, 0), release.Version);
        Assert.Equal(["libsteam_api.so", "steam_api64.dll"], release.Assets.Select(asset => asset.Name));
        Assert.All(release.Assets, asset => Assert.Null(asset.Sha256));
    }

    [Fact]
    public void TekUpstreamReleaseRejectsPrereleasesAndForeignAssetLinks()
    {
        var json = """
            {"tag_name":"v1.1.1.0","draft":false,"prerelease":false,
             "html_url":"https://github.com/Nuclearistt/TEKWrapper/releases/tag/v1.1.1.0","assets":[
               {"name":"libsteam_api.so","size":24584,"browser_download_url":"https://github.com/Nuclearistt/TEKWrapper/releases/download/v1.1.1.0/libsteam_api.so"},
               {"name":"steam_api64.dll","size":93872,"browser_download_url":"https://github.com/Nuclearistt/TEKWrapper/releases/download/v1.1.1.0/steam_api64.dll"}]}
            """;
        Assert.Throws<ManagerException>(() =>
            TekUpstreamReleases.Read(json.Replace("\"prerelease\":false", "\"prerelease\":true")));
        Assert.Throws<ManagerException>(() =>
            TekUpstreamReleases.Read(json.Replace(
                "https://github.com/Nuclearistt/TEKWrapper/releases/download/v1.1.1.0/libsteam_api.so",
                "https://example.com/libsteam_api.so")));
    }

    [Fact]
    public void TekRecoveryRestoresTheOriginalPrimaryAndCompanionLayout()
    {
        var root = Path.Combine(Path.GetTempPath(), "tek-recovery-" + Guid.NewGuid().ToString("N"));
        try
        {
            var paths = TekWrapperRecovery.Paths(root);
            Directory.CreateDirectory(Path.GetDirectoryName(paths.Primary)!);
            Directory.CreateDirectory(Path.GetDirectoryName(paths.Companion)!);
            File.WriteAllText(paths.Primary, "stock steam api");
            var native = new TekNativeState(TekNativeCondition.NotInstalled, true, "Windows", "X64",
                true, false, new string('a', 64), null, null, "stock", [], DateTimeOffset.UtcNow);
            var backup = TekWrapperRecovery.CreateBackup(paths, Path.Combine(root, "state"),
                "test", null, native);
            File.WriteAllText(paths.Companion, "generated companion");
            File.WriteAllText(paths.Primary, "wrapper");

            TekWrapperRecovery.RestoreBackup(paths, Path.Combine(root, "state"), backup);

            Assert.Equal("stock steam api", File.ReadAllText(paths.Primary));
            Assert.False(File.Exists(paths.Companion));
            Assert.NotNull(TekWrapperRecovery.ReadBackup(Path.Combine(root, "state"), backup));
        }
        finally
        {
            if (Directory.Exists(root)) Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void TekRecoveryUsesTheDocumentedWindowsAndLinuxLayouts()
    {
        var root = Path.Combine(Path.GetTempPath(), "tek-layout-fixture");
        var windows = TekWrapperRecovery.Paths(root, windows: true);
        var linux = TekWrapperRecovery.Paths(root, windows: false);

        Assert.EndsWith(Path.Combine("Engine", "Binaries", "ThirdParty", "Steamworks", "Steamv132", "Win64",
            "steam_api64.dll"), windows.Primary);
        Assert.EndsWith(Path.Combine("ShooterGame", "Binaries", "Win64", "steam_api64_o.dll"),
            windows.Companion);
        Assert.EndsWith(Path.Combine("ShooterGame", "Binaries", "Linux", "libsteam_api.so"), linux.Primary);
        Assert.EndsWith(Path.Combine("ShooterGame", "Binaries", "Linux", "libsteam_api_o.so"),
            linux.Companion);
    }

    [Theory]
    [InlineData("127.0.0.1", "localhost", true, false, false, true)]
    [InlineData("192.168.1.25", "192.168.1.10", true, false, false, true)]
    [InlineData("10.20.30.40", "arkserver.lan", true, false, false, true)]
    [InlineData("192.168.1.25", "public.example", true, false, false, false)]
    [InlineData("203.0.113.20", "203.0.113.10", true, false, false, false)]
    [InlineData("203.0.113.20", "manager.example", false, true, true, true)]
    [InlineData("192.168.1.25", "192.168.1.10", false, false, false, false)]
    public void PanelAccessDefaultsToLocalNetworkWithoutExposingPublicHttp(
        string remote, string host, bool allowLocal, bool allowRemote, bool https, bool expected)
    {
        Assert.Equal(expected, PanelNetworkAccess.Allowed(allowRemote, allowLocal, https,
            IPAddress.Parse(remote), host));
    }
}
