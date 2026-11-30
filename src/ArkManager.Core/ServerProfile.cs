using System.Text.RegularExpressions;
using System.Net;
using System.Net.Sockets;
using System.Text.Json.Serialization;

namespace ArkManager.Core;

public sealed record ServerProfile
{
    public Guid Id { get; init; } = Guid.NewGuid();
    public string Name { get; set; } = "New server";
    public string Directory { get; set; } = "";
    public string ExecutableOverride { get; set; } = "";
    public string Map { get; set; } = "TheIsland";
    public string MapWorkshopId { get; set; } = "";
    public string TotalConversionId { get; set; } = "";
    public string ProceduralMapName { get; set; } = "";
    public int GamePort { get; set; } = 7777;
    public string ListenAddress { get; set; } = "";
    public int QueryPort { get; set; } = 27015;
    public int RconPort { get; set; } = 32330;
    public int MaxPlayers { get; set; } = 70;
    public string ClusterId { get; set; } = "";
    public string SaveDirectoryName { get; set; } = "";
    public string LaunchOptions { get; set; } = "";
    public string TravelOptions { get; set; } = "";
    public int? ImprintLimit { get; set; }
    public string SteamBranch { get; set; } = "";
    public const string PreAquaticaBranch = "preaquatica";
    public bool SurvivalOfTheFittest { get; set; }
    public TekMetadataOptions? TekInformation { get; set; }
    public bool TekWrapperInstallPending { get; set; }
    public const int SurvivalEvolvedApp = 346110;
    public const int SurvivalEvolvedServerApp = 376030;
    public const int SurvivalOfTheFittestApp = 407530;
    public const int SurvivalOfTheFittestServerApp = 445400;
    [JsonIgnore] public int GameAppId => SurvivalOfTheFittest ? SurvivalOfTheFittestApp : SurvivalEvolvedApp;
    [JsonIgnore] public int DedicatedAppId => SurvivalOfTheFittest ? SurvivalOfTheFittestServerApp : SurvivalEvolvedServerApp;
    public bool AutoStart { get; set; }
    public bool Recover { get; set; }
    public ServerPriority Priority { get; set; }
    public string CpuAffinityMask { get; set; } = "";
    public int RetainBackups { get; set; } = 10;
    public bool StartRequested { get; set; }
    public long Revision { get; set; }

    public void Validate()
    {
        if (string.IsNullOrWhiteSpace(Name) || Name.Length > 100 || Name.Any(char.IsControl))
            throw new ManagerException("Use a profile name between 1 and 100 characters.");
        if (Id == Guid.Empty)
            throw new ManagerException("The profile identifier is invalid.");
        if (!IsIdentifier(Map) || !IsOptionalIdentifier(ClusterId) || !IsOptionalIdentifier(SaveDirectoryName) ||
            !IsOptionalIdentifier(SteamBranch) || !IsOptionalIdentifier(ProceduralMapName))
            throw new ManagerException("Map, cluster, save and branch names accept letters, digits, underscores and hyphens.");
        if (SurvivalOfTheFittest && SteamBranch.Equals(PreAquaticaBranch, StringComparison.OrdinalIgnoreCase))
            throw new ManagerException("PreAquatica is available for ARK: Survival Evolved only.");
        if (!IsWorkshopId(MapWorkshopId) || !IsWorkshopId(TotalConversionId))
            throw new ManagerException("Workshop map and total conversion IDs must be positive integers.");
        if (ProceduralMapName.Length > 0 && MapWorkshopId.Length > 0)
            throw new ManagerException("A procedural world cannot also use a Workshop map.");
        if (ListenAddress != "" && (!IPAddress.TryParse(ListenAddress, out var address) ||
            address.AddressFamily != AddressFamily.InterNetwork || address.Equals(IPAddress.Any)))
            throw new ManagerException("Enter a local IPv4 address or leave the interface blank.");
        if (GamePort is < 1 or > 65534 || QueryPort is < 1 or > 65535 || RconPort is < 1 or > 65535 ||
            QueryPort == GamePort || QueryPort == GamePort + 1)
            throw new ManagerException("Choose valid ports. The query port must differ from the game port and its adjacent port.");
        if (MaxPlayers is < 1 or > 1000 || RetainBackups is < 1 or > 365)
            throw new ManagerException("Player capacity must be 1–1000 and backup retention must be 1–365.");
        if (ImprintLimit is < 0 or > 101)
            throw new ManagerException("Enter an imprint limit between 0 and 101 percent or leave it blank.");
        if (!Enum.IsDefined(Priority) || CpuAffinityMask is null || CpuAffinityMask.Length > 16 ||
            (CpuAffinityMask.Length > 0 && (!ulong.TryParse(CpuAffinityMask, System.Globalization.NumberStyles.AllowHexSpecifier,
                System.Globalization.CultureInfo.InvariantCulture, out var mask) || mask == 0)))
            throw new ManagerException("Select a valid process priority and enter a nonzero hexadecimal CPU mask or leave it blank.");
        _ = LaunchSettings.ParseTravel(TravelOptions);
        if (TekInformation is { } information)
        {
            if (information.InformationUrl is { Length: > 0 } url) TekMetadata.RequireUrl(url);
            _ = TekMetadata.Parse(information.Json);
            if (information.SharedProfileId is { } source && (source == Id || ClusterId.Length == 0))
                throw new ManagerException("Select a different information profile in the same cluster.");
            if (information.Enabled && SurvivalOfTheFittest)
                throw new ManagerException("TEK Launcher information applies to Survival Evolved profiles.");
        }
        if (LaunchOptions is null || LaunchOptions.Length > 4096 ||
            ExtraArguments().Any(arg => !Regex.IsMatch(arg, @"^-[a-zA-Z0-9]+(?:=[a-zA-Z0-9_.:,\-]+)?$") ||
                Reserved.Contains(arg.Split('=')[0]) ||
                (TotalConversionId.Length > 0 && arg.StartsWith("-TotalConversionMod=", StringComparison.OrdinalIgnoreCase)) ||
                (ImprintLimit.HasValue && arg.Split('=')[0].Equals("-imprintlimit", StringComparison.OrdinalIgnoreCase))))
            throw new ManagerException("Enter one supported server flag per line. Use the profile fields for ports, clusters and save paths.");
    }

    private static readonly HashSet<string> Reserved = new(StringComparer.OrdinalIgnoreCase)
    {
        "-server", "-game", "-nosteamclient", "-log", "-forcelogflush", "-port", "-multihome", "-queryport", "-rconport", "-clusterid", "-clusterdirOverride",
        "-altsavedirectoryname", "-ini", "-gameini", "-gameusersettingsini", "-savedir", "-userdir",
        "-abslog", "-exec", "-execcmds", "-basedir", "-steamcmd", "-automanagedmods", "-twinfofileurl"
    };

    public IEnumerable<string> ExtraArguments() =>
        LaunchOptions.Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);

    private static bool IsOptionalIdentifier(string value) => value == "" || IsIdentifier(value);
    private static bool IsWorkshopId(string value) => value == "" ||
        (ulong.TryParse(value, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var id)
            && id > 0 && id.ToString(System.Globalization.CultureInfo.InvariantCulture) == value);
    private static bool IsIdentifier(string value) =>
        value is { Length: > 0 and <= 100 } && Regex.IsMatch(value, @"^[a-zA-Z0-9_-]+$");
}

public sealed class ManagerException(string message) : Exception(message);

public enum ServerPriority { Default, Idle, BelowNormal, Normal, AboveNormal, High }

public enum Operation
{
    Install, Update, Validate, Start, Stop, Restart, ForceStop, Backup, Restore, InstallMods, Announce, UpdateAndRestart, BackupAndRestart, CheckUpdate,
    RestoreWorldArchive, RestoreWorldSnapshot, OpenGameFirewall, RemoveGameFirewall, RestartIfRunning, StopAndUpdate, ShutdownUpdateRestart, BackupLive,
    RemoveMod
}

public sealed record ServerStatus(string State, int? Pid = null, long? MemoryBytes = null, double? Cpu = null);
public sealed record GameBuildCheck(string Branch, string? Installed, string Available);
public sealed record Activity(DateTimeOffset At, string Message, int? Progress = null, GameBuildCheck? BuildCheck = null);
public sealed record BackupInfo(string Name, DateTimeOffset Created, long Bytes);
public sealed record WorldSnapshot(string Name, DateTimeOffset Updated, long Bytes);
public sealed record Schedule(Guid Id, Guid ProfileId, Operation Operation, int IntervalMinutes, DateTimeOffset NextRun,
    string? Message = null, DateTimeOffset? LastRun = null, string? Result = null, ScheduleRun[]? History = null,
    DayOfWeek[]? Weekdays = null, TimeOnly? LocalTime = null, string? TimeZoneId = null,
    bool IsPaused = false, DateTimeOffset? RunRequestedAt = null);
public sealed record ScheduleRun(DateTimeOffset At, string Result);
public sealed record ModStatus(string Id, bool Installed);
public sealed record Installation(bool ExecutablePresent, string? BuildId, IReadOnlyList<ModStatus> Mods);
public sealed record ConfigFile(string Text, string Version);
public sealed record ConfigurationChange(Guid ProfileId, string Kind, ConfigFile Draft);
public sealed record ProfileAutomationChange(Guid ProfileId, long Revision, bool AutoStart, bool Recover,
    int RetainBackups, ServerPriority Priority, string CpuAffinityMask);
public sealed record InstalledWorkshopFile(string Id, bool Active, bool Required, bool HasContent, bool HasDescriptor);
public sealed record RemoteConsoleTarget(string Name, string Address, int Port = 32330);

public enum TekNativeCondition
{
    Unsupported,
    NotInstalled,
    Incomplete,
    Official,
    Modified,
    Unreadable
}

public sealed record TekNativeState(TekNativeCondition Condition, bool Supported, string Platform,
    string Architecture, bool LibraryPresent, bool CompanionPresent, string? LibrarySha256,
    string? CompanionSha256, string? OfficialVersion, string Summary, IReadOnlyList<string> Warnings,
    DateTimeOffset CheckedAt);

public sealed record TekWrapperManagedState(string Version, string Sha256, string OriginalBackupId,
    string? PreviousBackupId, DateTimeOffset ChangedAt, string? LastOperation = null, string? LastError = null);

public sealed record TekWrapperBackupManifest(string Id, string Reason, DateTimeOffset At,
    string? ManagedVersion, bool PrimaryExisted, string? PrimarySha256,
    bool CompanionExisted, string? CompanionSha256);

public sealed record TekWrapperManagementStatus(TekWrapperManagedState? Managed, int BackupCount,
    string? PendingRecovery = null);

public sealed class ManagerOptions
{
    public RemoteConsoleTarget[] RemoteConsoles { get; set; } = [];
    public int LegacyBackupMinutes { get; set; } = 60;
    public int LegacyUpdateMinutes { get; set; } = 60;
    public int LiveBackupSaveDelaySeconds { get; set; } = 60;
    public int ShutdownNoticeSeconds { get; set; }
    public int ShutdownSaveDelaySeconds { get; set; }
    public int ScheduledRestartGraceMinutes { get; set; }
    public string DataPath { get; set; } = "data";
    public string[] ServerRoots { get; set; } = [];
    public string[] AllowedServerExecutables { get; set; } = [];
    public string? SteamCmd { get; set; }
    public string? BackupPath { get; set; }
    public string? ClusterPath { get; set; }
    public string? GameDataPath { get; set; }
    public string? LegacyLocalizationPath { get; set; }
    public string DefaultCulture { get; set; } = "en";
    public string? ReleaseManifestUrl { get; set; }
    public string? PublicTekInformationBaseUrl { get; set; }
    public string? DiscordWebhookUrl { get; set; }
    public DiscordBotOptions DiscordBot { get; set; } = new();
    public SmtpOptions Smtp { get; set; } = new();
    public ManagerPluginOptions[] Plugins { get; set; } = [];
    public string? PublicGameAddress { get; set; }
    public string? LinuxFirewallZone { get; set; }
    public bool AllowLocalNetwork { get; set; } = true;
    public bool AllowRemote { get; set; }
}

public sealed class ManagerPluginOptions
{
    public string Code { get; set; } = "";
    public string? Name { get; set; }
    public bool Enabled { get; set; } = true;
    public string? Endpoint { get; set; }
    public bool LegacyAlertSpool { get; set; }
    public string? Token { get; set; }
    public string[] Events { get; set; } = [];
}

public sealed class DiscordBotOptions
{
    public string? Token { get; set; }
    public ulong GuildId { get; set; }
    public ulong[] OperatorIds { get; set; } = [];
    public string[] AllowedOperations { get; set; } = [];
}

public sealed class SmtpOptions
{
    public string? Host { get; set; }
    public int Port { get; set; } = 587;
    public bool ImplicitTls { get; set; }
    public string? From { get; set; }
    public string? To { get; set; }
    public string? Username { get; set; }
    public string? Password { get; set; }
}








