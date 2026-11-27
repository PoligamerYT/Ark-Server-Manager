using System.Collections.Concurrent;
using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text.Json;
using System.Text;
using ArkManager.Core;
using Activity = ArkManager.Core.Activity;

namespace ArkManager.Infrastructure;

public sealed record LaunchPreview(string Executable, IReadOnlyList<string> Arguments);
public sealed record OperationNotice(Guid ProfileId, string Profile, Operation Operation, bool Succeeded);

public sealed class ServerManager(Storage storage, IArkPlatform platform, SteamInstaller steam,
    BackupStore backups, RconClient rcon, WorkshopInstaller workshop, MetricsHistory? metrics = null)
{
    private readonly object gate = new();
    private readonly Dictionary<Guid, ActiveOperation> operations = new();
    private readonly ConcurrentDictionary<Guid, ConcurrentQueue<Activity>> activity = new();
    private readonly ConcurrentDictionary<int, (DateTimeOffset At, TimeSpan Cpu, double Percent)> samples = new();
    private string ProfilesPath => Path.Combine(storage.Data, "profiles.json");

    public IReadOnlyList<ServerProfile> Profiles()
    {
        lock (gate)
            return LoadProfiles();
    }

    public ServerProfile Profile(Guid id) =>
        Profiles().FirstOrDefault(profile => profile.Id == id) ?? throw new ManagerException("Server profile not found.");

    public ServerProfile Save(ServerProfile profile)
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
            EnsureIdle(profile.Id);
            if (old is not null)
            {
                RequireStopped(old);
                if (profile.Revision != old.Revision)
                    throw new ManagerException("This profile has changed. Reselect the profile before saving.");
                profile.Revision = old.Revision + 1;
                profile.StartRequested = old.StartRequested;
            }
            else
            {
                profile.Revision = 1;
                profile.StartRequested = false;
            }

            profile.Directory = storage.ServerDirectory(string.IsNullOrWhiteSpace(profile.Directory)
                ? storage.DefaultDirectory(profile.Id) : profile.Directory);
            profile.ExecutableOverride = storage.ApproveExecutable(profile.ExecutableOverride);
            _ = Executable(profile);
            foreach (var other in all.Where(item => item.Id != profile.Id))
            {
                if (Storage.Within(profile.Directory, other.Directory) || Storage.Within(other.Directory, profile.Directory))
                    throw new ManagerException("Each profile must have a separate installation directory.");
            }
            if (old is null)
                all.Add(profile);
            else
                all[all.IndexOf(old)] = profile;
            Storage.Save(ProfilesPath, all);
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
            LaunchOptions = LegacyArguments()
        });

        string Branch()
        {
            var name = String("BranchName", "");
            return name.Length <= 100 && name.All(character => char.IsAsciiLetterOrDigit(character) || character is '_' or '-')
                ? name : "";
        }

        string LegacyArguments()
        {
            var switches = LaunchSettings.Switches.Where(setting => setting.LegacyProperty.Length > 0 &&
                legacy.TryGetProperty(setting.LegacyProperty, out var value) && value.ValueKind == JsonValueKind.True)
                .Select(setting => setting.Argument).ToList();
            if (legacy.TryGetProperty("UseBattlEye", out var battleye) && battleye.ValueKind == JsonValueKind.False)
                switches.Add("-NoBattlEye");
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
        Operation.Backup or Operation.Restore or Operation.RestoreWorldArchive or Operation.RestoreWorldSnapshot or
        Operation.InstallMods or Operation.CheckUpdate;

    public LaunchPreview Preview(Guid id)
    {
        var profile = Profile(id);
        var executable = Executable(profile);
        var cluster = profile.ClusterId.Length > 0 ? storage.Cluster(profile.ClusterId) : null;
        var command = platform.GameCommand(executable, ResolveMap(profile), cluster);
        return new(command.FileName, command.ArgumentList.ToArray());
    }

    public ServerStatus Status(Guid id)
    {
        lock (gate)
        {
            var profile = Profile(id);
            using var process = Locate(profile);
            var state = operations.TryGetValue(id, out var operation) ? operation.Kind.ToString() :
                process is not null ? "Running" :
                File.Exists(Executable(profile)) ? "Stopped" : "Not installed";
            if (process is null)
                return new(state);
            try
            {
                var now = DateTimeOffset.UtcNow;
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
    }

    public Installation Inspect(Guid id)
    {
        var profile = Profile(id);
        var root = Root(profile);
        var ids = WorkshopItems(profile);
        return new(File.Exists(platform.ServerExecutable(root)), SteamInstaller.BuildId(root),
            ids.Select(mod => new ModStatus(mod, workshop.Installed(root, mod))).ToArray());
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

    public string BackupArchive(Guid id, string name)
    {
        if (!Backups(id).Any(backup => backup.Name == name))
            throw new ManagerException("The selected backup was not found.");
        return Storage.SafePath(Path.Combine(storage.Backups(id), name));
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
            var path = IniPath(profile, kind);
            Storage.Write(path, file.Text, ExistingEncoding(path));
            return new(file.Text, IniDocument.Version(file.Text));
        }
    }

    public async Task<string> ReadLogAsync(Guid id, CancellationToken token)
    {
        var file = Storage.SafePath(Path.Combine(Saved(Profile(id)), "Logs", "ShooterGame.log"));
        if (!File.Exists(file))
            return "";
        await using var stream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        stream.Seek(Math.Max(0, stream.Length - 48_000), SeekOrigin.Begin);
        var truncated = stream.Position != 0;
        using var reader = new StreamReader(stream);
        if (truncated)
            await reader.ReadLineAsync(token);
        var buffer = new char[48_000];
        var read = await reader.ReadBlockAsync(buffer.AsMemory(), token);
        var output = new string(buffer, 0, read);
        return string.Join("\n", output.Split('\n').Select(line =>
            line.Contains("Password=", StringComparison.OrdinalIgnoreCase)
                ? "[Log line omitted because it contains a password.]"
                : line));
    }

    public Task<string> ConsoleAsync(Guid id, string command, CancellationToken token) =>
        SendRcon(Profile(id), command, token);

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
                if (operation != Operation.Restart)
                    SetIntent(profile.Id, false);
                await StopAsync(profile, operation == Operation.ForceStop, token);
                if (operation == Operation.Restart)
                    Start(profile);
                return;
            case Operation.CheckUpdate:
                await CheckUpdateAsync(profile, report, token);
                return;
            case Operation.Install:
            case Operation.Update:
            case Operation.Validate:
                RequireStopped(profile);
                await steam.RunAsync(Root(profile), profile.SteamBranch, operation == Operation.Validate, report, token);
                return;
            case Operation.UpdateAndRestart:
            case Operation.BackupAndRestart:
                await CycleAsync(profile, operation, report, token);
                return;
            case Operation.Backup:
                RequireStopped(profile);
                BackupStore.Recover(Saved(profile));
                await backups.CreateAsync(profile, Saved(profile), report, token);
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
                await workshop.InstallAsync(root, ids, report, token);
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

    private async Task<bool> CheckUpdateAsync(ServerProfile profile, Action<string, int?> report, CancellationToken token)
    {
        var installed = SteamInstaller.BuildId(Root(profile));
        var available = await steam.LatestBuildAsync(profile.SteamBranch, token);
        if (installed == available)
        {
            report("Dedicated server is on build " + available, null);
            return false;
        }
        report("Available Steam build " + available + (installed is null ? "" : " · installed " + installed), null);
        return true;
    }

    private async Task CycleAsync(ServerProfile profile, Operation operation, Action<string, int?> report,
        CancellationToken token)
    {
        if (operation == Operation.UpdateAndRestart && !await CheckUpdateAsync(profile, report, token))
            return;
        using var process = Locate(profile);
        if (process is not null)
        {
            SetIntent(profile.Id, false);
            await StopAsync(profile, false, token);
        }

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
            await steam.RunAsync(Root(profile), profile.SteamBranch, false, report, token);
            if (process is not null)
                Start(profile);
        }
    }

    private void Start(ServerProfile profile)
    {
        lock (gate)
            Launch(profile);
    }

    private void Launch(ServerProfile profile)
    {
        using var existing = Locate(profile);
        if (existing is not null)
            throw new ManagerException("This server is already running.");
        var profileUsesRcon = RconEnabled(profile.Id);
        foreach (var other in Profiles().Where(other => other.Id != profile.Id))
        {
            var ports = new[] { profile.GamePort, profile.GamePort + 1, profile.QueryPort };
            if (!ports.Intersect([other.GamePort, other.GamePort + 1, other.QueryPort]).Any() &&
                !(profileUsesRcon && profile.RconPort == other.RconPort && RconEnabled(other.Id)))
                continue;
            using var process = Locate(other);
            lock (gate)
            {
                if (process is not null || (operations.TryGetValue(other.Id, out var op) && op.Kind is Operation.Start or Operation.Restart or Operation.UpdateAndRestart or Operation.BackupAndRestart))
                    throw new ManagerException("A running or starting profile uses one of these ports.");
            }
        }
        var root = Root(profile);
        BackupStore.Recover(Saved(profile));
        _ = storage.ApproveExecutable(profile.ExecutableOverride);
        var executable = Executable(profile);
        if (!File.Exists(executable))
            throw new ManagerException("Install the dedicated server first.");
        var cluster = profile.ClusterId.Length > 0 ? storage.Cluster(profile.ClusterId) : null;
        if (cluster is not null)
            Directory.CreateDirectory(cluster);
        LocalAddress(profile);
        var command = platform.GameCommand(executable, ResolveMap(profile), cluster);
        if (profile.ProceduralMapName.Length > 0)
        {
            const string section = "/Script/ShooterGame.ShooterGameMode";
            var path = IniPath(profile, "Game");
            var text = ReadConfig(profile.Id, "Game").Text;
            var configured = IniDocument.Set(text, section, "PGMapName", profile.ProceduralMapName);
            if (configured != text)
                Storage.Write(path, configured, ExistingEncoding(path));
        }
        var processStarted = Process.Start(command) ?? throw new ManagerException("The server process could not start.");
        try
        {
            if (processStarted.WaitForExit(300))
                throw new ManagerException($"The dedicated server exited during startup (exit code {processStarted.ExitCode}).");
            platform.ConfigureGameProcess(processStarted, profile);
            SetIntent(profile.Id, true);
            Report(profile.Id, $"Launched process {processStarted.Id}. Check the game log for startup and readiness.");
            _ = ObserveExitAsync(profile.Id, processStarted);
        }
        catch
        {
            if (!processStarted.HasExited)
                processStarted.Kill(entireProcessTree: true);
            processStarted.Dispose();
            throw;
        }
    }

    private async Task ObserveExitAsync(Guid profileId, Process process)
    {
        using (process)
        {
            try
            {
                await process.WaitForExitAsync();
                samples.TryRemove(process.Id, out _);
                Report(profileId, $"Process {process.Id} exited with code {process.ExitCode} (0x{process.ExitCode:X8}).");
            }
            catch (InvalidOperationException) { }
            catch (System.ComponentModel.Win32Exception) { }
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

        await SendRcon(profile, "SaveWorld", token);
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

    private bool RconEnabled(Guid id) =>
        bool.TryParse(IniDocument.Get(ReadConfig(id, "GameUserSettings").Text, "ServerSettings", "RCONEnabled"), out var enabled) && enabled;

    private async Task<string> SendRcon(ServerProfile profile, string command, CancellationToken token)
    {
        using var process = Locate(profile);
        if (process is null)
            throw new ManagerException("Start the server before connecting to RCON.");
        var text = ReadConfig(profile.Id, "GameUserSettings").Text;
        if (!bool.TryParse(IniDocument.Get(text, "ServerSettings", "RCONEnabled"), out var enabled) || !enabled)
            throw new ManagerException("Enable RCON in GameUserSettings.ini before starting the server.");
        var configPort = IniDocument.Get(text, "ServerSettings", "RCONPort");
        if (!int.TryParse(configPort, NumberStyles.None, CultureInfo.InvariantCulture, out var port) || port != profile.RconPort)
            throw new ManagerException("Set the same RCON port in Administration and GameUserSettings.ini.");
        var password = IniDocument.Get(text, "ServerSettings", "ServerAdminPassword")?.Trim('"') ?? "";
        return await rcon.SendAsync(LocalAddress(profile), port, password, command, token);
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

    private void Report(Guid id, string message, int? progress = null)
    {
        var list = ActivityQueue(id);
        lock (list)
        {
            var item = new Activity(DateTimeOffset.UtcNow, message, progress);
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

















