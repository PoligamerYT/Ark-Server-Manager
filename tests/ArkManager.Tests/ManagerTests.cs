using System.IO.Compression;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.Configuration;
using ArkManager.Core;
using ArkManager.Infrastructure;
using ArkManager.Web;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Caching.Memory;

namespace ArkManager.Tests;

public sealed class ManagerTests : IDisposable
{
    private readonly string directory = Path.Combine(Path.GetTempPath(), "ark-manager-tests-" + Guid.NewGuid().ToString("N"));

    [Theory]
    [InlineData("http", false)]
    [InlineData("https", true)]
    public void WorkshopRemembersSignInOnLanAddresses(string scheme, bool secure)
    {
        var (_, storage) = Create();
        using var cache = new MemoryCache(new MemoryCacheOptions());
        var state = new CommunityState(new EphemeralDataProtectionProvider(), storage, cache);
        var context = new DefaultHttpContext();
        context.Request.Scheme = scheme;
        context.Request.Host = new HostString("192.168.1.10", 5080);
        context.Connection.RemoteIpAddress = IPAddress.Parse("192.168.1.25");
        var challenge = new CommunityChallenge("workshop-user", DateTimeOffset.UtcNow, 0, "", "fixture-nonce", "");

        state.Challenge(context, challenge);
        state.Session(context, "fixture-secret", DateTimeOffset.UtcNow.AddHours(1));

        var cookies = context.Response.Headers.SetCookie;
        Assert.Equal(2, cookies.Count);
        Assert.All(cookies, cookie =>
        {
            var attributes = cookie!.Split(';', StringSplitOptions.TrimEntries).Skip(1).ToArray();
            Assert.Equal(secure, attributes.Contains("secure", StringComparer.OrdinalIgnoreCase));
            Assert.Contains("httponly", attributes, StringComparer.OrdinalIgnoreCase);
            Assert.Contains("samesite=strict", attributes, StringComparer.OrdinalIgnoreCase);
        });
        context.Request.Headers.Cookie = string.Join("; ", cookies.Select(cookie => cookie!.Split(';', 2)[0]));
        Assert.Equal(challenge, state.Challenge(context));
        Assert.Equal("fixture-secret", state.Session(context)?.Secret);
    }

    [Fact]
    public void PrivateTemplatesWithoutShareableOverridesCanIncludeOnlyMods()
    {
        var (manager, storage) = Create();
        var library = new ProfileTemplateLibrary(storage, manager, new ScheduleStore(storage, manager));
        var source = manager.Save(new() { Name = "Default template" });
        var config = manager.ReadConfig(source.Id, "GameUserSettings");
        manager.SaveConfig(source.Id, "GameUserSettings", config with
        {
            Text = "[ServerSettings]\nServerPassword=private\nActiveMods=100,200\n"
        });
        library.SavePrivate(source.Id, "Defaults");
        var key = library.List().Single(item => item.CommunityId is null).Key;

        var defaults = library.Publication(key, false);
        Assert.Equal(CommunityPreset.EmptyPackage, defaults.Package);
        Assert.Empty(defaults.Mods);
        Assert.Empty(CommunityPreset.NewProfileFiles(defaults.Package));

        var modsOnly = library.Publication(key, true);
        Assert.Equal(CommunityPreset.EmptyPackage, modsOnly.Package);
        var notes = CommunityModList.Read(CommunityModList.Attach("Load order", modsOnly.Mods, noOverrides: true));
        Assert.Equal("Load order", notes.Notes);
        Assert.True(notes.NoOverrides);
        Assert.Equal(new[] { "100", "200" }, notes.Mods);
        library.Install(new string('a', 32), "1", "Mods only", modsOnly.Package, notes.Mods);
        var installed = library.Open(library.List().Single(item => item.CommunityId == new string('a', 32)).Key);
        Assert.Equal("100,200", IniDocument.Get(installed.Files["GameUserSettings"], "ServerSettings", "ActiveMods"));

        var target = manager.Save(new() { Name = "Existing server" });
        var original = manager.ReadConfig(target.Id, "GameUserSettings");
        manager.SaveConfig(target.Id, "GameUserSettings", original with { Text = "[ServerSettings]\nXPMultiplier=7\n" });
        var preview = CommunityPreset.Preview(manager, target.Id, "fixture", "1", modsOnly.Package,
            CommunityPreset.Hash(modsOnly.Package), notes.Mods);
        Assert.Collection(preview.Differences, setting => Assert.Equal(CommunityPreset.ModSelection, setting.Index));
        CommunityPreset.Apply(manager, preview, new HashSet<int> { CommunityPreset.ModSelection });
        var applied = manager.ReadConfig(target.Id, "GameUserSettings").Text;
        Assert.Equal("7", IniDocument.Get(applied, "ServerSettings", "XPMultiplier"));
        Assert.Equal("100,200", IniDocument.Get(applied, "ServerSettings", "ActiveMods"));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task CommunityDownloadOnlyRemovesCarrierForMatchingNoOverrideRelease(bool noOverrides)
    {
        var notes = CommunityModList.Attach("Release notes", [], noOverrides);
        using var handler = new CommunityDownloadFixture(notes);
        using var client = new HttpClient(handler);
        using var cache = new MemoryCache(new MemoryCacheOptions());
        var cloud = new CommunityCloud(client, new ConfigurationBuilder().Build(), cache);
        var item = await cloud.Download(new string('a', 32), "1", CancellationToken.None);
        var expected = noOverrides ? CommunityPreset.EmptyPackage : CommunityPreset.EmptyPackageCarrier;
        Assert.Equal(expected, item.Package);
        Assert.Equal(CommunityPreset.Hash(expected), item.Hash);
        Assert.Equal(new[] { "download", "detail" }, handler.Actions);
    }

    private sealed class CommunityDownloadFixture(string notes) : HttpMessageHandler
    {
        public List<string> Actions { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var wrapper = await request.Content!.ReadFromJsonAsync<JsonElement>(cancellationToken);
            using var body = JsonDocument.Parse(wrapper.GetProperty("body").GetString()!);
            var action = body.RootElement.GetProperty("action").GetString()!;
            Actions.Add(action);
            var package = CommunityPreset.EmptyPackageCarrier;
            var hash = CommunityPreset.Hash(package);
            object response = action switch
            {
                "download" => new { package, hash, version = "1" },
                "detail" => new { versions = new[] { new { version = "1", changelog = notes, hash } } },
                _ => throw new InvalidOperationException(action)
            };
            return new HttpResponseMessage(System.Net.HttpStatusCode.Created)
            {
                Content = JsonContent.Create(new { responseStatusCode = 200, responseBody = JsonSerializer.Serialize(response) })
            };
        }
    }

    [Fact]
    public async Task PlannedTekWrapperInstallWaitsForServerFilesAndCanBeCleared()
    {
        var (manager, _) = Create();
        var profile = manager.Save(new ServerProfile { TekWrapperInstallPending = true });
        using var cache = new MemoryCache(new MemoryCacheOptions());
        using var http = new HttpClient(new RejectUnexpectedNetwork());
        var installer = new TekWrapperInstaller(manager, new TekUpstreamReleases(http, cache), http);
        await installer.InstallFromTemplateAsync(profile.Id, CancellationToken.None);
        Assert.True(manager.Profile(profile.Id).TekWrapperInstallPending);
        manager.ClearTekWrapperInstallRequest(profile.Id);
        manager.Save(profile with { MaxPlayers = 25 });
        Assert.False(manager.Profile(profile.Id).TekWrapperInstallPending);
    }

    private sealed class RejectUnexpectedNetwork : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            throw new InvalidOperationException("A template with missing server files must not start a download.");
    }

    [Fact]
    public void PrivateTemplatesCanBeEditedAndRemovedAndOnlyTheirShareableValuesArePublished()
    {
        var (manager, storage) = Create();
        var library = new ProfileTemplateLibrary(storage, manager, new ScheduleStore(storage, manager));
        var source = manager.Save(new() { Name = "Private profile", MaxPlayers = 54 });
        var original = manager.ReadConfig(source.Id, "GameUserSettings");
        manager.SaveConfig(source.Id, "GameUserSettings", original with
        {
            Text = "[ServerSettings]\nXPMultiplier=2\nTamingSpeedMultiplier=4\nServerPassword=secret\n"
        });
        library.SavePrivate(source.Id, "Draft");
        var key = library.List().Single(item => item.CommunityId is null).Key;
        var editor = library.EditPrivate(key);
        Assert.Contains("ServerPassword=secret", editor.Content.Files["GameUserSettings"]);
        Assert.NotNull(editor.Content.Profile);
        Assert.Equal("{\"v\":1,\"g\":\"ase\",\"s\":{\"3\":2,\"4\":4}}", library.Publication(key, false).Package);
        Assert.Throws<ManagerException>(() => library.Publication("official:pve", true));
        Assert.Throws<ManagerException>(() => library.RemovePrivate("official:pve", editor.Revision));

        editor.Content.Files["GameUserSettings"] = "[ServerSettings]\nXPMultiplier=3\nTamingSpeedMultiplier=4\nServerPassword=new-secret\nActiveMods=123,456\n";
        var profile = editor.Content.Profile! with { MaxPlayers = 77 };
        library.UpdatePrivate(key, editor.Revision, "Published draft", profile, [], editor.Content.Files);
        var edited = library.EditPrivate(key);
        Assert.Equal("Published draft", edited.Content.Option.Name);
        Assert.Equal(77, edited.Content.Profile!.MaxPlayers);
        Assert.Equal("{\"v\":1,\"g\":\"ase\",\"s\":{\"3\":3,\"4\":4}}", library.Publication(key, false).Package);
        Assert.Empty(library.Publication(key, false).Mods);
        var publication = library.Publication(key, true);
        Assert.Equal(new[] { "123", "456" }, publication.Mods);
        var release = CommunityModList.Read(CommunityModList.Attach("Updated settings", publication.Mods));
        Assert.Equal("Updated settings", release.Notes);
        Assert.Equal(publication.Mods, release.Mods);
        var official = CommunityPreset.NewProfileFiles(CommunityPreset.Baseline("pve"));
        Assert.Null(IniDocument.Get(official["GameUserSettings"], "ServerSettings", "ActiveMods"));
        var preview = CommunityPreset.Preview(manager, source.Id, new string('f', 32), "1",
            publication.Package, CommunityPreset.Hash(publication.Package), release.Mods);
        Assert.Contains(preview.Differences, value => value.Index == CommunityPreset.ModSelection);
        var files = CommunityPreset.NewProfileFiles(publication.Package, release.Mods);
        Assert.Equal("123,456", IniDocument.Get(files["GameUserSettings"], "ServerSettings", "ActiveMods"));
        CommunityPreset.Apply(manager, preview, new HashSet<int> { CommunityPreset.ModSelection });
        Assert.Equal("123,456", IniDocument.Get(manager.ReadConfig(source.Id, "GameUserSettings").Text, "ServerSettings", "ActiveMods"));
        Assert.Throws<ManagerException>(() => library.RemovePrivate(key, editor.Revision));

        library.RemovePrivate(key, edited.Revision);
        Assert.Throws<ManagerException>(() => library.Open(key));
        Assert.Equal(54, manager.Profile(source.Id).MaxPlayers);
        Assert.Contains("ServerPassword=secret", manager.ReadConfig(source.Id, "GameUserSettings").Text);
    }

    [Fact]
    public void ProfileTemplateLibraryPreservesFullPrivateSettingsAndInstallsCommunityVersions()
    {
        var (manager, storage) = Create();
        var schedules = new ScheduleStore(storage, manager);
        var library = new ProfileTemplateLibrary(storage, manager, schedules);
        var source = manager.Save(new()
        {
            Name = "Template source", Map = "Ragnarok", MaxPlayers = 42, ImprintLimit = 50,
            Priority = ServerPriority.AboveNormal, RetainBackups = 7, Recover = true,
            GamePort = 4190, QueryPort = 4192, RconPort = 4195, CpuAffinityMask = "2", TekWrapperInstallPending = true
        });
        var configuration = new Dictionary<string, string>
        {
            ["GameUserSettings"] = "[ServerSettings]\nServerPassword=private example\nCustomSetting=example\n",
            ["Game"] = "[Custom]\nRepeat=first\nRepeat=second\n",
            ["Engine"] = "[Engine]\nUnknownSetting=keep\n"
        };
        foreach (var (kind, text) in configuration)
            manager.SaveConfig(source.Id, kind, manager.ReadConfig(source.Id, kind) with { Text = text });
        schedules.Create(source.Id, Operation.Backup, 120, DateTimeOffset.UtcNow.AddHours(1), null);
        library.SavePrivate(source.Id, "Every profile setting");

        var communityId = new string('a', 32);
        library.Install(communityId, "2", "Community example", CommunityPreset.Baseline("pvp"));
        library = new ProfileTemplateLibrary(storage, manager, schedules);
        var options = library.List();
        Assert.Equal(4, options.Count);
        Assert.Equal(2, options.Count(option => option.CommunityId == CommunityPreset.Builtin));
        Assert.Equal("False", IniDocument.Get(library.Open(options.Single(o => o.CommunityId == communityId).Key)
            .Files["GameUserSettings"], "ServerSettings", "ServerPVE"));
        var template = library.Open(options.Single(option => option.CommunityId is null).Key);
        Assert.Equal("", template.Profile!.Directory);
        Assert.Equal("", template.Profile.CpuAffinityMask);
        Assert.Equal(7777, template.Profile.GamePort);
        Assert.Equal("Ragnarok", template.Profile.Map);
        Assert.True(template.InstallTekWrapper);
        Assert.False(template.Profile.TekWrapperInstallPending);
        var instance = ProfileTemplateLibrary.CopyToDraft(template.Profile, new ServerProfile { GamePort = 9020, QueryPort = 9024 });
        Assert.Equal(9020, instance.GamePort);
        Assert.Equal(9024, instance.QueryPort);
        var clone = manager.Save(template.Profile! with { Id = Guid.NewGuid(), Directory = "", Name = "Template clone" }, template.Files);
        schedules.CopyTemplateSchedules(clone.Id, template.Schedules);
        foreach (var (kind, text) in configuration)
            Assert.Equal(text, manager.ReadConfig(clone.Id, kind).Text);
        Assert.Equal(42, clone.MaxPlayers);
        var clonedSchedule = Assert.Single(schedules.List(clone.Id));
        Assert.Equal(120, clonedSchedule.IntervalMinutes);
        Assert.NotEqual(Assert.Single(template.Schedules).Id, clonedSchedule.Id);
    }

    [Fact]
    public void UnsubscribingHidesBothOfficialVariantsAndPreventsHistoricalInstallsFromReturning()
    {
        var (manager, storage) = Create();
        var schedules = new ScheduleStore(storage, manager);
        var library = new ProfileTemplateLibrary(storage, manager, schedules);
        var id = new string('a', 32);
        var key = $"community:{id}:2";
        var package = CommunityPreset.Baseline("pve");

        library.Install(id, "2", "Community template", package);
        library.SetSubscription(id, false);
        library.SetSubscription(CommunityPreset.Builtin, false);
        library = new ProfileTemplateLibrary(storage, manager, schedules);
        library.Install(id, "3", "Community template", package);
        Assert.Empty(library.List());
        Assert.Throws<ManagerException>(() => library.Open(key));
        Assert.Throws<ManagerException>(() => library.Open("official:pve"));
        Assert.Throws<ManagerException>(() => library.Open("official:pvp"));

        library.Install(id, "2", "Community template", package, subscribe: true);
        library.SetSubscription(CommunityPreset.Builtin, true);
        Assert.Equal(3, library.List().Count);
        Assert.Equal(key, library.Open(key).Option.Key);
    }

    [Fact]
    public void PublishedOfficialSettingsRefreshBothVariants()
    {
        var (manager, storage) = Create();
        var library = new ProfileTemplateLibrary(storage, manager, new ScheduleStore(storage, manager));
        library.SetSubscription(CommunityPreset.Builtin, false);
        var edited = CommunityPreset.Encode(new Dictionary<int, decimal> { [0] = 1, [3] = 4 });
        library.InstallOfficial("2", edited, ["123"], subscribe: true);

        Assert.Equal(2, library.List().Count);
        Assert.All(library.List(), option => Assert.Equal("2", option.Version));
        foreach (var (mode, expected) in new[] { ("pve", "True"), ("pvp", "False") })
        {
            var settings = library.Open("official:" + mode).Files["GameUserSettings"];
            Assert.Equal(expected, IniDocument.Get(settings, "ServerSettings", "ServerPVE"));
            Assert.Equal("4", IniDocument.Get(settings, "ServerSettings", "XPMultiplier"));
            Assert.Equal("123", IniDocument.Get(settings, "ServerSettings", "ActiveMods"));
        }
    }

    [Fact]
    public void ProfileTemplateCreationDoesNotOverwriteExistingIniFiles()
    {
        var (manager, storage) = Create();
        var profile = new ServerProfile();
        var directory = storage.DefaultDirectory(profile.Id);
        var configFolder = Path.Combine(directory, "ShooterGame", "Saved", "Config",
            OperatingSystem.IsWindows() ? "WindowsServer" : "LinuxServer");
        Directory.CreateDirectory(configFolder);
        var conflicting = Path.Combine(configFolder, "GameUserSettings.ini");
        File.WriteAllText(conflicting, "[ServerSettings]\nExisting=keep\n");
        Assert.Throws<ManagerException>(() => manager.Save(profile, CommunityPreset.NewProfileFiles(CommunityPreset.Baseline("pve"))));
        Assert.Empty(manager.Profiles());
        Assert.Equal("[ServerSettings]\nExisting=keep\n", File.ReadAllText(conflicting));
    }

    [Fact]
    public void CommunityBaselineIsCanonicalAndAvailableWithoutCloud()
    {
        var pve = CommunityPreset.Baseline("pve");
        var pvp = CommunityPreset.Baseline("pvp");
        Assert.Equal("builtin:official-baseline", CommunityPreset.Builtin);
        Assert.Equal(1, CommunityPreset.Decode(pve)[0]);
        Assert.Equal(0, CommunityPreset.Decode(pvp)[0]);
        Assert.Equal(5, CommunityPreset.Decode(pve)[2]);
        Assert.Equal(pve, CommunityPreset.Encode(CommunityPreset.Decode(pve)));
        Assert.NotEqual(CommunityPreset.Hash(pve), CommunityPreset.Hash(pvp));
        Assert.Equal(59, System.Text.Encoding.UTF8.GetByteCount(pve));
    }

    [Theory]
    [InlineData("{\"v\":1,\"g\":\"asa\",\"s\":{\"0\":1}}")]
    [InlineData("{\"v\":1,\"g\":\"ase\",\"s\":{\"0\":1,\"0\":0}}")]
    [InlineData("{\"v\":1,\"g\":\"ase\",\"s\":{\"0\":2}}")]
    [InlineData("{\"v\":1,\"g\":\"ase\",\"s\":{\"99\":1}}")]
    [InlineData("{\"v\":1,\"g\":\"ase\",\"s\":{\"3\":1},\"ServerPassword\":\"secret\"}")]
    [InlineData("{\"v\":1,\"g\":\"ase\",\"s\":{\"3\":\"2\\nServerPassword=secret\"}}")]
    public void CommunityRejectsUnsafeOrAmbiguousPackages(string package) =>
        Assert.Throws<ManagerException>(() => CommunityPreset.Decode(package));

    [Fact]
    public void CommunityBacksUpAndRestoresOnlyChangedSettingsAndPreservesSecrets()
    {
        var (manager, _) = Create();
        var id = manager.Save(new()).Id;
        var original = manager.ReadConfig(id, "GameUserSettings");
        const string local = "[ServerSettings]\nServerPassword=local credential\nServerAdminPassword=private\nXPMultiplier=2\n";
        manager.SaveConfig(id, "GameUserSettings", original with { Text = local });
        var exported = CommunityPreset.Encode(CommunityPreset.Export(manager.ReadProfileTemplate(id).Files));
        Assert.Equal("{\"v\":1,\"g\":\"ase\",\"s\":{\"3\":2}}", exported);

        var package = CommunityPreset.Baseline("pve");
        var hash = CommunityPreset.Hash(package);
        var preview = CommunityPreset.Preview(manager, id, CommunityPreset.Builtin, CommunityPreset.BuiltinVersion, package, hash);
        Assert.Throws<ManagerException>(() => CommunityPreset.Preview(manager, id, CommunityPreset.Builtin, "1", package, "incorrect"));
        Assert.Throws<ManagerException>(() => CommunityPreset.Apply(manager, preview, new HashSet<int> { 999 }));
        CommunityPreset.Apply(manager, preview, new HashSet<int> { 3 });
        var applied = manager.ReadConfig(id, "GameUserSettings");
        Assert.Equal("1", IniDocument.Get(applied.Text, "ServerSettings", "XPMultiplier"));
        Assert.Equal("local credential", IniDocument.Get(applied.Text, "ServerSettings", "ServerPassword"));
        Assert.Equal("private", IniDocument.Get(applied.Text, "ServerSettings", "ServerAdminPassword"));
        Assert.Null(IniDocument.Get(applied.Text, "ServerSettings", "ServerPVE"));
        var backup = Assert.IsType<DateTimeOffset>(manager.LatestWorkshopBackup(id));
        Assert.Throws<ManagerException>(() => CommunityPreset.Apply(manager, preview, new HashSet<int> { 3 }));
        var (reloaded, _) = Create();
        Assert.Equal(backup, reloaded.LatestWorkshopBackup(id));
        reloaded.RestoreWorkshopBackup(id, backup);
        Assert.Equal(local, reloaded.ReadConfig(id, "GameUserSettings").Text);
    }

    [Fact]
    public void CommunityRejectsIncompatibleLocalProfiles()
    {
        var (manager, _) = Create();
        var id = manager.Save(new() { SurvivalOfTheFittest = true }).Id;
        var package = CommunityPreset.Baseline("pve");
        Assert.Throws<ManagerException>(() => CommunityPreset.Preview(manager, id, CommunityPreset.Builtin, "1",
            package, CommunityPreset.Hash(package)));
    }

    [Fact]
    public void ProfileDefaultsMatchObservedLegacyPorts()
    {
        var profile = new ServerProfile();
        Assert.Equal("TheIsland", profile.Map);
        Assert.Equal(7777, profile.GamePort);
        Assert.Equal(27015, profile.QueryPort);
        Assert.Equal(32330, profile.RconPort);
        Assert.Equal(70, profile.MaxPlayers);
        profile.Validate();
    }

    [Fact]
    public void ValidationRejectsLaunchOverridesAndOverlappingUdpPorts()
    {
        Assert.Throws<ManagerException>(() => new ServerProfile { LaunchOptions = "-ClusterDirOverride=outside" }.Validate());
        Assert.Throws<ManagerException>(() => new ServerProfile { Map = "TheIsland?Port=1" }.Validate());
        Assert.Throws<ManagerException>(() => new ServerProfile { QueryPort = 7778 }.Validate());
    }

    [Fact]
    public void ProfileAndConfigSurviveAServiceRestart()
    {
        var (manager, storage) = Create();
        var profile = manager.Save(new());
        Assert.Equal(storage.DefaultDirectory(profile.Id), profile.Directory);
        const string text = "; keep\r\n[ServerSettings]\r\nCustomSetting=keep\r\n";
        var original = manager.ReadConfig(profile.Id, "GameUserSettings");
        manager.SaveConfig(profile.Id, "GameUserSettings", original with { Text = text });
        Assert.Throws<ManagerException>(() => manager.SaveConfig(profile.Id, "GameUserSettings", original));

        var (reloaded, _) = Create();
        Assert.Equal(profile, reloaded.Profile(profile.Id));
        Assert.Equal(text, reloaded.ReadConfig(profile.Id, "GameUserSettings").Text);
        Assert.Throws<ManagerException>(() => reloaded.Save(new ServerProfile { Directory = Path.GetTempPath() }));
        Assert.Throws<ManagerException>(() => reloaded.Save(new ServerProfile { Directory = Path.Combine(profile.Directory, "nested") }));
    }

    [Fact]
    public void ConfigurationBatchChecksEveryVersionBeforeWriting()
    {
        var (manager, _) = Create();
        var first = manager.Save(new() { Name = "First" });
        var second = manager.Save(new() { Name = "Second" });
        var draft = manager.ReadConfig(second.Id, "Game");
        var changes = new ConfigurationChange[]
        {
            new(first.Id, "Game", manager.ReadConfig(first.Id, "Game") with { Text = "[Gameplay]\nRate=2" }),
            new(second.Id, "Game", draft with { Text = "[Gameplay]\nRate=2" })
        };
        var changed = manager.SaveConfig(second.Id, "Game", draft with { Text = "[Other]\nRate=8" });
        Assert.Throws<ManagerException>(() => manager.SaveConfigurationBatch(changes));
        Assert.Empty(manager.ReadConfig(first.Id, "Game").Text);
        Assert.Equal(changed, manager.ReadConfig(second.Id, "Game"));

        changes[1] = changes[1] with { Draft = changed with { Text = changed.Text + "\n[Gameplay]\nRate=2" } };
        manager.SaveConfigurationBatch(changes);
        Assert.Equal("2", IniDocument.Get(manager.ReadConfig(first.Id, "Game").Text, "Gameplay", "Rate"));
        Assert.Equal("8", IniDocument.Get(manager.ReadConfig(second.Id, "Game").Text, "Other", "Rate"));
    }

    [Fact]
    public void WorkshopInventoryIncludesInactiveAndIncompleteFiles()
    {
        var (manager, _) = Create();
        var profile = manager.Save(new() { MapWorkshopId = "333" });
        var folder = Path.Combine(profile.Directory, "ShooterGame", "Content", "Mods");
        Directory.CreateDirectory(Path.Combine(folder, "111"));
        File.WriteAllText(Path.Combine(folder, "111.mod"), "");
        File.WriteAllText(Path.Combine(folder, "222.mod"), "");
        Directory.CreateDirectory(Path.Combine(folder, "333"));
        Directory.CreateDirectory(Path.Combine(folder, "not-a-workshop-id"));
        var config = manager.ReadConfig(profile.Id, "GameUserSettings");
        manager.SaveConfig(profile.Id, "GameUserSettings", config with { Text = "[ServerSettings]\nActiveMods=111,444" });
        Assert.Equal([
            new("111", true, false, true, true),
            new("222", false, false, false, true),
            new("333", false, true, true, false)
        ], manager.InstalledWorkshopFiles(profile.Id));
    }

    [Fact]
    public async Task RemoteConsoleRequiresAConfiguredUniqueEndpoint()
    {
        var (manager, _) = Create(remoteConsoles: [
            new("Allowed", "127.0.0.1", 32330), new("Invalid", "0.0.0.0"), new("Duplicate", "127.0.0.1"),
            new("duplicate", "127.0.0.2")
        ]);
        Assert.Equal("Allowed", Assert.Single(manager.RemoteConsoles()).Name);
        await Assert.ThrowsAsync<ManagerException>(() => manager.RemoteConsoleAsync("127.0.0.2", "password", "ListPlayers", CancellationToken.None));
    }

    [Fact]
    public void IniEditsRespectExistingFormattingAndRepeatedEntries()
    {
        const string original = "; comment\r\n[Other]\r\nRate=10\r\n\r\n[ServerSettings]\r\nUnknown=value\r\nRate=1\r\n  Rate = 2\r\n+Override=first\r\n+Override=second\r\n";
        var edited = IniDocument.Set(original, "serversettings", "rate", "3");
        Assert.Equal(original.Replace("  Rate = 2", "  Rate = 3"), edited);
        Assert.Equal("3", IniDocument.Get(edited, "ServerSettings", "Rate"));
        Assert.DoesNotContain("Rate=", IniDocument.Set(edited, "ServerSettings", "Rate", null).Split("[ServerSettings]")[1]);
        Assert.Throws<ManagerException>(() => IniDocument.Set(original, "ServerSettings", "Rate", "1\n[foo]"));
    }

    [Fact]
    public void ScalarEditKeepsMixedLineEndingsAndTrailingWhitespace()
    {
        const string source = "[ServerSettings]\r\nLevel=1  \rOther=custom\n[Other]\r\nLevel=2";
        Assert.Equal(source.Replace("Level=1", "Level=10"), IniDocument.Set(source, "ServerSettings", "Level", "10"));
    }

    [Fact]
    public void OverrideListPreservesOtherSectionsAndUnrealArrayOperators()
    {
        const string section = "/Script/ShooterGame.ShooterGameMode";
        const string source = "[Other]\nOverride=keep\n[/Script/ShooterGame.ShooterGameMode]\n;comment\n+Override=keep-plus\nOverride=old\nOverride=older\nUnrelated=keep\n";
        var updated = IniDocument.SetValues(source, section, "Override", ["(New=1)", "(New=2)"]);
        Assert.Equal(["(New=1)", "(New=2)"], IniDocument.GetValues(updated, section, "Override"));
        Assert.Contains("Override=keep\n", updated);
        Assert.Contains(";comment\n+Override=keep-plus\n", updated);
        Assert.Contains("Unrelated=keep\n", updated);
        Assert.DoesNotContain("Override=old", updated);
    }

    [Fact]
    public void IniSettingGroupsKeepRelatedArrayInstructionsTogether()
    {
        var current = "[Gameplay]\r\n+Items=old\r\n; keep comment\r\nRate=1\r\n-Items=excluded\r\n";
        var desired = "[Gameplay]\n!Items=ClearArray\n+Items=first\n.Items=second\n-Items=first\nRate=2\n";
        var group = IniDocument.ReadSettingGroups(desired)["Gameplay"]["Items"];

        var applied = IniDocument.ReplaceSettingGroup(current, "gameplay", "items", group);

        Assert.Equal(group, IniDocument.ReadSettingGroups(applied)["Gameplay"]["Items"]);
        Assert.Equal("1", IniDocument.Get(applied, "Gameplay", "Rate"));
        Assert.Contains("; keep comment\r\n", applied);
        Assert.DoesNotContain("Items=old", applied);
        Assert.DoesNotContain("Items=excluded", applied);
    }

    [Fact]
    public void ArkTupleRoundTripsNestedRulesAndIndexedFields()
    {
        const string rule = "(ExperiencePointsForLevel[0]=5,Items=((Object=\"A,B\",Quantity=2)),Custom=True)";
        var fields = ArkTuple.Parse(rule);
        Assert.Equal(3, fields.Count);
        Assert.Equal("((Object=\"A,B\",Quantity=2))", fields[1].Value);
        Assert.Equal(rule, ArkTuple.Format(fields));
        Assert.Throws<ManagerException>(() => ArkTuple.Format([new("Custom", "A=0,B=1")]));
    }

    [Fact]
    public void LegacyImportUsesHostInstallationDirectoryAndPreservesFiles()
    {
        var (manager, storage) = Create();
        var id = Guid.NewGuid();
        var root = storage.DefaultDirectory(id);
        Directory.CreateDirectory(root);
        var file = Path.Combine(root, "untouched");
        File.WriteAllText(file, "preserve");
        var profile = manager.Import(id, """{"ProfileName":"Legacy","ServerMap":"Ragnarok","ServerPort":7780,"InstallDirectory":"X:\\ARK","Unknown":15}""", root);
        Assert.Equal("Legacy", profile.Name);
        Assert.Equal("Ragnarok", profile.Map);
        Assert.Equal(7780, profile.GamePort);
        Assert.Equal(root, profile.Directory);
        Assert.Equal("preserve", File.ReadAllText(file));
    }

    [Fact]
    public void LegacyCustomMapImportKeepsWorkshopAndConversionIds()
    {
        var (manager, storage) = Create();
        var id = Guid.NewGuid();
        var profile = manager.Import(id,
            """{"ProfileName":"Modded","ServerMap":"/Game/Mods/12345/MyMap","TotalConversionModId":"54321","ProcessAffinity":"3"}""",
            storage.DefaultDirectory(id));
        Assert.Equal("MyMap", profile.Map);
        Assert.Equal("12345", profile.MapWorkshopId);
        Assert.Equal("54321", profile.TotalConversionId);
        Assert.Equal("3", profile.CpuAffinityMask);
        Assert.Equal(["12345", "54321"], manager.Inspect(id).Mods.Select(mod => mod.Id));
        Assert.Contains("-TotalConversionMod=54321", manager.Preview(id).Arguments);
    }

    [Fact]
    public void GameDataSearchUsesConfiguredLegacyCatalogs()
    {
        Directory.CreateDirectory(directory);
        File.WriteAllText(Path.Combine(directory, "Test.gamedata"),
            """{"Items":[{"ClassName":"Test_C","Description":"Test object"}],"OfficialMods":[{"ModId":12345,"ModName":"Test mod"}]}""");
        var library = new GameDataLibrary(new ManagerOptions { GameDataPath = directory });
        Assert.Equal("Test_C", Assert.Single(library.Search("Items", "object")).Identifier);
        Assert.Equal("12345", Assert.Single(library.Search("OfficialMods", "mod")).Identifier);
        Assert.Empty(library.Search("Creatures", "Test"));
    }

    [Fact]
    public async Task BackupRestorePreservesPreviousWorldAndRejectsEscapingEntries()
    {
        var (manager, storage) = Create();
        var profile = manager.Save(new());
        var saved = Path.Combine(profile.Directory, "ShooterGame", "Saved");
        Directory.CreateDirectory(saved);
        var world = Path.Combine(saved, "TheIsland.ark");
        await File.WriteAllTextAsync(world, "backup version");
        await manager.RunAsync(profile.Id, Operation.Backup, null, CancellationToken.None);
        var backup = Assert.Single(manager.Backups(profile.Id));
        await File.WriteAllTextAsync(world, "current version");
        await manager.RunAsync(profile.Id, Operation.Restore, backup.Name, CancellationToken.None);
        Assert.Equal("backup version", await File.ReadAllTextAsync(world));
        var previous = Assert.Single(Directory.GetDirectories(Path.GetDirectoryName(saved)!, "Saved.previous-*"));
        Assert.Equal("current version", await File.ReadAllTextAsync(Path.Combine(previous, "TheIsland.ark")));

        using (var unsafeZip = ZipFile.Open(Path.Combine(storage.Backups(profile.Id), "unsafe.zip"), ZipArchiveMode.Create))
            unsafeZip.CreateEntry("../outside.txt");
        await Assert.ThrowsAsync<ManagerException>(() =>
            manager.RunAsync(profile.Id, Operation.Restore, "unsafe.zip", CancellationToken.None));
        Assert.False(File.Exists(Path.Combine(Path.GetDirectoryName(saved)!, "outside.txt")));
        Assert.Equal("backup version", File.ReadAllText(world));
    }

    [Fact]
    public async Task WorldRestoreWorksWithLegacyArchivesAndNativeSnapshots()
    {
        var (manager, storage) = Create();
        var profile = manager.Save(new ServerProfile { SaveDirectoryName = "Alt" });
        var saves = Path.Combine(profile.Directory, "ShooterGame", "Saved", "Alt");
        Directory.CreateDirectory(saves);
        var world = Path.Combine(saves, "TheIsland.ark");
        var player = Path.Combine(saves, "player.arkprofile");
        File.WriteAllText(world, "active");
        File.WriteAllText(player, "preserve");
        File.WriteAllText(Path.Combine(saves, "TheIsland_01.ark"), "snapshot");
        var backupRoot = storage.Backups(profile.Id);
        Directory.CreateDirectory(backupRoot);
        const string backupName = "TheIsland_20261001_010000.zip";
        using (var archive = ZipFile.Open(Path.Combine(backupRoot, backupName), ZipArchiveMode.Create))
        {
            using var entry = new StreamWriter(archive.CreateEntry("TheIsland.ark").Open());
            entry.Write("legacy");
        }
        await manager.RunAsync(profile.Id, Operation.RestoreWorldArchive, backupName, CancellationToken.None);
        Assert.Equal("legacy", File.ReadAllText(world));
        Assert.Equal("preserve", File.ReadAllText(player));
        Assert.Contains(manager.WorldSnapshots(profile.Id), snapshot => snapshot.Name.StartsWith("TheIsland_before-restore-"));

        await manager.RunAsync(profile.Id, Operation.RestoreWorldSnapshot, "TheIsland_01.ark", CancellationToken.None);
        Assert.Equal("snapshot", File.ReadAllText(world));
        Assert.Equal("preserve", File.ReadAllText(player));
        var config = Path.Combine(Path.GetDirectoryName(saves)!, "Config");
        Directory.CreateDirectory(config);
        File.WriteAllText(Path.Combine(config, "Game.ini"), "preserve settings");
        await manager.RunAsync(profile.Id, Operation.Restore, backupName, CancellationToken.None);
        Assert.Equal("legacy", File.ReadAllText(world));
        Assert.Equal("preserve settings", File.ReadAllText(Path.Combine(config, "Game.ini")));
        Assert.False(File.Exists(player));
        Assert.Throws<ManagerException>(() => manager.DeleteBackup(profile.Id, "TheIsland.ark", snapshot: true));
        Assert.Throws<ManagerException>(() => manager.DeleteBackup(profile.Id, "../" + backupName));
        manager.DeleteBackup(profile.Id, "TheIsland_01.ark", snapshot: true);
        manager.DeleteBackup(profile.Id, backupName);
        Assert.DoesNotContain(manager.WorldSnapshots(profile.Id), snapshot => snapshot.Name == "TheIsland_01.ark");
        Assert.Empty(manager.Backups(profile.Id));
        Assert.Equal("legacy", File.ReadAllText(world));
    }

    [Fact]
    public async Task SavedAccountIndexReadsTypedFieldsAndUtf16Names()
    {
        var (manager, _) = Create();
        var profile = manager.Save(new ServerProfile { SaveDirectoryName = "Alt" });
        var saves = Path.Combine(profile.Directory, "ShooterGame", "Saved", "Alt");
        Directory.CreateDirectory(saves);
        using (var writer = new BinaryWriter(File.Create(Path.Combine(saves, "76561198000000000.arkprofile"))))
        {
            WriteField(writer, "PlayerName", "StrProperty", part =>
            {
                const string name = "Muñoz";
                part.Write(-name.Length - 1);
                part.Write(System.Text.Encoding.Unicode.GetBytes(name + "\0"));
            });
            WriteField(writer, "PlayerDataID", "UInt64Property", part => part.Write(1234UL));
            WriteField(writer, "TribeID", "IntProperty", part => part.Write(73));
        }
        using (var writer = new BinaryWriter(File.Create(Path.Combine(saves, "73.arktribe"))))
        {
            WriteField(writer, "TribeId", "IntProperty", part => part.Write(73));
            WriteField(writer, "OwnerPlayerDataID", "UInt32Property", part => part.Write(1234U));
        }
        var indexed = await manager.ReadSavedAccountsAsync(profile.Id, CancellationToken.None);
        var player = Assert.Single(indexed.Players);
        Assert.Equal("Muñoz", player.PlayerName);
        Assert.Equal(1234UL, player.CharacterId);
        Assert.Equal(73, player.TribeId);
        Assert.Equal(1234U, Assert.Single(indexed.Tribes).OwnerId);
        Assert.Equal(Path.Combine(saves, "73.arktribe"), manager.SavedAccountFile(profile.Id, "tribe", "73"));
        Assert.Throws<ManagerException>(() => manager.SavedAccountFile(profile.Id, "player", "../76561198000000000"));

        static void WriteField(BinaryWriter writer, string name, string type, Action<BinaryWriter> write)
        {
            using var payload = new MemoryStream();
            using (var nested = new BinaryWriter(payload, System.Text.Encoding.UTF8, leaveOpen: true))
                write(nested);
            writer.Write(name.Length + 1);
            writer.Write(System.Text.Encoding.ASCII.GetBytes(name + "\0"));
            writer.Write(type.Length + 1);
            writer.Write(System.Text.Encoding.ASCII.GetBytes(type + "\0"));
            writer.Write((int)payload.Length);
            writer.Write(0);
            writer.Write(payload.ToArray());
        }
    }

    [Fact]
    public void MetricsPersistAcrossInstancesAndSuppressDuplicateIntervals()
    {
        var (_, storage) = Create();
        var id = Guid.NewGuid();
        var now = DateTimeOffset.UtcNow;
        var history = new MetricsHistory(storage);
        history.Add(id, new(now.AddHours(-25), 0, 0));
        history.Add(id, new(now.AddMinutes(-1), 4, 300));
        history.Add(id, new(now.AddSeconds(-59), 5, 310));
        history.Add(id, new(now, 6, 320));
        Assert.Equal([4d, 6d], new MetricsHistory(storage).Read(id).Select(sample => sample.CpuPercent));
    }

    [Fact]
    public void ExistingUnicodeIniKeepsItsByteOrderMark()
    {
        var (manager, _) = Create();
        var profile = manager.Save(new());
        var config = new ArkPlatform().ConfigDirectory(Path.Combine(profile.Directory, "ShooterGame", "Saved"));
        Directory.CreateDirectory(config);
        var path = Path.Combine(config, "Game.ini");
        File.WriteAllText(path, "; Unicode ☀", System.Text.Encoding.Unicode);
        var friendly = manager.ReadConfig(profile.Id, "Game");
        manager.SaveConfig(profile.Id, "Game", friendly with { Text = friendly.Text + "\n" });
        var bytes = File.ReadAllBytes(path);
        Assert.Equal(new byte[] { 0xff, 0xfe }, bytes[..2]);
        Assert.Equal("; Unicode ☀\n", File.ReadAllText(path));
    }

    [Fact]
    public void RestoreJournalRollsBackInterruptedDirectorySwap()
    {
        var (manager, _) = Create();
        var profile = manager.Save(new());
        var root = Path.Combine(profile.Directory, "ShooterGame");
        var saved = Path.Combine(root, "Saved");
        var staged = "Saved.restore-" + Guid.NewGuid().ToString("N");
        var previous = "Saved.previous-" + Guid.NewGuid().ToString("N");
        Directory.CreateDirectory(Path.Combine(root, staged));
        Directory.CreateDirectory(Path.Combine(root, previous));
        File.WriteAllText(Path.Combine(root, previous, "TheIsland.ark"), "safe world");
        Storage.Save(saved + ".restore.json", new { Stage = staged, Previous = previous });

        BackupStore.Recover(saved);

        Assert.Equal("safe world", File.ReadAllText(Path.Combine(saved, "TheIsland.ark")));
        Assert.False(Directory.Exists(Path.Combine(root, staged)));
        Assert.False(File.Exists(saved + ".restore.json"));
    }

    [Fact]
    public void ScheduleClaimsPersistAndSkipMissedIntervals()
    {
        var (manager, storage) = Create();
        var profile = manager.Save(new());
        var now = DateTimeOffset.UtcNow;
        var schedules = new ScheduleStore(storage, manager);
        var task = schedules.Create(profile.Id, Operation.Backup, 10, now.AddMinutes(1), null);
        Assert.Empty(schedules.ClaimDue(now));
        Assert.Equal(task, Assert.Single(schedules.ClaimDue(now.AddMinutes(26))));
        Assert.Empty(schedules.ClaimDue(now.AddMinutes(27)));
        schedules.Complete(task.Id, "Completed");
        var persisted = Assert.Single(new ScheduleStore(storage, manager).List(profile.Id));
        Assert.Equal(task.NextRun.AddMinutes(30), persisted.NextRun);
        Assert.Equal("Completed", persisted.Result);
        Assert.Equal("Completed", Assert.Single(persisted.History!).Result);
    }

    [Fact]
    public void LegacySchedulesImportDistinctJobsAndKeepTheirLocalTime()
    {
        var (manager, storage) = Create();
        var id = manager.Save(new()).Id;
        var store = new ScheduleStore(storage, manager);
        var now = new DateTimeOffset(2030, 1, 7, 9, 0, 0, TimeSpan.Zero);
        var drafts = LegacySchedules.Read("""
            { "ProfileName": "Legacy", "EnableAutoBackup": true, "EnableAutoUpdate": true,
              "EnableAutoShutdown1": true, "AutoShutdownTime1": "08:30", "ShutdownDaysOfTheWeek1": 34,
              "RestartAfterShutdown1": false, "UpdateAfterShutdown1": true }
            """, 120, 240);

        Assert.Equal(3, store.ImportLegacy(id, drafts, now, "UTC"));
        Assert.Equal(0, store.ImportLegacy(id, drafts, now.AddMinutes(1), "UTC"));
        Assert.Throws<ManagerException>(() => store.ImportLegacy(id, [new(Operation.Stop, 0, new TimeOnly(8, 30), [])], now, "UTC"));
        var jobs = store.List(id);
        Assert.Equal(now.AddMinutes(120), jobs.Single(job => job.Operation == Operation.BackupLive).NextRun);
        Assert.Equal(now.AddMinutes(240), jobs.Single(job => job.Operation == Operation.UpdateAndRestart).NextRun);
        var shutdown = jobs.Single(job => job.Operation == Operation.StopAndUpdate);
        Assert.Equal(new[] { DayOfWeek.Monday, DayOfWeek.Friday }, shutdown.Weekdays);
        Assert.Equal(new DateTimeOffset(2030, 1, 11, 8, 30, 0, TimeSpan.Zero), shutdown.NextRun);
    }

    [Fact]
    public void PausedScheduleAllowsOneManualRunAndResumesOnItsOriginalInterval()
    {
        var (manager, storage) = Create();
        var profile = manager.Save(new());
        var store = new ScheduleStore(storage, manager);
        var now = DateTimeOffset.UtcNow;
        var task = store.Create(profile.Id, Operation.Backup, 10, now.AddMinutes(1), null);
        store.SetPaused(profile.Id, task.Id, true, now);
        Assert.Empty(store.ClaimDue(now.AddMinutes(5)));
        store.RequestRun(profile.Id, task.Id, now.AddMinutes(5));
        store.RequestRun(profile.Id, task.Id, now.AddMinutes(6));
        var reloaded = new ScheduleStore(storage, manager);
        Assert.Equal(now.AddMinutes(5), Assert.Single(reloaded.ClaimDue(now.AddMinutes(6))).RunRequestedAt);
        Assert.Empty(reloaded.ClaimDue(now.AddMinutes(7)));
        reloaded.Complete(task.Id, "Completed");
        reloaded.SetPaused(profile.Id, task.Id, false, now.AddMinutes(7));
        var resumed = Assert.Single(reloaded.List(profile.Id));
        Assert.Equal(task.NextRun.AddMinutes(10), resumed.NextRun);
        Assert.False(resumed.IsPaused);
        Assert.Null(resumed.RunRequestedAt);
        Assert.Single(resumed.History!);
    }

    [Fact]
    public void LaunchPreviewIncludesImportedImprintLimitAndGameIniClamps()
    {
        var (manager, _) = Create();
        var profile = manager.Import(Guid.NewGuid(), """
            { "ProfileName": "Imported", "Imprintlimit": { "HasValue": true, "Value": 101 } }
            """, "");
        Assert.Equal(101, profile.ImprintLimit);
        Assert.Contains("-imprintlimit=101", manager.Preview(profile.Id).Arguments);
        Assert.DoesNotContain("ClampItemStats", manager.Preview(profile.Id).Arguments[0]);
        manager.SaveConfig(profile.Id, "Game", manager.ReadConfig(profile.Id, "Game") with
        {
            Text = "[/Script/ShooterGame.ShooterGameMode]\nItemStatClamps[0]=0\n"
        });
        Assert.Contains("?ClampItemStats=True", manager.Preview(profile.Id).Arguments[0]);
        manager.Save(profile with { TravelOptions = "ClampItemStats=False" });
        Assert.Contains("?ClampItemStats=False", manager.Preview(profile.Id).Arguments[0]);
    }

    [Fact]
    public void WeeklyScheduleSkipsTheInvalidSpringForwardTime()
    {
        var zone = TimeZoneInfo.FindSystemTimeZoneById("America/New_York");
        var before = new DateTimeOffset(2026, 3, 8, 0, 0, 0, TimeSpan.Zero);
        var next = ScheduleStore.NextWeekly(before, [DayOfWeek.Sunday], new TimeOnly(2, 30), zone);
        Assert.Equal(new DateTimeOffset(2026, 3, 15, 6, 30, 0, TimeSpan.Zero), next);
    }

    [Fact]
    public void ProfileAndConfigurationSaveTheSamePortsAndPlayerLimit()
    {
        var (manager, _) = Create();
        var profile = manager.Save(new ServerProfile { GamePort = 7780 });
        profile = manager.Save(profile with { QueryPort = 27017, RconPort = 32331, MaxPlayers = 55 });
        var config = manager.ReadConfig(profile.Id, "GameUserSettings");
        Assert.Equal("7780", IniDocument.Get(config.Text, "SessionSettings", "Port"));
        Assert.Equal("27017", IniDocument.Get(config.Text, "SessionSettings", "QueryPort"));
        Assert.Equal("32331", IniDocument.Get(config.Text, "ServerSettings", "RCONPort"));
        Assert.Equal("55", IniDocument.Get(config.Text, "/Script/Engine.GameSession", "MaxPlayers"));

        var edited = IniDocument.Set(config.Text, "SessionSettings", "QueryPort", "27018");
        edited = IniDocument.Set(edited, "ServerSettings", "RCONPort", "32330");
        var saved = manager.SaveConfig(profile.Id, "GameUserSettings", config with { Text = edited });
        var refreshed = manager.Profile(profile.Id);
        Assert.Equal(27018, refreshed.QueryPort);
        Assert.Equal(new ServerProfile().RconPort, refreshed.RconPort);
        Assert.Equal(profile.Revision + 1, refreshed.Revision);
        var invalid = IniDocument.Set(saved.Text, "SessionSettings", "QueryPort", "7781");
        Assert.Throws<ManagerException>(() => manager.SaveConfig(profile.Id, "GameUserSettings", saved with { Text = invalid }));
        Assert.Equal(saved, manager.ReadConfig(profile.Id, "GameUserSettings"));
        Assert.Equal(refreshed, manager.Profile(profile.Id));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task NativeHostLaunchesFindsAndStopsDedicatedProcessFixture(bool bufferedLogs)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        var token = timeout.Token;
        using var listener = new System.Net.Sockets.TcpListener(System.Net.IPAddress.Loopback, 0);
        listener.Start();
        var port = ((System.Net.IPEndPoint)listener.LocalEndpoint).Port;
        listener.Stop();

        var (manager, _) = Create(liveSaveDelay: 0);
        var profile = manager.Save(new ServerProfile { RconPort = port, Priority = ServerPriority.BelowNormal,
            LaunchOptions = bufferedLogs ? "-servergamelog\n-FixtureBufferedLogs" : "" });
        var executable = new ArkPlatform().ServerExecutable(profile.Directory);
        var binaryDirectory = Path.GetDirectoryName(executable)!;
        Directory.CreateDirectory(binaryDirectory);
        foreach (var file in Directory.EnumerateFiles(Path.Combine(AppContext.BaseDirectory, "DedicatedFixture")))
        {
            var target = Path.Combine(binaryDirectory, Path.GetFileName(file));
            File.Copy(file, target);
            if (!OperatingSystem.IsWindows())
                File.SetUnixFileMode(target, File.GetUnixFileMode(file));
        }
        manager.SaveConfig(profile.Id, "GameUserSettings", manager.ReadConfig(profile.Id, "GameUserSettings") with
        {
            Text = $"[ServerSettings]\nRCONEnabled=True\nRCONPort={port}\nServerAdminPassword=fixture-password\n"
        });

        await manager.RunAsync(profile.Id, Operation.Start, null, token);
        try
        {
            var status = manager.Status(profile.Id);
            Assert.NotNull(status.Pid);
            using var process = System.Diagnostics.Process.GetProcessById(status.Pid.Value);
            Assert.Equal(System.Diagnostics.ProcessPriorityClass.BelowNormal, process.PriorityClass);
            while (!(await manager.ReadLogAsync(profile.Id, token)).Contains("live output fixture"))
                await Task.Delay(100, token);
            Assert.Equal(status.Pid, manager.Status(profile.Id).Pid);
            Assert.Equal("Starting", manager.Status(profile.Id).State);
            Assert.Equal("Loading game", await manager.ConsoleAsync(profile.Id, "ListPlayers", token));
            var saved = Path.Combine(profile.Directory, "ShooterGame", "Saved");
            if (bufferedLogs)
            {
                var logs = Path.Combine(saved, "Logs");
                var stale = Path.Combine(logs, $"ServerGame.{process.Id}.2026.11.28_13.46.06.log");
                File.WriteAllText(stale, "Stale game log from a reused process ID.");
                File.SetLastWriteTimeUtc(stale, DateTime.UtcNow.AddDays(-1));
                File.WriteAllText(Path.Combine(logs, "ServerGame.0.2026.11.29_13.46.06.log"), "Different process game log.");
                await manager.ConsoleAsync(profile.Id, "FixtureWriteGameLog", token);
                var startingLog = await manager.ReadLogAsync(profile.Id, token);
                Assert.Contains("[ARK game log]", startingLog);
                Assert.Contains("A new entry in the dated ARK game log.", startingLog);
                Assert.DoesNotContain("Stale game log", startingLog);
                Assert.DoesNotContain("Different process game log", startingLog);
                Assert.Equal(0, new FileInfo(Path.Combine(logs, "ShooterGame.log")).Length);
                Assert.Equal("Starting", manager.Status(profile.Id).State);
                await manager.ConsoleAsync(profile.Id, "FixtureFlushEngineLog", token);
                Assert.Contains("A live entry in the main ARK engine log.", await manager.ReadLogAsync(profile.Id, token));
            }
            await manager.ConsoleAsync(profile.Id, bufferedLogs ? "FixtureReadyWithBufferedLogs" : "FixtureCompleteStartup", token);
            while (manager.Status(profile.Id).State == "Starting") await Task.Delay(100, token);
            Assert.Equal("Running", manager.Status(profile.Id).State);
            var log = await manager.ReadLogAsync(profile.Id, token);
            Assert.Contains("live output fixture", log);
            Assert.Contains(bufferedLogs ? "ARK is responding to the RCON player list command." : "Full Startup:", log);
            if (bufferedLogs)
            {
                while (!log.Contains("[RCON] Fixture survivor joined the game."))
                {
                    await Task.Delay(100, token);
                    log = await manager.ReadLogAsync(profile.Id, token);
                }
                Assert.Contains("[Manager] World save file updated", log);
                Assert.Equal(status.Pid, manager.Status(profile.Id).Pid);
                if (OperatingSystem.IsLinux())
                    await manager.ConsoleAsync(profile.Id, "FixtureReleaseLogLocks", token);
            }
            else
                Assert.Contains("Dedicated test fixture is ready.", log);
            Assert.Equal(2, (await manager.ReadLiveQueryAsync(profile, token))?.Players);
            await Assert.ThrowsAsync<ManagerException>(() => manager.RunAsync(profile.Id, Operation.Backup, null, token));
            await manager.RunAsync(profile.Id, Operation.BackupLive, null, token);
            Assert.Equal(status.Pid, manager.Status(profile.Id).Pid);
            var backup = Assert.Single(manager.Backups(profile.Id));
            using (var archive = ZipFile.OpenRead(manager.BackupArchive(profile.Id, backup.Name)))
                Assert.NotNull(archive.GetEntry("TheIsland.ark"));
            await manager.RunAsync(profile.Id, Operation.Stop, null, token);
            Assert.Null(manager.Status(profile.Id).Pid);
            Assert.True(File.Exists(Path.Combine(saved, "TheIsland.ark")));
            if (bufferedLogs)
                Assert.Contains("Engine log flushed at exit.", await manager.ReadLogAsync(profile.Id, token));
        }
        finally
        {
            if (manager.Status(profile.Id).Pid is not null)
                await manager.RunAsync(profile.Id, Operation.ForceStop, null, CancellationToken.None);
        }
    }

    [Fact]
    public async Task CheckUpdateReportsMissingInstallDifferentBuildAndCurrentPreAquaticaBuild()
    {
        var fixture = Path.Combine(AppContext.BaseDirectory, "DedicatedFixture",
            OperatingSystem.IsWindows() ? "ShooterGameServer.exe" : "ShooterGameServer");
        var (manager, _) = Create(steamCmd: fixture);
        var profile = manager.Save(new ServerProfile { SteamBranch = ServerProfile.PreAquaticaBranch });
        await manager.RunAsync(profile.Id, Operation.CheckUpdate, null, CancellationToken.None);
        Assert.Equal(new GameBuildCheck("preaquatica", null, "567"),
            manager.Activities(profile.Id).First(entry => entry.BuildCheck is not null).BuildCheck);

        var steamapps = Path.Combine(profile.Directory, "steamapps");
        Directory.CreateDirectory(steamapps);
        var manifest = Path.Combine(steamapps, "appmanifest_376030.acf");
        File.WriteAllText(manifest, "\"buildid\" \"1234\"");
        await manager.RunAsync(profile.Id, Operation.CheckUpdate, null, CancellationToken.None);
        var update = manager.Activities(profile.Id).First(entry => entry.BuildCheck is not null);
        Assert.Contains("Update available", update.Message);
        Assert.Equal(new GameBuildCheck("preaquatica", "1234", "567"), update.BuildCheck);

        File.WriteAllText(manifest, "\"buildid\" \"567\"");
        await manager.RunAsync(profile.Id, Operation.CheckUpdate, null, CancellationToken.None);
        var current = manager.Activities(profile.Id).First(entry => entry.BuildCheck is not null);
        Assert.Contains("up to date", current.Message);
        Assert.Equal(new GameBuildCheck("preaquatica", "567", "567"), current.BuildCheck);
    }

    [Fact]
    public void PlatformBuildsAnArgumentListWithNativePaths()
    {
        var platform = new ArkPlatform();
        var (manager, _) = Create();
        var profile = manager.Save(new ServerProfile { LaunchOptions = "-NoBattlEye", ClusterId = "test" });
        var executable = platform.ServerExecutable(profile.Directory);
        var command = platform.GameCommand(executable, profile, directory);
        Assert.EndsWith(OperatingSystem.IsWindows() ? "ShooterGameServer.exe" : "/Linux/ShooterGameServer", executable);
        Assert.False(command.UseShellExecute);
        Assert.Contains("TheIsland?listen?Port=7777?QueryPort=27015?MaxPlayers=70", command.ArgumentList);
        Assert.Contains("-ClusterDirOverride=" + directory, command.ArgumentList);
        Assert.Contains("-NoBattlEye", command.ArgumentList);
    }

    [Fact]
    public void TekNativeStateDistinguishesNormalIncompleteAndUnrecognizedLayouts()
    {
        var (manager, _) = Create();
        var profile = manager.Save(new());
        var executable = new ArkPlatform().ServerExecutable(profile.Directory);
        var binaries = Path.GetDirectoryName(executable)!;
        var library = OperatingSystem.IsWindows()
            ? Path.Combine(profile.Directory, "Engine", "Binaries", "ThirdParty", "Steamworks", "Steamv132", "Win64", "steam_api64.dll")
            : Path.Combine(binaries, "libsteam_api.so");
        var companion = Path.Combine(binaries, OperatingSystem.IsWindows() ? "steam_api64_o.dll" : "libsteam_api_o.so");
        Directory.CreateDirectory(Path.GetDirectoryName(library)!);
        Directory.CreateDirectory(binaries);
        File.WriteAllText(library, "stock fixture");
        Assert.Equal(TekNativeCondition.NotInstalled, manager.InspectTekNative(profile.Id).Condition);
        File.WriteAllText(companion, "companion fixture");
        var modified = manager.InspectTekNative(profile.Id);
        Assert.Equal(TekNativeCondition.Modified, modified.Condition);
        Assert.Equal(64, modified.LibrarySha256!.Length);
        File.Delete(library);
        Assert.Equal(TekNativeCondition.Incomplete, manager.InspectTekNative(profile.Id).Condition);
        var tournament = manager.Save(new() { Name = "SOTF", SurvivalOfTheFittest = true });
        Assert.Equal(TekNativeCondition.Unsupported, manager.InspectTekNative(tournament.Id).Condition);
    }

    [Fact]
    public async Task TekLifecycleRequiresRecoveryAfterAnInterruptedTransaction()
    {
        var (manager, _) = Create();
        var profile = manager.Save(new());
        var stateRoot = manager.TekManagementDirectory(profile.Id);
        Directory.CreateDirectory(stateRoot);
        File.WriteAllText(Path.Combine(stateRoot, "transaction.json"),
            """{"operation":"Install","backupId":"fixture","startedAt":"2026-01-01T00:00:00Z"}""");
        using var http = new HttpClient();
        using var cache = new MemoryCache(new MemoryCacheOptions());
        using var releaseHttp = new HttpClient();
        var installer = new TekWrapperInstaller(manager,
            new TekUpstreamReleases(releaseHttp, cache), http);

        Assert.NotNull(installer.Status(profile.Id).PendingRecovery);
        await Assert.ThrowsAsync<ManagerException>(() =>
            installer.InstallAsync(profile.Id, "1.1.1.0", CancellationToken.None));
    }

    [Fact]
    public void SurvivalOfTheFittestImportUsesItsOwnManifestAndLaunchSettings()
    {
        var (manager, _) = Create();
        var profile = manager.Import(Guid.NewGuid(), """
            { "ProfileName": "SOTF", "SOTF_Enabled": true, "SOTF_EvoEventInterval": 2.5,
              "SOTF_RingStartTime": 1500, "SOTF_GamePlayLogging": true }
            """, "");
        Assert.True(profile.SurvivalOfTheFittest);
        Assert.Equal(407530, profile.GameAppId);
        Assert.Equal(445400, profile.DedicatedAppId);
        var args = manager.Preview(profile.Id).Arguments;
        Assert.Contains("?EvoEventInterval=2.5", args[0]);
        Assert.Contains("?RingStartTime=1500", args[0]);
        Assert.Contains("-gameplaylogging", args);
        var manifests = Path.Combine(profile.Directory, "steamapps");
        Directory.CreateDirectory(manifests);
        File.WriteAllText(Path.Combine(manifests, "appmanifest_445400.acf"), "\"buildid\" \"123456\"");
        Assert.Equal("123456", manager.Inspect(profile.Id).BuildId);
        Assert.Null(SteamInstaller.BuildId(profile.Directory));
        Assert.Throws<ManagerException>(() => manager.Save(profile with { SurvivalOfTheFittest = false }));
    }

    [Fact]
    public async Task ProfileDuplicationAndModRemovalPreserveInstallations()
    {
        var (manager, _) = Create();
        var original = manager.Save(new() { Name = "Source", AutoStart = true });
        var config = manager.ReadConfig(original.Id, "GameUserSettings");
        manager.SaveConfig(original.Id, "GameUserSettings", config with { Text = "[ServerSettings]\nActiveMods=123,124\nServerAdminPassword=private\n" });
        var duplicate = manager.Duplicate(original.Id, "Copy");
        Assert.NotEqual(original.Directory, duplicate.Directory);
        Assert.False(duplicate.AutoStart);
        Assert.Null(IniDocument.Get(manager.ReadConfig(duplicate.Id, "GameUserSettings").Text, "ServerSettings", "ServerAdminPassword"));
        var installed = Path.Combine(original.Directory, "ShooterGame", "Content", "Mods", "123");
        Directory.CreateDirectory(installed);
        File.WriteAllText(installed + ".mod", "fixture");
        await manager.RunAsync(original.Id, Operation.RemoveMod, "123", CancellationToken.None);
        Assert.False(Directory.Exists(installed));
        Assert.False(File.Exists(installed + ".mod"));
        Assert.Single(Directory.GetDirectories(Path.Combine(original.Directory, "manager-removed-mods")));
        Assert.Equal("124", IniDocument.Get(manager.ReadConfig(original.Id, "GameUserSettings").Text, "ServerSettings", "ActiveMods"));
        await manager.RunAsync(original.Id, Operation.RemoveMod, "124", CancellationToken.None);
        Assert.Null(IniDocument.Get(manager.ReadConfig(original.Id, "GameUserSettings").Text, "ServerSettings", "ActiveMods"));
        Assert.Single(Directory.GetDirectories(Path.Combine(original.Directory, "manager-removed-mods")));
        Assert.Equal("123,124", IniDocument.Get(manager.ReadConfig(duplicate.Id, "GameUserSettings").Text, "ServerSettings", "ActiveMods"));
    }

    [Fact]
    public async Task WorkshopCacheKeepsEditionsSeparate()
    {
        var (_, storage) = Create();
        var catalog = new WorkshopCatalog(storage);
        const string input = """
            { "publishedfiledetails": [
                { "publishedfileid": "10001", "consumer_appid": "346110", "title": "Evolved Item",
                  "preview_url": "https://images.steamusercontent.com/ugc/1/preview/", "description": "[b]Building tools[/b]" },
                { "publishedfileid": "10002", "consumer_appid": 407530, "title": "Fittest Item",
                  "preview_url": "https://untrusted.example/preview.png" }
            ] }
            """;
        using var evolved = new MemoryStream(System.Text.Encoding.UTF8.GetBytes(input));
        using var fittest = new MemoryStream(System.Text.Encoding.UTF8.GetBytes(input));
        Assert.Equal(1, await catalog.ImportAsync(evolved, CancellationToken.None));
        Assert.Equal(1, await catalog.ImportAsync(fittest, CancellationToken.None, ServerProfile.SurvivalOfTheFittestApp));
        var reloaded = new WorkshopCatalog(storage);
        var usualPage = await reloaded.SearchAsync("Item", 1, false, CancellationToken.None);
        var fittestPage = await reloaded.SearchAsync("Item", 1, false, CancellationToken.None, ServerProfile.SurvivalOfTheFittestApp);
        var item = Assert.Single(usualPage.Items);
        Assert.Equal("10001", item.Id);
        Assert.Equal("Building tools", item.Description);
        Assert.Equal("https://images.steamusercontent.com/ugc/1/preview/", item.SafePreviewUrl);
        var other = Assert.Single(fittestPage.Items);
        Assert.Equal("10002", other.Id);
        Assert.Null(other.SafePreviewUrl);
        Assert.Contains("appid=407530", WorkshopCatalog.CommunityUrl("Item", game: ServerProfile.SurvivalOfTheFittestApp));
    }

    [Fact]
    public void SteamMetadataResolvesPublicAndSelectedBranchBuilds()
    {
        const string response = """
            "376030"
            {
                "branches"
                {
                    "public"
                    {
                        "buildid" "21241282"
                    }
                    "preaquatica"
                    {
                        "buildid" "13834083"
                    }
                }
            }
            """;
        Assert.Equal("21241282", SteamInstaller.ParseBranchBuild(response, ""));
        Assert.Equal("13834083", SteamInstaller.ParseBranchBuild(response, "preaquatica"));
        Assert.Null(SteamInstaller.ParseBranchBuild(response, "missing"));
    }

    [Fact]
    public void WorkshopIdParsingMaintainsLoadOrder()
    {
        Assert.Equal(["14567", "22"], WorkshopInstaller.Parse("14567, 22"));
        Assert.Throws<ManagerException>(() => WorkshopInstaller.Parse("22,22"));
        Assert.Throws<ManagerException>(() => WorkshopInstaller.Parse("123; anything"));
    }

    [Fact]
    public void ExecutableOverridesRequireHostApprovalAndStayInTheProfileRoot()
    {
        const string executable = "alternate/ArkServer.exe";
        var (manager, _) = Create([executable]);
        var profile = manager.Save(new ServerProfile { ExecutableOverride = executable });
        Assert.True(Storage.SamePath(Path.GetFullPath(Path.Combine(profile.Directory, executable)), manager.Preview(profile.Id).Executable));
        Assert.Throws<ManagerException>(() => manager.Save(profile with { ExecutableOverride = "../ArkServer.exe" }));
        Assert.Throws<ManagerException>(() => manager.Save(profile with { ExecutableOverride = "another/ArkServer.exe" }));
        Assert.Equal(executable, manager.Profile(profile.Id).ExecutableOverride);
    }

    [Fact]
    public void ImportedCatalogsPersistAndRemovingOneRevealsOriginalDefaults()
    {
        var basePath = Path.Combine(directory, "base");
        Directory.CreateDirectory(basePath);
        File.WriteAllText(Path.Combine(basePath, "original.gamedata"),
            """{"Items":[{"ClassName":"Stone_C","Name":"Base stone"}],"PlayerLevels":[{"XPRequired":15}]}""");
        var options = new ManagerOptions { DataPath = directory, GameDataPath = basePath };
        var library = new GameDataLibrary(options);
        library.Import("override.gamedata",
            """{"Items":[{"ClassName":"Stone_C","Name":"Custom stone"}],"PlayerLevels":[{"XPRequired":24}]}""");
        var fresh = new GameDataLibrary(options);
        Assert.Equal("Custom stone", Assert.Single(fresh.Search("Items", "Stone_C")).Name);
        Assert.Equal(25, fresh.ExperienceCap(creature: false));
        Assert.Throws<ManagerException>(() => fresh.Import("../unsafe.gamedata", "{}"));
        Assert.Throws<ManagerException>(() => fresh.Import("invalid.gamedata", """{"Items":42}"""));
        Assert.Throws<ManagerException>(() => fresh.Import("override.gamedata", """{"Items":[]}"""));
        fresh.Remove("override.gamedata");
        Assert.Equal("Base stone", Assert.Single(fresh.Search("Items", "Stone_C")).Name);
        Assert.Equal(16, fresh.ExperienceCap(creature: false));
    }

    [Fact]
    public void LegacyLaunchOptionsMigrateAndCannotReplaceManagedPorts()
    {
        var (manager, _) = Create();
        var profile = manager.Import(Guid.NewGuid(), """
            {
              "ProfileName":"Launch fixture",
              "ServerMap":"TheIsland",
              "EnableAutoStart":true,
              "AutoRestartIfShutdown":true,
              "EnableServerAutoForceRespawnWildDinosInterval":true,
              "ServerAutoForceRespawnWildDinosInterval":7200,
              "AllowCrateSpawnsOnTopOfStructures":true,
              "SOTF_Enabled":true,
              "SOTF_EvoEventInterval":200,
              "SOTF_NoEvents":true,
              "NewYear1UTC":{"HasValue":true,"Value":"2027-01-01T00:00:00Z"},
              "AdditionalArgs":"?Port=9?ClampItemStats=true"
            }
            """, "");
        var arguments = manager.Preview(profile.Id).Arguments;
        Assert.True(profile.AutoStart);
        Assert.True(profile.Recover);
        Assert.Contains("-noevents", arguments);
        Assert.Contains("?ServerAutoForceRespawnWildDinosInterval=7200", arguments[0]);
        Assert.Contains("?AllowCrateSpawnsOnTopOfStructures=True", arguments[0]);
        Assert.Contains("?EvoEventInterval=200", arguments[0]);
        Assert.Contains("?ClampItemStats=True", arguments[0]);
        Assert.Contains("?NewYear1UTC=1798761600", arguments[0]);
        Assert.Contains("?Port=7777", arguments[0]);
        Assert.DoesNotContain("?Port=9", arguments[0]);
        Assert.Throws<ManagerException>(() => manager.Save(profile with { TravelOptions = "Port=9" }));
        Assert.Throws<ManagerException>(() => manager.Save(profile with { TravelOptions = "ClampItemStats=true?Port=9" }));
    }

    private (ServerManager Manager, Storage Storage) Create(string[]? executables = null, int liveSaveDelay = 60,
        RemoteConsoleTarget[]? remoteConsoles = null, string? steamCmd = null)
    {
        var options = new ManagerOptions { DataPath = directory, AllowedServerExecutables = executables ?? [],
            LiveBackupSaveDelaySeconds = liveSaveDelay, RemoteConsoles = remoteConsoles ?? [], SteamCmd = steamCmd };
        var storage = new Storage(options);
        var platform = new ArkPlatform();
        var tools = new SteamTools(options, platform, storage);
        return (new(storage, platform, new SteamInstaller(platform, tools), new BackupStore(storage),
            new RconClient(), new WorkshopInstaller(tools), options: options), storage);
    }

    public void Dispose()
    {
        if (Directory.Exists(directory))
            Directory.Delete(directory, recursive: true);
    }
}








