using System.Collections.Concurrent;
using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text;
using ArkManager.Core;
using Activity = ArkManager.Core.Activity;

namespace ArkManager.Infrastructure;

public sealed record LaunchPreview(string Executable, IReadOnlyList<string> Arguments);
public sealed record OperationNotice(Guid ProfileId, string Profile, Operation Operation, bool Succeeded);

public sealed class ServerManager(Storage storage, IArkPlatform platform, SteamInstaller steam,
    BackupStore backups, RconClient rcon, WorkshopInstaller workshop, MetricsHistory? metrics = null, WorkshopMetadata? workshopMetadata = null,
    ManagerOptions? options = null, SteamQuery? steamQuery = null)
{
    private readonly object gate = new();
    private bool panelMaintenance;
    private readonly Dictionary<Guid, ActiveOperation> operations = new();
    private readonly ConcurrentDictionary<Guid, ConcurrentQueue<Activity>> activity = new();
    private readonly ConcurrentDictionary<int, (DateTimeOffset At, TimeSpan Cpu, double Percent)> samples = new();
    private readonly ConcurrentDictionary<Guid, StartupProgress> startups = new();
    private readonly SteamQuery queryClient = steamQuery ?? new();
    private string ProfilesPath => Path.Combine(storage.Data, "profiles.json");

    private sealed class StartupProgress(int pid, DateTime started, bool launchedHere)
    {
        private string? readySource;
        public int Pid { get; } = pid;
        public DateTime Started { get; } = started;
        public bool LaunchedHere { get; } = launchedHere;
        public ServerConsoleEvents ConsoleEvents { get; } = new();
        public string? ReadySource => Volatile.Read(ref readySource);
        public bool TryMarkReady(string source) => Interlocked.CompareExchange(ref readySource, source, null) is null;
        public DateTime LastProbe;
    }

    public IReadOnlyList<ServerProfile> Profiles()
    {
        lock (gate)
            return LoadProfiles();
    }

    public ServerProfile Profile(Guid id) =>
        Profiles().FirstOrDefault(profile => profile.Id == id) ?? throw new ManagerException("Server profile not found.");

    public string TekManagementDirectory(Guid id)
    {
        lock (gate)
        {
            Profile(id);
            return Storage.SafePath(Path.Combine(storage.Data, "tek-wrapper", id.ToString("N")));
        }
    }

    public T MutateTek<T>(Guid id, Func<ServerProfile, string, string, T> action)
    {
        lock (gate)
        {
            var profile = Profile(id);
            EnsureIdle(id);
            RequireStopped(profile);
            if (profile.SurvivalOfTheFittest)
                throw new ManagerException("TEKWrapper supports Survival Evolved profiles only.");
            var root = Root(profile);
            var state = Storage.SafePath(Path.Combine(storage.Data, "tek-wrapper", id.ToString("N")));
            return action(profile, root, state);
        }
    }

    public void TekActivity(Guid id, string message) => Report(id, message);

    public void ClearTekWrapperInstallRequest(Guid id)
    {
        lock (gate)
        {
            var profiles = LoadProfiles();
            if (profiles.SingleOrDefault(profile => profile.Id == id) is not { TekWrapperInstallPending: true } profile)
                return;
            profile.TekWrapperInstallPending = false;
            Storage.Save(ProfilesPath, profiles);
        }
    }

    public (ServerProfile Profile, Dictionary<string, string> Files) ReadProfileTemplate(Guid id)
    {
        lock (gate)
        {
            var profile = Profile(id);
            var files = new[] { "Game", "GameUserSettings", "Engine" }.ToDictionary(kind => kind, kind => ReadConfig(id, kind).Text);
            return (profile, files);
        }
    }

    public ServerProfile Save(ServerProfile profile) => Save(profile, null);

    public ServerProfile Save(ServerProfile profile, IReadOnlyDictionary<string, string>? templateFiles)
    {
        profile = profile with { };
        profile.Validate();
        var address = LocalAddress(profile);
        if (profile.ListenAddress.Length > 0)
            profile.ListenAddress = address.ToString();
        lock (gate)
        {
            var all = LoadProfiles();
            var old = all.SingleOrDefault(item => item.Id == profile.Id);
            if (old is not null && templateFiles is not null)
                throw new ManagerException("Profile templates can only initialize new profiles.");
            ValidateSharedTekInformation(profile, all);
            EnsureIdle(profile.Id);
            if (old is not null)
            {
                RequireStopped(old);
                if (profile.Revision != old.Revision)
                    throw new ManagerException("This profile has changed. Reselect the profile before saving.");
                profile.Revision = old.Revision + 1;
                profile.StartRequested = old.StartRequested;
                profile.TekWrapperInstallPending = old.TekWrapperInstallPending;
            }
            else
            {
                profile.Revision = 1;
                profile.StartRequested = false;
            }

            if (profile.TekWrapperInstallPending && profile.SurvivalOfTheFittest)
                throw new ManagerException("TEKWrapper supports Survival Evolved profiles only.");

            profile.Directory = storage.ServerDirectory(string.IsNullOrWhiteSpace(profile.Directory)
                ? storage.DefaultDirectory(profile.Id) : profile.Directory);
            profile.ExecutableOverride = storage.ApproveExecutable(profile.ExecutableOverride);
            _ = Executable(profile);
            CheckInstalledEdition(profile, profile.Directory);
            foreach (var other in all.Where(item => item.Id != profile.Id))
            {
                if (Storage.Within(profile.Directory, other.Directory) || Storage.Within(other.Directory, profile.Directory))
                    throw new ManagerException("Each profile must have a separate installation directory.");
            }
            if (old is null)
                all.Add(profile);
            else
                all[all.IndexOf(old)] = profile;
            var files = templateFiles?.Where(entry => entry.Value.Length > 0).Select(entry =>
            {
                var path = IniPath(profile, entry.Key);
                if (entry.Value.Length > 2_000_000 || entry.Value.Contains('\0') || File.Exists(path))
                    throw new ManagerException("Choose a directory without conflicting configuration files or create the profile without a template.");
                if (entry.Key == "GameUserSettings")
                    WorkshopInstaller.Parse(IniDocument.Get(entry.Value, "ServerSettings", "ActiveMods"));
                var text = entry.Key == "GameUserSettings" ? WriteSharedSettings(profile, null, entry.Value) : entry.Value;
                return (Path: path, Text: text, Previous: (string?)null, Encoding: ExistingEncoding(path));
            }).ToList() ?? [];
            if (old is not null || templateFiles?.GetValueOrDefault("GameUserSettings") is not { Length: > 0 })
            {
                var path = IniPath(profile, "GameUserSettings");
                var previous = File.Exists(path) ? File.ReadAllText(path) : null;
                var next = old is not null || previous is null
                    ? WriteSharedSettings(profile, old ?? new ServerProfile(), previous ?? "") : previous;
                if (next != (previous ?? ""))
                    files.Add((path, next, previous, ExistingEncoding(path)));
            }
            var written = 0;
            try
            {
                foreach (var file in files)
                {
                    Storage.Write(file.Path, file.Text, file.Encoding);
                    written++;
                }
                Storage.Save(ProfilesPath, all);
            }
            catch
            {
                foreach (var file in files.Take(written).Reverse())
                {
                    if (file.Previous is null) File.Delete(file.Path);
                    else Storage.Write(file.Path, file.Previous, file.Encoding);
                }
                throw;
            }
            return profile;
        }
    }

    public void Delete(Guid id)
    {
        lock (gate)
        {
            var profile = Profile(id);
            EnsureIdle(id);
            RequireStopped(profile);
            Storage.Save(ProfilesPath, LoadProfiles().Where(item => item.Id != id).ToArray());
            metrics?.Remove(id);
            activity.TryRemove(id, out _);
        }
    }

    public ServerProfile Duplicate(Guid id, string name)
    {
        lock (gate)
        {
            var source = Profile(id);
            EnsureIdle(id);
            var configs = new[] { "Game", "GameUserSettings", "Engine" }
                .Select(kind => (Kind: kind, Text: ReadConfig(id, kind).Text)).ToArray();
            var duplicate = source with { Id = Guid.NewGuid(), Name = name, Directory = "", Revision = 0,
                StartRequested = false, AutoStart = false, TekInformation = null, TekWrapperInstallPending = false };
            duplicate.Validate();
            duplicate.Directory = storage.ServerDirectory(storage.DefaultDirectory(duplicate.Id));
            if (Directory.Exists(duplicate.Directory) || File.Exists(duplicate.Directory))
                throw new ManagerException("The new profile directory is already in use.");
            foreach (var (kind, config) in configs)
            {
                if (config.Length == 0) continue;
                var text = kind == "GameUserSettings" ? ScrubPasswords(config) : config;
                Storage.Write(IniPath(duplicate, kind), text);
            }
            return Save(duplicate);
        }

        static string ScrubPasswords(string ini)
        {
            foreach (var section in IniDocument.ReadSections(ini))
                foreach (var key in section.Value.Keys.Where(key => key.Contains("Password", StringComparison.OrdinalIgnoreCase)))
                    ini = IniDocument.Set(ini, section.Key, key, null);
            return ini;
        }
    }

    public ServerProfile ImportInstallation(string directory, string? name, string? map)
    {
        var root = storage.ServerDirectory(directory);
        if (!File.Exists(platform.ServerExecutable(root)))
            throw new ManagerException("The directory does not contain a dedicated server for this platform.");
        var saved = Storage.SafePath(Path.Combine(root, "ShooterGame", "Saved"));
        var config = platform.ConfigDirectory(saved);
        var path = Storage.SafePath(Path.Combine(config, "GameUserSettings.ini"));
        var text = File.Exists(path) ? File.ReadAllText(path) : "";
        var saves = Storage.SafePath(Path.Combine(saved, "SavedArks"));
        var worlds = Directory.Exists(saves)
            ? Directory.EnumerateFiles(saves, "*.ark").Select(Path.GetFileNameWithoutExtension).ToArray() : [];
        return Save(new ServerProfile
        {
            Name = !string.IsNullOrWhiteSpace(name) ? name :
                IniDocument.Get(text, "SessionSettings", "SessionName")?.Trim('"') ?? Path.GetFileName(root),
            Directory = root,
            SurvivalOfTheFittest = SteamInstaller.HasApp(root, ServerProfile.SurvivalOfTheFittestServerApp) &&
                !SteamInstaller.HasApp(root, ServerProfile.SurvivalEvolvedServerApp),
            Map = !string.IsNullOrWhiteSpace(map) ? map : worlds.Length == 1 ? worlds[0]! : "TheIsland",
            GamePort = Number("SessionSettings", "Port", 7777),
            QueryPort = Number("SessionSettings", "QueryPort", 27015),
            RconPort = Number("ServerSettings", "RCONPort", 32330),
            MaxPlayers = Number("/Script/Engine.GameSession", "MaxPlayers", 70)
        });

        int Number(string section, string key, int fallback) =>
            int.TryParse(IniDocument.Get(text, section, key), NumberStyles.Integer, CultureInfo.InvariantCulture, out var value)
                ? value : fallback;
    }

    public ServerProfile Import(Guid id, string json, string directory)
    {
        using var document = JsonDocument.Parse(json, new JsonDocumentOptions { AllowTrailingCommas = true });
        var legacy = document.RootElement;
        if (legacy.ValueKind == JsonValueKind.Object && legacy.TryGetProperty("name", out _) &&
            legacy.TryGetProperty("gamePort", out _) && legacy.TryGetProperty("map", out _))
        {
            var imported = legacy.Deserialize<ServerProfile>(new JsonSerializerOptions(JsonSerializerDefaults.Web))
                ?? throw new ManagerException("The exported profile is invalid.");
            if (!string.IsNullOrWhiteSpace(directory))
                imported.Directory = directory;
            return Save(imported with { Id = id });
        }
        if (legacy.ValueKind != JsonValueKind.Object || !legacy.TryGetProperty("ProfileName", out _))
            throw new ManagerException("Select an ASM JSON .profile file.");
        var map = String("ServerMap", "TheIsland").Split('/', StringSplitOptions.RemoveEmptyEntries);
        var procedural = legacy.TryGetProperty("PGM_Enabled", out var enabled) && enabled.ValueKind == JsonValueKind.True;
        var mapWorkshop = !procedural && map is [var game, var mods, var workshopId, _] &&
            game.Equals("Game", StringComparison.OrdinalIgnoreCase) && mods.Equals("Mods", StringComparison.OrdinalIgnoreCase)
                ? workshopId : !procedural && map.Length == 1 && ulong.TryParse(map[0], out _) ? map[0] : "";
        return Save(new ServerProfile
        {
            Id = id,
            Name = String("ProfileName", "Imported server"),
            Directory = string.IsNullOrWhiteSpace(directory) ? String("InstallDirectory", "") : directory,
            Map = map.LastOrDefault() ?? "TheIsland",
            MapWorkshopId = mapWorkshop,
            SurvivalOfTheFittest = IsTrue("SOTF_Enabled"),
            TotalConversionId = String("TotalConversionModId", ""),
            ProceduralMapName = procedural ? String("PGM_Name", "PGARK") : "",
            GamePort = Number("ServerPort", 7777),
            QueryPort = Number("QueryPort", 27015),
            RconPort = Number("RCONPort", 32330),
            ListenAddress = String("ServerIP", ""),
            MaxPlayers = Number("MaxPlayers", 70),
            SteamBranch = Branch(),
            ClusterId = String("CrossArkClusterId", ""),
            SaveDirectoryName = String("AltSaveDirectoryName", ""),
            Priority = Enum.TryParse<ServerPriority>(String("ProcessPriority", ""), true, out var priority) && Enum.IsDefined(priority)
                ? priority : ServerPriority.Default,
            CpuAffinityMask = legacy.TryGetProperty("ProcessAffinity", out var affinity) &&
                ulong.TryParse(affinity.ToString(), NumberStyles.None, CultureInfo.InvariantCulture, out var mask) &&
                mask > 0 ? mask.ToString("X", CultureInfo.InvariantCulture) : "",
            LaunchOptions = LegacyArguments(),
            TravelOptions = LegacyTravel(),
            ImprintLimit = LegacyImprintLimit(),
            AutoStart = IsTrue("EnableAutoStart"),
            Recover = IsTrue("AutoRestartIfShutdown")
        });

        string Branch()
        {
            var name = String("BranchName", "");
            return name.Length <= 100 && name.All(character => char.IsAsciiLetterOrDigit(character) || character is '_' or '-')
                ? name : "";
        }

        bool IsTrue(string key) => legacy.TryGetProperty(key, out var value) && value.ValueKind == JsonValueKind.True;

        int? LegacyImprintLimit()
        {
            if (!legacy.TryGetProperty("Imprintlimit", out var value)) return null;
            if (value.ValueKind == JsonValueKind.Object)
            {
                if (!value.TryGetProperty("HasValue", out var enabled) || enabled.ValueKind != JsonValueKind.True ||
                    !value.TryGetProperty("Value", out var unwrapped)) return null;
                value = unwrapped;
            }
            return value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out var limit) ? limit : null;
        }

        string LegacyTravel()
        {
            var options = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var setting in LaunchSettings.Travel)
            {
                if (setting.Name == "ServerAutoForceRespawnWildDinosInterval" && !IsTrue("EnableServerAutoForceRespawnWildDinosInterval"))
                    continue;
                if (setting.Name is "EvoEventInterval" or "RingStartTime" && !IsTrue("SOTF_Enabled"))
                    continue;
                var key = setting.Name is "EvoEventInterval" or "RingStartTime" ? "SOTF_" + setting.Name : setting.Name;
                if (!legacy.TryGetProperty(key, out var member))
                    continue;
                if (member.ValueKind == JsonValueKind.Object)
                {
                    if (!member.TryGetProperty("HasValue", out var active) || active.ValueKind != JsonValueKind.True ||
                        !member.TryGetProperty("Value", out var stored))
                        continue;
                    member = stored;
                }
                if (setting.Name is "NewYear1UTC" or "NewYear2UTC" && member.ValueKind == JsonValueKind.String &&
                    DateTimeOffset.TryParse(member.GetString(), CultureInfo.InvariantCulture, DateTimeStyles.AssumeLocal, out var date))
                {
                    if (date.ToUnixTimeSeconds() >= 0)
                        options[key] = date.ToUnixTimeSeconds().ToString(CultureInfo.InvariantCulture);
                    continue;
                }
                if (LaunchSettings.Normalize(setting, member.ToString()) is { } value)
                    options[setting.Name] = value;
            }

            var additional = String("AdditionalArgs", "");
            var separator = additional.IndexOfAny([' ', '\t', '\r', '\n']);
            if (separator >= 0)
                additional = additional[..separator];
            if (additional.StartsWith('?'))
                foreach (var assignment in additional.Split('?', StringSplitOptions.RemoveEmptyEntries))
                {
                    var (name, value) = LaunchSettings.SplitTravel(assignment);
                    var setting = LaunchSettings.Travel.FirstOrDefault(item => item.Name.Equals(name, StringComparison.OrdinalIgnoreCase));
                    if (setting is not null && LaunchSettings.Normalize(setting, value) is { } normalized)
                        options[setting.Name] = normalized;
                }
            return string.Join(Environment.NewLine, options.Select(option => option.Key + "=" + option.Value));
        }

        string LegacyArguments()
        {
            var switches = LaunchSettings.Switches.Where(setting => setting.LegacyProperty.Length > 0 &&
                (!setting.LegacyProperty.StartsWith("SOTF_", StringComparison.Ordinal) || IsTrue("SOTF_Enabled")) &&
                IsTrue(setting.LegacyProperty))
                .Select(setting => setting.Argument).ToList();
            if (legacy.TryGetProperty("UseBattlEye", out var battleye) && battleye.ValueKind == JsonValueKind.False)
                switches.Add(LaunchSettings.DisableBattlEye);
            var eventName = String("EventName", "");
            if (eventName is { Length: > 0 and <= 80 } && eventName.All(character => char.IsAsciiLetterOrDigit(character) || character is '_' or '-'))
                switches.Add("-ActiveEvent=" + eventName);
            return string.Join(Environment.NewLine, switches);
        }

        string String(string key, string fallback) => legacy.TryGetProperty(key, out var value) &&
            value.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(value.GetString())
                ? value.GetString()! : fallback;
        int Number(string key, int fallback) => legacy.TryGetProperty(key, out var value) &&
            value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out var parsed) ? parsed : fallback;
    }

    public Task RunAsync(Guid id, Operation operation, string? argument, CancellationToken token)
    {
        lock (gate)
        {
            if (panelMaintenance) throw new ManagerException("The web panel is preparing to restart.");
            var profile = Profile(id);
            EnsureIdle(id);
            var linked = CancellationTokenSource.CreateLinkedTokenSource(token);
            operations.Add(id, new ActiveOperation(operation, linked));
            return Task.Run(async () =>
            {
                using var cancellation = linked;
                var succeeded = false;
                try
                {
                    cancellation.Token.ThrowIfCancellationRequested();
                    Report(id, operation + " started");
                    await Execute(profile, operation, argument, (line, progress) => Report(id, line, progress), cancellation.Token);
                    Report(id, operation + " completed", 100);
                    succeeded = true;
                }
                catch (Exception ex)
                {
                    Report(id, operation + " failed. " + Error(ex));
                    throw;
                }
                finally
                {
                    lock (gate)
                        operations.Remove(id);
                    if (!cancellation.IsCancellationRequested)
                        OperationFinished?.Invoke(new(profile.Id, profile.Name, operation, succeeded));
                }
            }, CancellationToken.None);
        }
    }

    public void BeginPanelMaintenance()
    {
        lock (gate)
        {
            if (operations.Count != 0 || panelMaintenance)
                throw new ManagerException("Wait for the current server operations to finish before updating the panel.");
            panelMaintenance = true;
        }
    }

    public void CancelPanelMaintenance()
    {
        lock (gate) panelMaintenance = false;
    }

    public event Action<OperationNotice>? OperationFinished;

    public bool CancelOperation(Guid id)
    {
        ActiveOperation? active;
        lock (gate)
        {
            Profile(id);
            if (!operations.TryGetValue(id, out active) || !CanCancel(active.Kind))
                return false;
        }
        try { active.Cancellation.Cancel(); return true; }
        catch (ObjectDisposedException) { return false; }
    }

    public static bool CanCancel(Operation operation) => operation is Operation.Install or Operation.Update or Operation.Validate or
        Operation.Backup or Operation.BackupLive or Operation.Restore or Operation.RestoreWorldArchive or Operation.RestoreWorldSnapshot or
        Operation.InstallMods or Operation.CheckUpdate;

    public LaunchPreview Preview(Guid id)
    {
        var profile = Profile(id);
        var executable = Executable(profile);
        var cluster = profile.ClusterId.Length > 0 ? storage.Cluster(profile.ClusterId) : null;
        var command = platform.GameCommand(executable, ResolveLaunchProfile(profile), cluster);
        return new(command.FileName, command.ArgumentList.ToArray());
    }

    public ServerStatus Status(Guid id)
    {
        lock (gate)
            return ReadStatus(Profile(id));
    }

    public IReadOnlyList<(ServerProfile Profile, ServerStatus Status)> AllStatuses()
    {
        lock (gate)
            return LoadProfiles().Select(profile => (profile, ReadStatus(profile))).ToArray();
    }

    private ServerStatus ReadStatus(ServerProfile profile)
    {
        using var process = Locate(profile);
        var state = operations.TryGetValue(profile.Id, out var operation) ? operation.Kind.ToString() :
            process is not null ? "Starting" :
            File.Exists(Executable(profile)) ? "Stopped" : "Not installed";
        if (process is null)
        {
            startups.TryRemove(profile.Id, out _);
            return new(state);
        }
        try
        {
            var now = DateTimeOffset.UtcNow;
            if (state == "Starting")
            {
                var progress = TrackStartup(profile, process);
                if (progress.ReadySource is not null)
                    state = "Running";
            }
            var cpu = process.TotalProcessorTime;
            var sample = samples.GetOrAdd(process.Id, (now, cpu, 0));
            if (now - sample.At >= TimeSpan.FromSeconds(1))
            {
                var percent = (cpu - sample.Cpu).TotalMilliseconds / (now - sample.At).TotalMilliseconds /
                    Environment.ProcessorCount * 100;
                sample = (now, cpu, Math.Clamp(percent, 0, 100));
                samples[process.Id] = sample;
            }
            return new(state, process.Id, process.WorkingSet64, sample.Percent);
        }
        catch (InvalidOperationException) { return new(state); }
        catch (System.ComponentModel.Win32Exception) { return new(state); }
    }

    private StartupProgress TrackStartup(ServerProfile profile, Process process)
    {
        var progress = startups.GetOrAdd(profile.Id, _ => new(process.Id, process.StartTime.ToUniversalTime(), false));
        if (progress.Pid != process.Id)
            startups[profile.Id] = progress = new(process.Id, process.StartTime.ToUniversalTime(), false);
        ProbeStartup(profile, progress);
        return progress;
    }

    private void ProbeStartup(ServerProfile profile, StartupProgress progress)
    {
        var now = DateTime.UtcNow;
        if (progress.ReadySource is not null || now - progress.LastProbe < TimeSpan.FromSeconds(3))
            return;
        progress.LastProbe = now;
        _ = CheckStartupAsync(profile, progress);
    }

    private async Task CheckStartupAsync(ServerProfile profile, StartupProgress progress)
    {
        try
        {
            if (await ServerConsoleLog.StartupCompleteAsync(NativeLogPath(profile), progress.Started) ||
                !progress.LaunchedHere && await ServerConsoleLog.StartupCompleteAsync(ConsoleLogPath(profile.Id), progress.Started))
            {
                MarkReady(profile.Id, progress, "ARK reported Full Startup.");
                return;
            }

            var address = LocalAddress(profile);
            var steamReply = queryClient.ReadAsync(address, profile.QueryPort, CancellationToken.None);
            var rconReply = ReadRconPlayerCountAsync(profile, address, CancellationToken.None);
            await Task.WhenAll(steamReply, rconReply);
            if (await steamReply is { Slots: > 0 })
                MarkReady(profile.Id, progress, "ARK is responding on the Steam query port.");
            else if (await rconReply is not null)
                MarkReady(profile.Id, progress, "ARK is responding to the RCON player list command.");
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or ManagerException) { }
    }

    private void MarkReady(Guid id, StartupProgress progress, string source)
    {
        if (startups.TryGetValue(id, out var current) && ReferenceEquals(current, progress) && progress.TryMarkReady(source))
            Report(id, source);
    }

    public bool StartedWithin(Guid id, TimeSpan window)
    {
        using var process = Locate(Profile(id));
        if (process is null) return false;
        try { return DateTime.UtcNow - process.StartTime.ToUniversalTime() < window; }
        catch (InvalidOperationException) { return false; }
        catch (System.ComponentModel.Win32Exception) { return false; }
    }

    public Installation Inspect(Guid id)
    {
        var profile = Profile(id);
        var root = Root(profile);
        var ids = WorkshopItems(profile);
        return new(File.Exists(Executable(profile)), SteamInstaller.BuildId(root, profile.DedicatedAppId),
            ids.Select(mod => new ModStatus(mod, workshop.Installed(root, mod))).ToArray());
    }

    public IReadOnlyList<InstalledWorkshopFile> InstalledWorkshopFiles(Guid id)
    {
        var profile = Profile(id);
        var directory = Storage.SafePath(Path.Combine(Root(profile), "ShooterGame", "Content", "Mods"));
        if (!Directory.Exists(directory))
            return [];
        var active = WorkshopInstaller.Parse(IniDocument.Get(ReadConfig(id, "GameUserSettings").Text, "ServerSettings", "ActiveMods"))
            .ToHashSet();
        var files = new DirectoryInfo(directory).EnumerateFileSystemInfos()
            .Where(entry => !entry.Attributes.HasFlag(FileAttributes.ReparsePoint))
            .Select(entry => (Entry: entry, Id: entry is DirectoryInfo ? entry.Name :
                entry.Extension.Equals(".mod", StringComparison.OrdinalIgnoreCase) ? Path.GetFileNameWithoutExtension(entry.Name) : ""))
            .Where(item => ulong.TryParse(item.Id, NumberStyles.None, CultureInfo.InvariantCulture, out var number) &&
                number != 0 && number.ToString(CultureInfo.InvariantCulture) == item.Id)
            .GroupBy(item => item.Id)
            .OrderByDescending(group => active.Contains(group.Key)).ThenBy(group => group.Key.Length).ThenBy(group => group.Key);
        return files.Select(group => new InstalledWorkshopFile(group.Key, active.Contains(group.Key),
            group.Key == profile.MapWorkshopId || group.Key == profile.TotalConversionId,
            group.Any(item => item.Entry is DirectoryInfo), group.Any(item => item.Entry is FileInfo))).ToArray();
    }

    public IReadOnlyList<Activity> Activities(Guid id)
    {
        Profile(id);
        return ActivityQueue(id).Reverse().ToArray();
    }

    public IReadOnlyList<BackupInfo> Backups(Guid id)
    {
        Profile(id);
        return backups.List(id);
    }

    public IReadOnlyList<WorldSnapshot> WorldSnapshots(Guid id)
    {
        var profile = Profile(id);
        return backups.WorldSnapshots(ResolveMap(profile), Saved(profile));
    }

    public Task<SaveDirectoryIndex> ReadSavedAccountsAsync(Guid id, CancellationToken token)
    {
        var profile = Profile(id);
        return SaveDirectoryReader.ReadAsync(Storage.SafePath(Path.Combine(Saved(profile), BackupStore.SaveFolder(profile))), token);
    }

    public ConfigFile ReadPlayerAccess(Guid id, string kind)
    {
        var path = PlayerAccessPath(Profile(id), kind);
        var file = new FileInfo(path);
        if (file.Exists && file.Length > 1_000_000)
            throw new ManagerException("This player access file exceeds the supported size.");
        var text = file.Exists ? File.ReadAllText(path) : "";
        return new(text, IniDocument.Version(text));
    }

    public ConfigFile SavePlayerAccess(Guid id, string kind, ConfigFile draft)
    {
        lock (gate)
        {
            EnsureIdle(id);
            var profile = Profile(id);
            RequireStopped(profile);
            if (draft.Text is null || draft.Text.Length > 1_000_000)
                throw new ManagerException("Enter up to one million characters.");
            var ids = draft.Text.Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
            if (ids.Any(value => value.Length != 17 || !value.All(char.IsAsciiDigit)))
                throw new ManagerException("Enter one 17-digit Steam account ID per line.");
            if (ReadPlayerAccess(id, kind).Version != draft.Version)
                throw new ManagerException("The player access file changed on disk. Reload it before saving.");
            var path = PlayerAccessPath(profile, kind);
            var text = ids.Length == 0 ? "" : string.Join(Environment.NewLine, ids.Distinct()) + Environment.NewLine;
            Storage.Write(path, text, new UTF8Encoding(false));
            return new(text, IniDocument.Version(text));
        }
    }

    private string PlayerAccessPath(ServerProfile profile, string kind)
    {
        var binaries = Path.GetDirectoryName(Executable(profile))!;
        return Storage.SafePath(kind switch
        {
            "administrators" => Path.Combine(Saved(profile), "AllowedCheaterSteamIDs.txt"),
            "exclusive" => Path.Combine(binaries, "PlayersExclusiveJoinList.txt"),
            "reserved" => Path.Combine(binaries, "PlayersJoinNoCheckList.txt"),
            _ => throw new ManagerException("Select a valid player access list.")
        });
    }

    private string[] WorkshopItems(ServerProfile profile) =>
        WorkshopInstaller.Parse(IniDocument.Get(ReadConfig(profile.Id, "GameUserSettings").Text, "ServerSettings", "ActiveMods"))
            .Concat([profile.MapWorkshopId, profile.TotalConversionId])
            .Where(item => item.Length > 0).Distinct(StringComparer.Ordinal).ToArray();

    private ServerProfile ResolveMap(ServerProfile profile)
    {
        if (profile.MapWorkshopId.Length == 0 || profile.Map != profile.MapWorkshopId)
            return profile;
        var name = workshop.ReadMap(Root(profile), profile.MapWorkshopId)
            ?? throw new ManagerException("Install the Workshop map or enter its map name in the profile.");
        var resolved = profile with { Map = name };
        resolved.Validate();
        return resolved;
    }

    private ServerProfile ResolveLaunchProfile(ServerProfile profile)
    {
        var resolved = ResolveMap(profile);
        if (InspectTekNative(profile).Condition == TekNativeCondition.Official)
        {
            var flags = resolved.ExtraArguments().Where(argument =>
                !argument.Split('=', 2)[0].Equals(LaunchSettings.DisableBattlEye, StringComparison.OrdinalIgnoreCase) &&
                !argument.Split('=', 2)[0].Equals("-BattlEye", StringComparison.OrdinalIgnoreCase));
            resolved = resolved with { LaunchOptions = string.Join('\n', flags.Append(LaunchSettings.DisableBattlEye)) };
        }
        if (resolved.TekInformation is { Enabled: true, Publish: true, InformationUrl: null or "" } metadata)
        {
            if (options?.PublicTekInformationBaseUrl is not { Length: > 0 } address)
                throw new ManagerException("Set the public TEK metadata base URL on the host or use an external metadata URL.");
            var uri = TekMetadata.RequireUrl(address);
            if (uri.Query.Length != 0) throw new ManagerException("The public TEK metadata base URL cannot contain a query.");
            resolved = resolved with { TekInformation = metadata with { InformationUrl = $"{uri.AbsoluteUri.TrimEnd('/')}/tek-information/{profile.Id:D}.json" } };
        }
        if (LaunchSettings.ParseTravel(resolved.TravelOptions).Any(option => option.Key == "ClampItemStats"))
            return resolved;
        var sections = IniDocument.ReadSections(ReadConfig(profile.Id, "Game").Text);
        if (sections.TryGetValue("/Script/ShooterGame.ShooterGameMode", out var values) &&
            Enumerable.Range(0, 8).Any(index => values.TryGetValue($"ItemStatClamps[{index}]", out var value) &&
                int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var clamp) && clamp >= 0))
            return resolved with { TravelOptions = resolved.TravelOptions + "\nClampItemStats=True" };
        return resolved;
    }

    public System.Text.Json.Nodes.JsonObject? PublishedTekInformation(Guid id)
    {
        if (string.IsNullOrWhiteSpace(options?.PublicTekInformationBaseUrl)) return null;
        var all = Profiles();
        var profile = all.FirstOrDefault(item => item.Id == id);
        if (profile?.TekInformation is not { Enabled: true, Publish: true } info) return null;
        var source = all.FirstOrDefault(item => item.Id == info.SharedProfileId && item.Id != id && item.ClusterId == profile.ClusterId);
        return TekMetadata.PublicDocument(info.Json, source?.TekInformation?.Json);
    }

    private static void ValidateSharedTekInformation(ServerProfile profile, IReadOnlyList<ServerProfile> all)
    {
        if (profile.TekInformation?.SharedProfileId is { } id)
        {
            var source = all.FirstOrDefault(item => item.Id == id && item.ClusterId == profile.ClusterId);
            if (source?.TekInformation is not { SharedProfileId: null } shared)
                throw new ManagerException("Select a source in the same cluster that has its own information.");
            var ownName = TekMetadata.Parse(profile.TekInformation.Json)["ClusterName"]?.GetValue<string>();
            var sharedName = TekMetadata.Parse(shared.Json)["ClusterName"]?.GetValue<string>();
            if (ownName is not null && sharedName is not null && ownName != sharedName)
                throw new ManagerException("The cluster name conflicts with the shared information profile.");
        }
    }

    public string TekNativeLayout(Guid id)
        => InspectTekNative(id).Summary;

    public TekNativeState InspectTekNative(Guid id) => InspectTekNative(Profile(id));

    private TekNativeState InspectTekNative(ServerProfile profile)
    {
        var architecture = System.Runtime.InteropServices.RuntimeInformation.OSArchitecture;
        var platformOs = OperatingSystem.IsWindows() ? "Windows" : OperatingSystem.IsLinux() ? "Linux" : "Unsupported";
        var checkedAt = DateTimeOffset.UtcNow;
        if (profile.SurvivalOfTheFittest || architecture != System.Runtime.InteropServices.Architecture.X64 ||
            platformOs == "Unsupported")
            return new(TekNativeCondition.Unsupported, false, platformOs, architecture.ToString(), false, false,
                null, null, null, "Upstream documents x64 Survival Evolved on Windows and Linux.",
                ["This profile cannot use the documented native layout."], checkedAt);
        var root = Root(profile);
        var binaries = Path.GetDirectoryName(platform.ServerExecutable(root))!;
        var windows = OperatingSystem.IsWindows();
        var library = windows ? Path.Combine(root, "Engine", "Binaries", "ThirdParty", "Steamworks", "Steamv132", "Win64", "steam_api64.dll")
            : Path.Combine(binaries, "libsteam_api.so");
        var companion = Path.Combine(binaries, windows ? "steam_api64_o.dll" : "libsteam_api_o.so");
        var libraryPresent = File.Exists(Storage.SafePath(library));
        var companionPresent = File.Exists(Storage.SafePath(companion));
        var warnings = new List<string>();
        var libraryHash = libraryPresent ? TryHash(Storage.SafePath(library), "primary library", warnings) : null;
        var companionHash = companionPresent ? TryHash(Storage.SafePath(companion), "companion library", warnings) : null;
        var officialVersion = libraryHash is null ? null : TekNativeFingerprints.Version(libraryHash);
        var condition = (libraryPresent, companionPresent, officialVersion) switch
        {
            _ when libraryPresent && libraryHash is null || companionPresent && companionHash is null => TekNativeCondition.Unreadable,
            (true, true, not null) => TekNativeCondition.Official,
            (true, true, null) => TekNativeCondition.Modified,
            (true, false, not null) => TekNativeCondition.Incomplete,
            (true, false, null) => TekNativeCondition.NotInstalled,
            (false, true, _) => TekNativeCondition.Incomplete,
            _ => TekNativeCondition.NotInstalled
        };
        var summary = condition switch
        {
            TekNativeCondition.Official => $"Official upstream binary {officialVersion} is installed outside manager control.",
            TekNativeCondition.Modified => "Both native library paths are present. The primary library does not match a known official release.",
            TekNativeCondition.Incomplete when libraryPresent => $"The primary file matches official {officialVersion}, but the companion library is missing.",
            TekNativeCondition.Incomplete => "The primary Steam library is missing while a companion library is present.",
            TekNativeCondition.Unreadable => "One or more native library files could not be read for identity verification.",
            TekNativeCondition.NotInstalled => "The normal Steam library layout is present without the external companion file.",
            _ => "The native layout cannot be checked."
        };
        if (condition is not TekNativeCondition.NotInstalled)
            warnings.Add("This integration checks an externally managed binary. The manager never installs, repairs, updates, removes, or restores it. Verify its source, license, and server-security requirements independently.");
        if (condition == TekNativeCondition.Modified)
            warnings.Add("The installed file may be a different build or an unrelated Steam library. Its version is unknown.");
        return new(condition, true, platformOs, architecture.ToString(), libraryPresent, companionPresent,
            libraryHash, companionHash, officialVersion, summary, warnings, checkedAt);
    }

    private static string Hash(string path)
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete,
            81920, FileOptions.SequentialScan);
        return Convert.ToHexString(SHA256.HashData(stream)).ToLowerInvariant();
    }

    private static string? TryHash(string path, string label, List<string> warnings)
    {
        try { return Hash(path); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            warnings.Add($"The {label} file is present but could not be read for identity verification.");
            return null;
        }
    }

    private static void ReportTekChange(ServerProfile profile, TekNativeState? before,
        Func<Guid, TekNativeState> inspect, Action<string, int?> report)
    {
        if (before is null || before.Condition is TekNativeCondition.NotInstalled or TekNativeCondition.Unsupported)
            return;
        var after = inspect(profile.Id);
        if (after.LibrarySha256 == before.LibrarySha256 && after.CompanionPresent == before.CompanionPresent)
        {
            report("External native libraries are unchanged after SteamCMD.", null);
            return;
        }
        if (after.CompanionPresent && after.Condition is TekNativeCondition.Official or TekNativeCondition.Modified)
            report("SteamCMD changed a native library while an external companion file remains. Verify the installation before starting the server.", null);
        else
            report("SteamCMD changed or removed an externally managed native library. The manager did not restore it.", null);
    }

    public string BackupArchive(Guid id, string name)
    {
        if (!Backups(id).Any(backup => backup.Name == name))
            throw new ManagerException("The selected backup was not found.");
        return Storage.SafePath(Path.Combine(storage.Backups(id), name));
    }

    public void DeleteBackup(Guid id, string name, bool snapshot = false)
    {
        lock (gate)
        {
            var profile = Profile(id);
            EnsureIdle(id);
            if (snapshot)
            {
                RequireStopped(profile);
                if (!WorldSnapshots(id).Any(world => world.Name == name))
                    throw new ManagerException("The selected world snapshot was not found.");
                File.Delete(Storage.SafePath(Path.Combine(Saved(profile), BackupStore.SaveFolder(profile), name)));
            }
            else
                File.Delete(BackupArchive(id, name));
            Report(id, snapshot ? "Deleted world snapshot " + name : "Deleted backup archive " + name);
        }
    }

    public ConfigFile ReadConfig(Guid id, string kind)
    {
        var path = IniPath(Profile(id), kind);
        var text = File.Exists(path) ? File.ReadAllText(path) : "";
        return new(text, IniDocument.Version(text));
    }

    public ConfigFile SaveConfig(Guid id, string kind, ConfigFile file)
    {
        lock (gate)
        {
            var path = PrepareConfigSave(id, kind, file);
            var previous = File.Exists(path) ? File.ReadAllText(path) : null;
            var encoding = ExistingEncoding(path);
            List<ServerProfile>? profiles = null;
            if (kind == "GameUserSettings")
            {
                var all = LoadProfiles();
                if (UpdateSharedSettings(all, id, previous, file.Text)) profiles = all;
            }
            Storage.Write(path, file.Text, encoding);
            try
            {
                if (profiles is not null) Storage.Save(ProfilesPath, profiles);
            }
            catch
            {
                if (previous is null) File.Delete(path);
                else Storage.Write(path, previous, encoding);
                throw;
            }
            return new(file.Text, IniDocument.Version(file.Text));
        }
    }

    public void SaveConfigurationBatch(IReadOnlyList<ConfigurationChange> changes, IReadOnlyList<ProfileAutomationChange>? automation = null,
        bool workshopBackup = false, ServerProfile? templateProfile = null, bool privateTemplate = false)
    {
        automation ??= [];
        var ids = changes.Select(change => change.ProfileId).Concat(automation.Select(change => change.ProfileId))
            .Concat(templateProfile is null ? [] : new[] { templateProfile.Id }).Distinct().ToArray();
        if (ids.Length is < 1 or > 50 || changes.Count > 150 ||
            changes.Select(change => (change.ProfileId, change.Kind)).Distinct().Count() != changes.Count ||
            automation.Select(change => change.ProfileId).Distinct().Count() != automation.Count)
            throw new ManagerException("Select up to 50 different profiles and preview the settings again.");
        lock (gate)
        {
            var profiles = LoadProfiles();
            ServerProfile? previousProfile = null;
            if (templateProfile is not null)
            {
                previousProfile = Profile(templateProfile.Id);
                EnsureIdle(previousProfile.Id);
                RequireStopped(previousProfile);
                if (previousProfile.Revision != templateProfile.Revision)
                    throw new ManagerException("The profile changed. Preview the template again.");
                if (templateProfile.Directory != previousProfile.Directory || templateProfile.ExecutableOverride != previousProfile.ExecutableOverride ||
                    templateProfile.SurvivalOfTheFittest != previousProfile.SurvivalOfTheFittest ||
                    templateProfile.ListenAddress != previousProfile.ListenAddress || templateProfile.GamePort != previousProfile.GamePort ||
                    templateProfile.QueryPort != previousProfile.QueryPort || templateProfile.RconPort != previousProfile.RconPort ||
                    templateProfile.SaveDirectoryName != previousProfile.SaveDirectoryName)
                    throw new ManagerException("The template cannot change the profile's installation or network settings.");
                var updated = templateProfile with
                {
                    Revision = previousProfile.Revision + 1,
                    StartRequested = previousProfile.StartRequested
                };
                updated.Validate();
                ValidateSharedTekInformation(updated, profiles);
                var index = profiles.FindIndex(profile => profile.Id == updated.Id);
                profiles[index] = updated;
            }
            foreach (var change in automation)
            {
                var current = profiles.SingleOrDefault(profile => profile.Id == change.ProfileId) ?? throw new ManagerException("Server profile not found.");
                EnsureIdle(current.Id);
                RequireStopped(current);
                if (current.Revision != change.Revision)
                    throw new ManagerException("A destination profile changed. Preview the synchronization again.");
                var updated = current with
                {
                    AutoStart = change.AutoStart, Recover = change.Recover, RetainBackups = change.RetainBackups,
                    Priority = change.Priority, CpuAffinityMask = change.CpuAffinityMask, Revision = current.Revision + 1
                };
                updated.Validate();
                profiles[profiles.IndexOf(current)] = updated;
            }
            if (previousProfile is not null && templateProfile is not null &&
                !changes.Any(change => change.ProfileId == templateProfile.Id && change.Kind == "GameUserSettings"))
            {
                var file = ReadConfig(templateProfile.Id, "GameUserSettings");
                var text = WriteSharedSettings(templateProfile, previousProfile, file.Text);
                if (text != file.Text)
                    changes = [.. changes, new(templateProfile.Id, "GameUserSettings", file with { Text = text })];
            }
            var prepared = changes.Select(change =>
            {
                var path = PrepareConfigSave(change.ProfileId, change.Kind, change.Draft);
                return (Change: change, Path: path, change.Draft.Text, Previous: File.Exists(path) ? File.ReadAllText(path) : null,
                    Encoding: ExistingEncoding(path));
            }).ToArray();
            var profilesChanged = automation.Count > 0 || previousProfile is not null;
            foreach (var item in prepared.Where(item => item.Change.Kind == "GameUserSettings"))
                profilesChanged |= UpdateSharedSettings(profiles, item.Change.ProfileId, item.Previous, item.Text);
            if (workshopBackup)
            {
                var timestamp = DateTimeOffset.UtcNow;
                foreach (var id in ids)
                {
                    var directory = WorkshopBackupDirectory(id);
                    Directory.CreateDirectory(directory);
                    var prior = previousProfile?.Id == id ? previousProfile : null;
                    var snapshot = new WorkshopConfigBackup(timestamp, prepared.Where(item => item.Change.ProfileId == id).Select(item =>
                        new WorkshopConfigEntry(item.Change.Kind, item.Previous, IniDocument.Version(item.Text))).ToArray(),
                        prior, prior is null ? null : profiles.Single(profile => profile.Id == id).Revision, privateTemplate);
                    Storage.Save(Storage.SafePath(Path.Combine(directory, $"{timestamp:yyyyMMddHHmmssfffffff}-{Guid.NewGuid():N}.json")), snapshot);
                }
            }
            var written = 0;
            try
            {
                foreach (var item in prepared)
                {
                    Storage.Write(item.Path, item.Text, item.Encoding);
                    written++;
                }
                if (profilesChanged)
                    Storage.Save(ProfilesPath, profiles);
            }
            catch (Exception original) when (written > 0)
            {
                var errors = new List<Exception>();
                foreach (var item in prepared.Take(written).Reverse())
                {
                    try
                    {
                        if (item.Previous is null) File.Delete(item.Path);
                        else Storage.Write(item.Path, item.Previous, item.Encoding);
                    }
                    catch (Exception error) { errors.Add(error); }
                }
                if (errors.Count > 0) throw new AggregateException("Some configuration changes could not be reverted.", errors.Prepend(original));
                throw;
            }
            foreach (var id in ids)
                Report(id, workshopBackup ? "Applied a Workshop template and backed up replaced settings." : "Synchronized settings from another profile.");
        }
    }

    public void CheckTemplateTarget(Guid id, long revision)
    {
        lock (gate)
        {
            var profile = Profile(id);
            EnsureIdle(id);
            RequireStopped(profile);
            if (profile.Revision != revision)
                throw new ManagerException("The profile changed. Preview the template again.");
        }
    }

    public DateTimeOffset? LatestWorkshopBackup(Guid id)
    {
        lock (gate)
        {
            var profile = Profile(id);
            var backup = ReadLatestWorkshopBackup(id);
            return backup is not null && (backup.AppliedProfileRevision is null || backup.AppliedProfileRevision == profile.Revision) &&
                backup.Files.All(file => ReadConfig(id, file.Kind).Version == file.AppliedVersion)
                ? backup.Timestamp : null;
        }
    }

    public bool RestoreWorkshopBackup(Guid id, DateTimeOffset timestamp)
    {
        lock (gate)
        {
            var backup = ReadLatestWorkshopBackup(id);
            if (backup is null || backup.Timestamp != timestamp)
                throw new ManagerException("The Workshop backup changed. Reload the server selection.");
            var profile = Profile(id);
            if (backup.AppliedProfileRevision is { } revision && revision != profile.Revision)
                throw new ManagerException("Settings changed since this backup. Keep your newer settings or restore manually.");
            var changes = backup.Files.Select(file =>
            {
                var current = ReadConfig(id, file.Kind);
                if (current.Version != file.AppliedVersion)
                    throw new ManagerException("Settings changed since this backup. Keep your newer settings or restore manually.");
                return new ConfigurationChange(id, file.Kind, new(file.Previous ?? "", current.Version));
            }).ToArray();
            SaveConfigurationBatch(changes, templateProfile: backup.PreviousProfile is null ? null : backup.PreviousProfile with { Revision = profile.Revision });
            Report(id, "Restored settings from a Workshop backup.");
            return !backup.PrivateTemplate;
        }
    }

    private string WorkshopBackupDirectory(Guid id) =>
        Storage.SafePath(Path.Combine(storage.Data, "workshop", "config-backups", id.ToString("N")));

    private WorkshopConfigBackup? ReadLatestWorkshopBackup(Guid id)
    {
        var directory = WorkshopBackupDirectory(id);
        if (!Directory.Exists(directory)) return null;
        var path = Directory.EnumerateFiles(directory, "*.json").OrderDescending(StringComparer.Ordinal).FirstOrDefault();
        return path is null ? null : Storage.Read<WorkshopConfigBackup>(Storage.SafePath(path));
    }

    private sealed record WorkshopConfigBackup(DateTimeOffset Timestamp, WorkshopConfigEntry[] Files,
        ServerProfile? PreviousProfile = null, long? AppliedProfileRevision = null, bool PrivateTemplate = false);
    private sealed record WorkshopConfigEntry(string Kind, string? Previous, string AppliedVersion);

    private const string SessionSettings = "SessionSettings";
    private const string GameSession = "/Script/Engine.GameSession";
    private const string ServerSettings = "ServerSettings";

    private static string WriteSharedSettings(ServerProfile profile, ServerProfile? previous, string text)
    {
        Set(SessionSettings, "Port", profile.GamePort, previous?.GamePort);
        Set(SessionSettings, "QueryPort", profile.QueryPort, previous?.QueryPort);
        Set(ServerSettings, "RCONPort", profile.RconPort, previous?.RconPort);
        Set(GameSession, "MaxPlayers", profile.MaxPlayers, previous?.MaxPlayers);
        return text;

        void Set(string section, string key, int value, int? previousValue)
        {
            var current = IniDocument.Get(text, section, key);
            var next = value.ToString(CultureInfo.InvariantCulture);
            if (current != next && (current is not null || previousValue.HasValue && value != previousValue))
                text = IniDocument.Set(text, section, key, next);
        }
    }

    private static bool UpdateSharedSettings(List<ServerProfile> profiles, Guid id, string? previous, string text)
    {
        var profile = profiles.Single(item => item.Id == id);
        var updated = profile with
        {
            GamePort = Read(SessionSettings, "Port", profile.GamePort),
            QueryPort = Read(SessionSettings, "QueryPort", profile.QueryPort),
            RconPort = Read(ServerSettings, "RCONPort", profile.RconPort),
            MaxPlayers = Read(GameSession, "MaxPlayers", profile.MaxPlayers)
        };
        if (updated == profile) return false;
        updated.Validate();
        profiles[profiles.IndexOf(profile)] = updated with { Revision = profile.Revision + 1 };
        return true;

        int Read(string section, string key, int current)
        {
            var next = IniDocument.Get(text, section, key);
            if (string.IsNullOrWhiteSpace(next) || next == IniDocument.Get(previous ?? "", section, key)) return current;
            if (int.TryParse(next, NumberStyles.Integer, CultureInfo.InvariantCulture, out var value)) return value;
            throw new ManagerException($"{key} must be a whole number.");
        }
    }

    private string PrepareConfigSave(Guid id, string kind, ConfigFile file)
    {
        EnsureIdle(id);
        var profile = Profile(id);
        RequireStopped(profile);
        BackupStore.Recover(Saved(profile));
        if (file.Text is null || file.Text.Length > 2_000_000 || file.Text.Contains('\0'))
            throw new ManagerException("Configuration text is invalid or exceeds 2 million characters.");
        if (ReadConfig(id, kind).Version != file.Version)
            throw new ManagerException("The file changed on disk. Reload it before saving.");
        if (kind == "GameUserSettings")
            WorkshopInstaller.Parse(IniDocument.Get(file.Text, "ServerSettings", "ActiveMods"));
        return IniPath(profile, kind);
    }

    public async Task<string> ReadLogAsync(Guid id, CancellationToken token)
    {
        var profile = Profile(id);
        var progress = ConsoleStartup(profile);
        var native = NativeLogPath(profile);
        var log = await ServerConsoleLog.ReadAsync(ConsoleLogPath(id), native, progress?.Started, token);
        if (progress is null)
            return log;

        var sections = new List<string> { log.TrimEnd() };
        if (progress.ReadySource is { } source && !log.Contains("Full Startup:", StringComparison.Ordinal))
            sections.Add("[Manager] " + source);
        if (!profile.SurvivalOfTheFittest &&
            (OperatingSystem.IsLinux() || profile.ExtraArguments().Contains("-servergamelog", StringComparer.OrdinalIgnoreCase)))
        {
            if (progress.ConsoleEvents.TryStart())
                _ = PollConsoleEventsAsync(profile, progress);

            var gameLog = await ServerConsoleLog.ReadGameLogAsync(Path.GetDirectoryName(native)!, progress.Pid, progress.Started, token);
            if (!string.IsNullOrWhiteSpace(gameLog))
                sections.Add("[ARK game log]" + Environment.NewLine + gameLog.TrimEnd());
            sections.Add(progress.ConsoleEvents.Read(string.IsNullOrWhiteSpace(gameLog)));
        }
        return string.Join(Environment.NewLine, sections.Where(section => section.Length > 0));
    }

    private StartupProgress? ConsoleStartup(ServerProfile profile)
    {
        lock (gate)
        {
            if (startups.TryGetValue(profile.Id, out var progress))
            {
                ProbeStartup(profile, progress);
                return progress;
            }
            using var process = Locate(profile);
            try { return process is null ? null : TrackStartup(profile, process); }
            catch (InvalidOperationException) { return null; }
            catch (System.ComponentModel.Win32Exception) { return null; }
        }
    }

    private async Task PollConsoleEventsAsync(ServerProfile profile, StartupProgress progress)
    {
        DateTime? save = null;
        string? events = null;
        string? rconNotice = null;
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(3));
        try
        {
            var world = Storage.SafePath(Path.Combine(Saved(profile), BackupStore.SaveFolder(profile), BackupStore.WorldName(profile) + ".ark"));
            var writeTime = File.GetLastWriteTimeUtc(world);
            if (writeTime >= progress.Started)
                save = writeTime;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or ManagerException) { }
        try
        {
            if (ReadRconSettings(profile) is { } settings && !string.IsNullOrWhiteSpace(settings.Password))
                events = await rcon.SendAsync(LocalAddress(profile), settings.Port, settings.Password, "GetGameLog", timeout.Token);
            else
                rconNotice = "Live events over RCON require RCON to be enabled and a server administrator password to be set.";
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or SocketException or ManagerException or OperationCanceledException)
        {
            if (progress.ReadySource is not null)
                rconNotice = "Could not read live events over RCON. Check the RCON port and server administrator password.";
        }
        finally { progress.ConsoleEvents.Complete(save, events, rconNotice); }
    }

    private string NativeLogPath(ServerProfile profile) => Storage.SafePath(Path.Combine(Saved(profile), "Logs", "ShooterGame.log"));
    private string ConsoleLogPath(Guid id) => Storage.SafePath(Path.Combine(storage.Data, "server-console", id.ToString("N") + ".log"));

    public Task<string> ConsoleAsync(Guid id, string command, CancellationToken token) =>
        SendRcon(Profile(id), command, token);

    public async Task<ServerQuery?> ReadLiveQueryAsync(ServerProfile profile, CancellationToken token)
    {
        var address = LocalAddress(profile);
        var infoTask = queryClient.ReadAsync(address, profile.QueryPort, token);
        var countTask = ReadRconPlayerCountAsync(profile, address, token);
        await Task.WhenAll(infoTask, countTask);
        var info = await infoTask;
        var count = await countTask;
        if (count is null && info?.Players is null or 0)
            count = await queryClient.ReadPlayerCountAsync(address, profile.QueryPort, token);
        return count is { } players
            ? new(info?.Name ?? profile.Name, info?.Map ?? profile.Map, players, info?.Slots > 0 ? info.Slots : profile.MaxPlayers)
            : info;
    }

    private async Task<int?> ReadRconPlayerCountAsync(ServerProfile profile, IPAddress address, CancellationToken token)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
        timeout.CancelAfter(TimeSpan.FromSeconds(2));
        try
        {
            if (ReadRconSettings(profile) is not { } settings || string.IsNullOrWhiteSpace(settings.Password)) return null;
            var reply = await rcon.SendAsync(address, settings.Port, settings.Password, "ListPlayers", timeout.Token);
            return RconClient.CountPlayers(reply);
        }
        catch (Exception error) when (error is ManagerException or IOException or SocketException or UnauthorizedAccessException) { return null; }
        catch (OperationCanceledException) when (!token.IsCancellationRequested) { return null; }
    }

    public IReadOnlyList<RemoteConsoleTarget> RemoteConsoles() =>
        (options?.RemoteConsoles ?? []).Where(target => !string.IsNullOrWhiteSpace(target.Name) &&
            target.Port is >= 1 and <= 65535 && ParseRemoteAddress(target.Address) is not null)
            .GroupBy(target => target.Name, StringComparer.OrdinalIgnoreCase).Where(group => group.Count() == 1)
            .Select(group => group.Single()).ToArray();

    public Task<string> RemoteConsoleAsync(string name, string password, string command, CancellationToken token)
    {
        var target = RemoteConsoles().SingleOrDefault(target => target.Name.Equals(name, StringComparison.OrdinalIgnoreCase))
            ?? throw new ManagerException("Select a remote RCON server configured by the host.");
        return rcon.SendAsync(ParseRemoteAddress(target.Address)!, target.Port, password, command, token);
    }

    private static IPAddress? ParseRemoteAddress(string value) => IPAddress.TryParse(value, out var address) &&
        address.AddressFamily == AddressFamily.InterNetwork && !address.Equals(IPAddress.Any) && !address.Equals(IPAddress.Broadcast) &&
        address.GetAddressBytes()[0] < 224 ? address : null;

    public string SavedAccountFile(Guid id, string kind, string key)
    {
        if (key.Length is < 1 or > 128 || key.Any(character => !char.IsAsciiLetterOrDigit(character) && character is not ('-' or '_')))
            throw new ManagerException("Select a valid player or tribe save.");
        var extension = kind switch
        {
            "player" => ".arkprofile",
            "tribe" => ".arktribe",
            _ => throw new ManagerException("Select a valid player or tribe save.")
        };
        var profile = Profile(id);
        var directory = Storage.SafePath(Path.Combine(Saved(profile), BackupStore.SaveFolder(profile)));
        var file = Storage.SafePath(Path.Combine(directory, key + extension));
        if (!File.Exists(file)) throw new ManagerException("The selected player or tribe save was not found.");
        return file;
    }

    public static string Error(Exception ex) => ex switch
    {
        ManagerException => ex.Message,
        OperationCanceledException => "The operation timed out or was canceled.",
        System.Net.Sockets.SocketException => "The server connection failed.",
        JsonException => "The uploaded profile contains invalid JSON.",
        UnauthorizedAccessException => "The manager account does not have access to the files or process.",
        IOException => "A file or connection could not be read or written.",
        System.ComponentModel.Win32Exception error => $"The operating system rejected the process operation (error {error.NativeErrorCode}).",
        HttpRequestException => "The download could not be completed. Check the service connection.",
        _ => "The operation encountered an unexpected error."
    };

    private async Task Execute(ServerProfile profile, Operation operation, string? argument,
        Action<string, int?> report, CancellationToken token)
    {
        switch (operation)
        {
            case Operation.Start:
                Start(profile);
                return;
            case Operation.Stop:
            case Operation.ForceStop:
            case Operation.Restart:
                await StopAsync(profile, operation == Operation.ForceStop, token);
                if (operation == Operation.Restart)
                    Start(profile);
                else
                    SetIntent(profile.Id, false);
                return;
            case Operation.RestartIfRunning:
                using (var running = Locate(profile))
                {
                    if (running is null)
                        return;
                    await StopAsync(profile, false, token);
                    Start(profile);
                }
                return;
            case Operation.CheckUpdate:
                await CheckUpdateAsync(profile, token);
                return;
            case Operation.Install:
            case Operation.Update:
            case Operation.Validate:
                RequireStopped(profile);
                var nativeBefore = InspectTekNative(profile.Id);
                var installRoot = Root(profile);
                CheckInstalledEdition(profile, installRoot);
                await steam.RunAsync(installRoot, profile.SteamBranch, operation == Operation.Validate, report, token, profile.DedicatedAppId);
                ReportTekChange(profile, nativeBefore, InspectTekNative, report);
                return;
            case Operation.UpdateAndRestart:
            case Operation.StopAndUpdate:
            case Operation.ShutdownUpdateRestart:
            case Operation.BackupAndRestart:
                await CycleAsync(profile, operation, report, token);
                return;
            case Operation.Backup:
                RequireStopped(profile);
                BackupStore.Recover(Saved(profile));
                await backups.CreateAsync(profile, Saved(profile), report, token);
                return;
            case Operation.BackupLive:
                using (var running = Locate(profile))
                {
                    if (running is not null)
                    {
                        report("Saving the live world through RCON", null);
                        await SendRcon(profile, "SaveWorld", token);
                        await Task.Delay(storage.LiveBackupSaveDelay, token);
                    }
                    else
                        BackupStore.Recover(Saved(profile));
                    await backups.CreateAsync(profile, Saved(profile), report, token);
                }
                return;
            case Operation.Restore:
                RequireStopped(profile);
                await backups.RestoreAsync(ResolveMap(profile), Saved(profile), argument ?? "", report, token);
                return;
            case Operation.RestoreWorldArchive:
            case Operation.RestoreWorldSnapshot:
                RequireStopped(profile);
                await backups.RestoreWorldAsync(ResolveMap(profile), Saved(profile), argument ?? "",
                    operation == Operation.RestoreWorldArchive, report, token);
                return;
            case Operation.InstallMods:
                RequireStopped(profile);
                var root = Root(profile);
                if (!File.Exists(platform.ServerExecutable(root)))
                    throw new ManagerException("Install the ARK dedicated server before installing mods.");
                var ids = WorkshopItems(profile);
                await workshop.InstallAsync(root, ids, report, token, profile.GameAppId);
                return;
            case Operation.RemoveMod:
                RequireStopped(profile);
                RemoveWorkshopMod(profile, argument);
                return;
            case Operation.OpenGameFirewall:
            case Operation.RemoveGameFirewall:
                var executable = Executable(profile);
                var openPorts = operation == Operation.OpenGameFirewall;
                if (OperatingSystem.IsLinux())
                    await LinuxGameFirewall.ApplyAsync(profile, executable, storage.LinuxFirewallZone, openPorts, report, token);
                else
                    await GameFirewall.ApplyAsync(profile, executable, openPorts, token);
                return;
            case Operation.Announce:
                await SendRcon(profile, "Broadcast " + argument, token);
                return;
            default:
                throw new ManagerException("Unknown server operation.");
        }
    }

    private async Task<bool> CheckUpdateAsync(ServerProfile profile, CancellationToken token)
    {
        var installed = SteamInstaller.BuildId(Root(profile), profile.DedicatedAppId);
        var available = await steam.LatestBuildAsync(profile.SteamBranch, token, profile.DedicatedAppId);
        var branch = profile.SteamBranch.Length == 0 ? "public" : profile.SteamBranch;
        var result = installed is null ? $"No installed Steam build found. Available build for {branch}: {available}."
            : installed == available ? $"The server is up to date on {branch} (build {available})."
            : $"Update available on {branch}. Installed build: {installed}. Available build: {available}.";
        Report(profile.Id, result, buildCheck: new(profile.SteamBranch, installed, available));
        return installed != available;
    }

    private void RemoveWorkshopMod(ServerProfile profile, string? id)
    {
        if (WorkshopInstaller.Parse(id) is not [var mod] || mod != id || mod == profile.MapWorkshopId || mod == profile.TotalConversionId)
            throw new ManagerException("Select one Workshop mod. Change the profile map or total conversion before removing its files.");
        var root = Root(profile);
        var mods = Path.Combine(root, "ShooterGame", "Content", "Mods");
        var folder = Storage.SafePath(Path.Combine(mods, mod));
        var descriptor = Storage.SafePath(folder + ".mod");
        var hasFolder = Directory.Exists(folder);
        var hasDescriptor = File.Exists(descriptor);
        var config = ReadConfig(profile.Id, "GameUserSettings").Text;
        var current = WorkshopInstaller.Parse(IniDocument.Get(config, "ServerSettings", "ActiveMods"));
        var remaining = current.Where(item => item != mod).ToArray();
        var path = IniPath(profile, "GameUserSettings");
        if (!hasFolder && !hasDescriptor)
        {
            if (current.Length == remaining.Length)
                throw new ManagerException("This mod has no installed files and is not in the load order.");
            SaveLoadOrder();
            return;
        }
        var retired = Storage.SafePath(Path.Combine(root, "manager-removed-mods", mod + "-" + Guid.NewGuid().ToString("N")));
        Directory.CreateDirectory(retired);
        var movedFolder = Path.Combine(retired, mod);
        var movedDescriptor = movedFolder + ".mod";
        try
        {
            if (hasFolder) Directory.Move(folder, movedFolder);
            if (hasDescriptor) File.Move(descriptor, movedDescriptor);
            SaveLoadOrder();
        }
        catch
        {
            if (File.Exists(movedDescriptor)) File.Move(movedDescriptor, descriptor);
            if (Directory.Exists(movedFolder)) Directory.Move(movedFolder, folder);
            throw;
        }

        void SaveLoadOrder()
        {
            if (current.Length == remaining.Length) return;
            var next = IniDocument.Set(config, "ServerSettings", "ActiveMods", remaining.Length == 0 ? null : string.Join(",", remaining));
            Storage.Write(path, next, ExistingEncoding(path));
        }
    }

    private async Task CycleAsync(ServerProfile profile, Operation operation, Action<string, int?> report,
        CancellationToken token)
    {
        var shutdownUpdate = operation is Operation.StopAndUpdate or Operation.ShutdownUpdateRestart;
        var root = Root(profile);
        var updateGame = shutdownUpdate;
        string[] mods = shutdownUpdate ? WorkshopItems(profile) : [];
        if (operation == Operation.UpdateAndRestart)
        {
            updateGame = await CheckUpdateAsync(profile, token);
            mods = await OutdatedWorkshopItemsAsync(profile, report, token);
            if (!updateGame && mods.Length == 0)
                return;
        }
        using var process = Locate(profile);
        if (process is not null)
            await StopAsync(profile, false, token);
        if (process is not null || shutdownUpdate)
            SetIntent(profile.Id, false);
        var nativeBefore = updateGame ? InspectTekNative(profile.Id) : null;

        if (operation == Operation.BackupAndRestart)
        {
            try
            {
                BackupStore.Recover(Saved(profile));
                await backups.CreateAsync(profile, Saved(profile), report, token);
            }
            finally
            {
                if (process is not null && !token.IsCancellationRequested)
                    Start(profile);
            }
        }
        else
        {
            if (updateGame)
            {
                CheckInstalledEdition(profile, root);
                await steam.RunAsync(root, profile.SteamBranch, shutdownUpdate, report, token, profile.DedicatedAppId);
                ReportTekChange(profile, nativeBefore, InspectTekNative, report);
            }
            if (mods.Length > 0)
                await workshop.InstallAsync(root, mods, report, token, profile.GameAppId);
            if (operation == Operation.ShutdownUpdateRestart || operation == Operation.UpdateAndRestart && process is not null)
                Start(profile);
        }
    }

    private async Task<string[]> OutdatedWorkshopItemsAsync(ServerProfile profile, Action<string, int?> report, CancellationToken token)
    {
        var ids = WorkshopItems(profile);
        if (ids.Length == 0) return [];
        var root = Root(profile);
        var published = new Dictionary<string, DateTimeOffset>(StringComparer.Ordinal);
        if (workshopMetadata is not null)
        {
            foreach (var batch in ids.Chunk(200))
            {
                foreach (var detail in await workshopMetadata.ReadAsync(batch, token))
                {
                    if (detail.AppId == profile.GameAppId && detail.Updated is { } date)
                        published[detail.Id] = date;
                }
            }
        }
        var outdated = ids.Where(id => workshop.InstalledAt(root, id) is not { } installed ||
            published.TryGetValue(id, out var updated) && updated > installed).ToArray();
        if (outdated.Length > 0)
            report($"Workshop updates available for {outdated.Length} item(s)", null);
        return outdated;
    }

    private void Start(ServerProfile profile)
    {
        lock (gate)
            Launch(profile);
    }

    private static void CheckInstalledEdition(ServerProfile profile, string root)
    {
        var otherApp = profile.SurvivalOfTheFittest ? ServerProfile.SurvivalEvolvedServerApp : ServerProfile.SurvivalOfTheFittestServerApp;
        if (!SteamInstaller.HasApp(root, profile.DedicatedAppId) && SteamInstaller.HasApp(root, otherApp))
            throw new ManagerException("This directory belongs to the other ARK edition. Use a different installation directory.");
    }

    private void Launch(ServerProfile profile)
    {
        using var existing = Locate(profile);
        if (existing is not null)
            throw new ManagerException("This server is already running.");
        var rconPort = ReadRconSettings(profile)?.Port;
        foreach (var other in Profiles().Where(other => other.Id != profile.Id))
        {
            var ports = new[] { profile.GamePort, profile.GamePort + 1, profile.QueryPort };
            if (!ports.Intersect([other.GamePort, other.GamePort + 1, other.QueryPort]).Any() &&
                !(rconPort is not null && rconPort == ReadRconSettings(other)?.Port))
                continue;
            using var process = Locate(other);
            lock (gate)
            {
                if (process is not null || (operations.TryGetValue(other.Id, out var op) && op.Kind is Operation.Start or Operation.Restart or Operation.RestartIfRunning or Operation.UpdateAndRestart or Operation.ShutdownUpdateRestart or Operation.BackupAndRestart))
                    throw new ManagerException("A running or starting profile uses one of these ports.");
            }
        }
        var root = Root(profile);
        CheckInstalledEdition(profile, root);
        BackupStore.Recover(Saved(profile));
        _ = storage.ApproveExecutable(profile.ExecutableOverride);
        var executable = Executable(profile);
        if (!File.Exists(executable))
            throw new ManagerException("Install the dedicated server first.");
        if (profile.TekWrapperInstallPending)
            throw new ManagerException("Finish or cancel the planned TEKWrapper installation in the TEKWrapper tab before starting this server.");
        var cluster = profile.ClusterId.Length > 0 ? storage.Cluster(profile.ClusterId) : null;
        if (cluster is not null)
            Directory.CreateDirectory(cluster);
        LocalAddress(profile);
        var command = platform.GameCommand(executable, ResolveLaunchProfile(profile), cluster);
        ArkPlatform.LineBufferGameOutput(command);
        command.RedirectStandardOutput = true;
        command.RedirectStandardError = true;
        var consolePath = ConsoleLogPath(profile.Id);
        if (profile.ProceduralMapName.Length > 0)
        {
            const string section = "/Script/ShooterGame.ShooterGameMode";
            var path = IniPath(profile, "Game");
            var text = ReadConfig(profile.Id, "Game").Text;
            var configured = IniDocument.Set(text, section, "PGMapName", profile.ProceduralMapName);
            if (configured != text)
                Storage.Write(path, configured, ExistingEncoding(path));
        }
        var started = DateTime.UtcNow;
        var processStarted = Process.Start(command) ?? throw new ManagerException("The server process could not start.");
        var progress = new StartupProgress(processStarted.Id, started, true);
        startups[profile.Id] = progress;
        var capture = ServerConsoleLog.CaptureAsync(processStarted, consolePath,
            () => MarkReady(profile.Id, progress, "ARK reported Full Startup."));
        try
        {
            if (processStarted.WaitForExit(300))
                throw new ManagerException($"The dedicated server exited during startup (exit code {processStarted.ExitCode}).");
            platform.ConfigureGameProcess(processStarted, profile);
            SetIntent(profile.Id, true);
            Report(profile.Id, $"Launched process {processStarted.Id}. Check the game log for startup and readiness.");
            _ = ObserveExitAsync(profile.Id, processStarted, progress, capture);
        }
        catch
        {
            startups.TryRemove(new KeyValuePair<Guid, StartupProgress>(profile.Id, progress));
            if (!processStarted.HasExited)
                processStarted.Kill(entireProcessTree: true);
            processStarted.Dispose();
            throw;
        }
    }

    private async Task ObserveExitAsync(Guid profileId, Process process, StartupProgress progress, Task capture)
    {
        using (process)
        {
            try
            {
                await process.WaitForExitAsync();
                samples.TryRemove(process.Id, out _);
                Report(profileId, $"Process {process.Id} exited with code {process.ExitCode} (0x{process.ExitCode:X8}).");
                await capture.WaitAsync(TimeSpan.FromSeconds(2));
            }
            catch (InvalidOperationException) { }
            catch (System.ComponentModel.Win32Exception) { }
            catch (TimeoutException) { }
            finally { startups.TryRemove(new KeyValuePair<Guid, StartupProgress>(profileId, progress)); }
        }
    }

    private async Task StopAsync(ServerProfile profile, bool force, CancellationToken token)
    {
        using var process = Locate(profile);
        if (process is null)
            return;
        if (force)
        {
            process.Kill(entireProcessTree: true);
            await process.WaitForExitAsync(token);
            samples.TryRemove(process.Id, out _);
            return;
        }

        var notice = storage.ShutdownNotice;
        foreach (var remaining in new[] { notice.TotalSeconds, 60, 30, 10 }.Distinct().Where(seconds => seconds > 0 && seconds <= notice.TotalSeconds))
        {
            var until = TimeSpan.FromSeconds(remaining);
            await Task.Delay(notice - until, token);
            await SendRcon(profile, "Broadcast Server shutdown in " + (int)remaining + " seconds.", token);
            notice = until;
        }
        await Task.Delay(notice, token);
        if (!profile.SurvivalOfTheFittest)
        {
            await SendRcon(profile, "SaveWorld", token);
            await Task.Delay(storage.ShutdownSaveDelay, token);
        }
        try
        {
            await SendRcon(profile, "DoExit", token);
        }
        catch (IOException) { }
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
        timeout.CancelAfter(TimeSpan.FromSeconds(90));
        try
        {
            await process.WaitForExitAsync(timeout.Token);
            samples.TryRemove(process.Id, out _);
        }
        catch (OperationCanceledException) when (!token.IsCancellationRequested)
        {
            throw new ManagerException("ARK did not exit after the RCON shutdown request.");
        }
    }

    private (int Port, string Password)? ReadRconSettings(ServerProfile profile)
    {
        var path = IniPath(profile, "GameUserSettings");
        var text = File.Exists(path) ? File.ReadAllText(path) : "";
        if (!bool.TryParse(IniDocument.Get(text, ServerSettings, "RCONEnabled"), out var enabled) || !enabled)
            return null;
        var configured = IniDocument.Get(text, ServerSettings, "RCONPort");
        var port = int.TryParse(configured, NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed) && parsed is >= 1 and <= 65535
            ? parsed : profile.RconPort;
        return (port, IniDocument.Get(text, ServerSettings, "ServerAdminPassword")?.Trim('"') ?? "");
    }

    private async Task<string> SendRcon(ServerProfile profile, string command, CancellationToken token)
    {
        using var process = Locate(profile);
        if (process is null)
            throw new ManagerException("Start the server before connecting to RCON.");
        if (ReadRconSettings(profile) is not { } settings)
            throw new ManagerException("Enable RCON in GameUserSettings.ini before starting the server.");
        return await rcon.SendAsync(LocalAddress(profile), settings.Port, settings.Password, command, token);
    }

    public static IReadOnlyList<string> LocalAddresses() => NetworkInterface.GetAllNetworkInterfaces()
        .SelectMany(network => network.GetIPProperties().UnicastAddresses)
        .Select(unicast => unicast.Address)
        .Where(address => address.AddressFamily == AddressFamily.InterNetwork)
        .Select(address => address.ToString())
        .Append(IPAddress.Loopback.ToString()).Distinct().Order().ToArray();

    public static IPAddress LocalAddress(ServerProfile profile)
    {
        if (profile.ListenAddress.Length == 0)
            return IPAddress.Loopback;
        if (!IPAddress.TryParse(profile.ListenAddress, out var address) ||
            !LocalAddresses().Contains(address.ToString(), StringComparer.Ordinal))
            throw new ManagerException("The configured IPv4 address is not assigned to this host.");
        return address;
    }

    private string Executable(ServerProfile profile)
    {
        var root = Root(profile);
        return string.IsNullOrEmpty(profile.ExecutableOverride)
            ? platform.ServerExecutable(root)
            : Storage.ResolveExecutable(root, profile.ExecutableOverride);
    }

    private Process? Locate(ServerProfile profile)
    {
        var expected = Executable(profile);

        var candidates = Process.GetProcesses();
        Process? result = null;
        try
        {
            foreach (var process in candidates)
            {
                try
                {
                    if (string.IsNullOrEmpty(profile.ExecutableOverride) && !process.ProcessName.StartsWith("ShooterGame", StringComparison.OrdinalIgnoreCase))
                        continue;
                    var path = process.MainModule?.FileName;
                    if (path is null || !Storage.SamePath(path, expected) || process.HasExited)
                        continue;
                    result = process;
                    break;
                }
                catch (System.ComponentModel.Win32Exception) { }
                catch (InvalidOperationException) { }
            }
        }
        finally
        {
            foreach (var process in candidates)
                if (!ReferenceEquals(process, result))
                    process.Dispose();
        }
        return result;
    }

    private void RequireStopped(ServerProfile profile)
    {
        using var process = Locate(profile);
        if (process is not null)
            throw new ManagerException("Stop the server before changing its files or profile.");
    }

    private void EnsureIdle(Guid id)
    {
        if (operations.TryGetValue(id, out var operation))
            throw new ManagerException(operation.Kind + " is already in progress for this profile.");
    }

    private void SetIntent(Guid id, bool requested)
    {
        lock (gate)
        {
            var all = LoadProfiles();
            all.Single(profile => profile.Id == id).StartRequested = requested;
            Storage.Save(ProfilesPath, all);
        }
    }

    private void Report(Guid id, string message, int? progress = null, GameBuildCheck? buildCheck = null)
    {
        var list = ActivityQueue(id);
        lock (list)
        {
            var item = new Activity(DateTimeOffset.UtcNow, message, progress, buildCheck);
            list.Enqueue(item);
            while (list.Count > 200 && list.TryDequeue(out _)) { }
            try
            {
                var path = ActivityPath(id);
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                if (File.Exists(path) && new FileInfo(path).Length > 1_000_000)
                    Storage.Write(path, string.Join("\n", list.Select(entry => JsonSerializer.Serialize(entry))) + "\n");
                else
                    File.AppendAllText(path, JsonSerializer.Serialize(item) + "\n");
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }

    private string ActivityPath(Guid id) => Storage.SafePath(Path.Combine(storage.Data, "activity", id.ToString("N") + ".jsonl"));

    private ConcurrentQueue<Activity> ActivityQueue(Guid id) => activity.GetOrAdd(id, key =>
    {
        var result = new ConcurrentQueue<Activity>();
        var path = ActivityPath(key);
        if (!File.Exists(path))
            return result;
        try
        {
            foreach (var line in File.ReadLines(path).TakeLast(200))
            {
                try
                {
                    if (JsonSerializer.Deserialize<Activity>(line) is { } item)
                        result.Enqueue(item);
                }
                catch (JsonException) { }
            }
        }
        catch (IOException) { }
        return result;
    });
    private string Root(ServerProfile profile) => storage.ServerDirectory(profile.Directory);
    private string Saved(ServerProfile profile) => Storage.SafePath(Path.Combine(Root(profile), "ShooterGame", "Saved"));
    private string IniPath(ServerProfile profile, string kind)
    {
        if (kind is not ("Game" or "GameUserSettings" or "Engine"))
            throw new ManagerException("Unknown INI file.");
        return Storage.SafePath(Path.Combine(platform.ConfigDirectory(Saved(profile)), kind + ".ini"));
    }

    private static Encoding? ExistingEncoding(string path)
    {
        if (!File.Exists(path))
            return null;
        using var file = File.OpenRead(path);
        Span<byte> header = stackalloc byte[4];
        var bytes = header[..file.ReadAtLeast(header, 4, false)];
        if (bytes.StartsWith(new byte[] { 0xff, 0xfe, 0, 0 }))
            return Encoding.UTF32;
        if (bytes.StartsWith(new byte[] { 0, 0, 0xfe, 0xff }))
            return new UTF32Encoding(bigEndian: true, byteOrderMark: true);
        if (bytes.StartsWith(new byte[] { 0xff, 0xfe }))
            return Encoding.Unicode;
        if (bytes.StartsWith(new byte[] { 0xfe, 0xff }))
            return Encoding.BigEndianUnicode;
        return bytes.StartsWith(new byte[] { 0xef, 0xbb, 0xbf }) ? new UTF8Encoding(true) : null;
    }

    private sealed record ActiveOperation(Operation Kind, CancellationTokenSource Cancellation);

    private List<ServerProfile> LoadProfiles() => Storage.Read<List<ServerProfile>>(ProfilesPath) ?? [];
}

















