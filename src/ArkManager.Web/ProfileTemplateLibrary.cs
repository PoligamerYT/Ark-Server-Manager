using System.Text.Json;
using System.Text.Json.Serialization;
using ArkManager.Core;
using ArkManager.Infrastructure;

namespace ArkManager.Web;

internal sealed record ProfileTemplateOption(string Key, string Name, string? CommunityId = null, string? Version = null,
    bool SurvivalOfTheFittest = false);
internal sealed record ProfileTemplateContent(ProfileTemplateOption Option, ServerProfile? Profile, Dictionary<string, string> Files,
    Schedule[] Schedules, bool InstallTekWrapper = false, string? Package = null, string[]? Mods = null);
internal sealed record PrivateTemplateEditorData(ProfileTemplateContent Content, string Revision);
internal sealed record TemplateSchedule(Operation Operation, int IntervalMinutes, DateTimeOffset NextRun, string? Message,
    DayOfWeek[]? Weekdays, TimeOnly? LocalTime, string? TimeZoneId, bool IsPaused)
{
    public static TemplateSchedule From(Schedule task) => new(task.Operation, task.IntervalMinutes, task.NextRun,
        task.Message, task.Weekdays, task.LocalTime, task.TimeZoneId, task.IsPaused);
}

internal sealed record ProfileTemplateRecord(ProfileTemplateOption Option, ServerProfile? Profile, Dictionary<string, string>? Files,
    Schedule[]? Schedules, string? Package, string[]? Mods = null, bool InstallTekWrapper = false);

internal sealed class ProfileTemplateLibrary(Storage storage, ServerManager manager, ScheduleStore schedules)
{
    private static readonly string[] ConfigFiles = ["Game", "GameUserSettings", "Engine"];
    private static readonly ProfileTemplateOption[] Official =
    [
        new("official:pve", CommunityPreset.OfficialTitle + " · PvE", CommunityPreset.Builtin, CommunityPreset.BuiltinVersion),
        new("official:pvp", CommunityPreset.OfficialTitle + " · PvP", CommunityPreset.Builtin, CommunityPreset.BuiltinVersion)
    ];
    private static readonly JsonSerializerOptions EditorJson = new(JsonSerializerDefaults.Web)
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() }
    };
    private readonly object gate = new();
    private static readonly Dictionary<string, string[]> HostSettings = new(StringComparer.OrdinalIgnoreCase)
    {
        ["SessionSettings"] = ["Port", "QueryPort", "MultiHome", "AltSaveDirectoryName"],
        ["ServerSettings"] = ["Port", "QueryPort", "RCONPort", "MultiHome", "AltSaveDirectoryName"],
        ["MultiHome"] = ["MultiHome"]
    };

    public static bool IsHostSetting(SettingEntry entry) => IsHostSetting(entry.Section, entry.Key);
    public static bool IsHostSetting(string section, string key) => HostSettings.TryGetValue(section, out var keys) &&
        keys.Contains(key, StringComparer.OrdinalIgnoreCase);

    private static Dictionary<string, string> TemplateFiles(Dictionary<string, string> files)
    {
        return files.ToDictionary(file => file.Key, file =>
        {
            var ini = file.Value;
            foreach (var (section, values) in IniDocument.ReadSections(ini))
                foreach (var key in values.Keys.Where(key => IsHostSetting(section, key)))
                    ini = IniDocument.Set(ini, section, key, null);
            return ini;
        });
    }

    private static ServerProfile WithoutHostBinding(ServerProfile profile) => CopyToDraft(profile, new ServerProfile { Id = profile.Id });

    public static ServerProfile CopyToDraft(ServerProfile source, ServerProfile target) => source with
    {
        Id = target.Id,
        Name = target.Name == "New server" ? source.Name : target.Name,
        Directory = target.Directory, ExecutableOverride = target.ExecutableOverride,
        ListenAddress = target.ListenAddress, GamePort = target.GamePort, QueryPort = target.QueryPort, RconPort = target.RconPort,
        CpuAffinityMask = target.CpuAffinityMask, SaveDirectoryName = target.SaveDirectoryName,
        TekInformation = source.TekInformation is { } tek ? tek with { SharedProfileId = null } : null,
        TekWrapperInstallPending = false, Revision = 0, StartRequested = false
    };

    public T Use<T>(string key, Func<ProfileTemplateContent, T> apply)
    {
        lock (gate)
            return apply(Open(key));
    }

    public static string Fingerprint(ProfileTemplateContent template) => CommunityPreset.Hash(JsonSerializer.Serialize(template, EditorJson));

    public static bool IsPrivateKey(string? key) => key is { Length: 38 } && key.StartsWith("local:", StringComparison.Ordinal) &&
        Guid.TryParseExact(key.AsSpan(6), "N", out _);

    public IReadOnlyList<ProfileTemplateOption> List()
    {
        lock (gate)
        {
            var excluded = Unsubscribed();
            var official = excluded.Contains(CommunityPreset.Builtin) ? [] : Official.Select(option =>
                Storage.Read<ProfileTemplateRecord>(RecordPath(option.Key))?.Option ?? option).ToArray();
            if (!Directory.Exists(LibraryPath)) return official;
            var records = Directory.EnumerateFiles(LibraryPath, "*.json").Select(path =>
                Storage.Read<ProfileTemplateRecord>(Storage.SafePath(path))).OfType<ProfileTemplateRecord>()
                .Select(record => record.Option with { SurvivalOfTheFittest = record.Profile?.SurvivalOfTheFittest == true })
                .Where(option => option.CommunityId != CommunityPreset.Builtin &&
                    (option.CommunityId is null || !excluded.Contains(option.CommunityId)));
            return official.Concat(records.OrderBy(option => option.Name, StringComparer.CurrentCultureIgnoreCase)).ToArray();
        }
    }

    public void SetSubscription(string id, bool subscribed)
    {
        lock (gate)
        {
            var excluded = Unsubscribed();
            if (subscribed ? excluded.Remove(id) : excluded.Add(id))
                Storage.Save(SubscriptionPath, excluded);
        }
    }

    public void SavePrivate(Guid id, string name)
    {
        name = ValidateName(name);
        var snapshot = manager.ReadProfileTemplate(id);
        var option = new ProfileTemplateOption("local:" + Guid.NewGuid().ToString("N"), name);
        var install = !snapshot.Profile.SurvivalOfTheFittest && (snapshot.Profile.TekWrapperInstallPending ||
            manager.InspectTekNative(id).Condition == TekNativeCondition.Official);
        Save(new(option, WithoutHostBinding(snapshot.Profile), TemplateFiles(snapshot.Files),
            schedules.List(id).ToArray(), null, InstallTekWrapper: install));
    }

    public PrivateTemplateEditorData EditPrivate(string key)
    {
        lock (gate)
        {
            var (record, revision) = ReadPrivate(key);
            return new(new(record.Option, WithoutHostBinding(record.Profile!), TemplateFiles(record.Files ?? []),
                record.Schedules ?? [], record.InstallTekWrapper), revision);
        }
    }

    public void UpdatePrivate(string key, string revision, string name, ServerProfile profile, IReadOnlyList<TemplateSchedule> entries,
        Dictionary<string, string> files, bool installTekWrapper = false)
    {
        name = ValidateName(name);
        if (!ConfigFiles.All(files.ContainsKey) || files.Count != ConfigFiles.Length ||
            files.Values.Any(text => text.Length > 2_000_000 || text.Contains('\0')))
            throw new ManagerException("The template settings exceed their size limits or contain invalid text.");
        lock (gate)
        {
            var (record, currentRevision) = ReadPrivate(key);
            RequireRevision(revision, currentRevision);
            var old = record.Profile!;
            profile = WithoutHostBinding(profile) with { Id = old.Id, Name = profile.Name };
            if (profile.SurvivalOfTheFittest && installTekWrapper)
                throw new ManagerException("TEKWrapper supports Survival Evolved profiles only.");
            if (new[] { profile.Name, profile.Directory, profile.ExecutableOverride, profile.Map, profile.MapWorkshopId,
                    profile.TotalConversionId, profile.ProceduralMapName, profile.ListenAddress, profile.ClusterId,
                    profile.SaveDirectoryName, profile.LaunchOptions, profile.TravelOptions, profile.SteamBranch, profile.CpuAffinityMask }
                .Any(value => value is null))
                throw new ManagerException("Use an empty string for blank profile fields.");
            profile.Validate();
            WorkshopInstaller.Parse(IniDocument.Get(files["GameUserSettings"], "ServerSettings", "ActiveMods"));
            foreach (var kind in ConfigFiles)
                if (record.Files?.GetValueOrDefault(kind) is { } previous &&
                    previous.Replace("\r\n", "\n") == files[kind].Replace("\r\n", "\n"))
                    files[kind] = previous;

            if (entries.Count > 500 || entries.Any(entry => entry is null))
                throw new ManagerException("A template may contain up to 500 valid schedules.");
            var tasks = entries.Select(entry => ScheduleStore.ValidateTemplateSchedule(profile.Id, entry.Operation, entry.IntervalMinutes,
                entry.NextRun, entry.Message, entry.Weekdays, entry.LocalTime, entry.TimeZoneId, entry.IsPaused)).ToArray();
            Storage.Save(RecordPath(key), record with { Option = record.Option with { Name = name },
                Profile = profile, Files = TemplateFiles(files), Schedules = tasks, InstallTekWrapper = installTekWrapper });
        }
    }

    public void RemovePrivate(string key, string revision)
    {
        lock (gate)
        {
            var (_, currentRevision) = ReadPrivate(key);
            RequireRevision(revision, currentRevision);
            File.Delete(RecordPath(key));
        }
    }

    public (string Package, string[] Mods) Publication(string key, bool shareMods)
    {
        ProfileTemplateRecord record;
        lock (gate)
            (record, _) = ReadPrivate(key);
        if (record.Profile!.SurvivalOfTheFittest)
            throw new ManagerException("Community publishing supports ARK: Survival Evolved templates.");
        var values = CommunityPreset.Export(record.Files ?? []);
        var mods = shareMods ? WorkshopInstaller.Parse(IniDocument.Get(record.Files?.GetValueOrDefault("GameUserSettings") ?? "",
            "ServerSettings", "ActiveMods")) : [];
        return (CommunityPreset.Encode(values), mods);
    }

    private (ProfileTemplateRecord Record, string Revision) ReadPrivate(string key)
    {
        if (!IsPrivateKey(key)) throw new ManagerException("Choose one of your private templates.");
        var path = RecordPath(key);
        if (!File.Exists(path)) throw new ManagerException("This private template is unavailable.");
        var text = File.ReadAllText(path);
        var record = JsonSerializer.Deserialize<ProfileTemplateRecord>(text, EditorJson);
        if (record?.Profile is null || record.Option.Key != key || record.Option.CommunityId is not null)
            throw new ManagerException("This private template is unavailable.");
        return (record, CommunityPreset.Hash(text));
    }

    private static string ValidateName(string name)
    {
        name = name.Trim();
        if (name.Length is < 1 or > 100 || name.Any(char.IsControl))
            throw new ManagerException("Enter a template name between 1 and 100 characters.");
        return name;
    }

    private static void RequireRevision(string revision, string current)
    {
        if (revision != current) throw new ManagerException("This template changed. Review the current version and try again.");
    }

    public void Install(string id, string version, string title, string package, string[]? mods = null, bool subscribe = false)
    {
        if (id == CommunityPreset.Builtin) return;
        if (CommunityEndpoints.SafeId(id) is null || !CommunityEndpoints.IsReleaseNumber(version))
            throw new ManagerException("This Workshop version is invalid.");
        _ = CommunityPreset.Decode(package);
        lock (gate)
        {
            if (!subscribe && Unsubscribed().Contains(id)) return;
            Save(new(new("community:" + id + ":" + version, title + " · v" + version, id, version), null, null, null, package, mods));
            if (subscribe) SetSubscription(id, true);
        }
    }

    public void InstallOfficial(string version, string package, string[] mods, bool subscribe)
    {
        lock (gate)
        {
            if (!subscribe && Unsubscribed().Contains(CommunityPreset.Builtin)) return;
            foreach (var option in Official)
            {
                var mode = option.Key["official:".Length..];
                var variant = CommunityPreset.OfficialVariant(package, mode);
                Save(new(option with { Version = version }, null, null, null, variant, mods));
            }
            if (subscribe) SetSubscription(CommunityPreset.Builtin, true);
        }
    }

    public ProfileTemplateContent Open(string key)
    {
        if (key.Length > 60) throw new ManagerException("This template is unavailable.");
        ProfileTemplateRecord? record;
        lock (gate)
        {
            var excluded = Unsubscribed();
            var official = Official.SingleOrDefault(option => option.Key == key);
            if (official is not null && !excluded.Contains(CommunityPreset.Builtin))
            {
                var cached = Storage.Read<ProfileTemplateRecord>(RecordPath(key));
                var package = cached?.Package ?? CommunityPreset.Baseline(key["official:".Length..]);
                return new(cached?.Option ?? official, null, CommunityPreset.NewProfileFiles(package, cached?.Mods), [],
                    Package: package, Mods: cached?.Mods);
            }
            record = Storage.Read<ProfileTemplateRecord>(RecordPath(key));
            if (record?.Option.CommunityId is { } id && excluded.Contains(id)) record = null;
        }
        if (record is null || record.Option.Key != key) throw new ManagerException("This template is unavailable.");
        var option = record.Option with { SurvivalOfTheFittest = record.Profile?.SurvivalOfTheFittest == true };
        return new(option, record.Profile is { } profile ? WithoutHostBinding(profile) : null,
            record.Package is null ? TemplateFiles(record.Files ?? []) : CommunityPreset.NewProfileFiles(record.Package, record.Mods),
                record.Schedules ?? [], record.InstallTekWrapper, record.Package, record.Mods);
    }

    private void Save(ProfileTemplateRecord record)
    {
        lock (gate)
            Storage.Save(RecordPath(record.Option.Key), record);
    }

    private HashSet<string> Unsubscribed() => Storage.Read<HashSet<string>>(SubscriptionPath) ?? [];
    private string SubscriptionPath => Storage.SafePath(Path.Combine(storage.Data, "workshop", "subscription-exclusions.json"));
    private string LibraryPath => Storage.SafePath(Path.Combine(storage.Data, "workshop", "profile-templates"));
    private string RecordPath(string key) => Storage.SafePath(Path.Combine(LibraryPath, CommunityPreset.Hash(key) + ".json"));
}
