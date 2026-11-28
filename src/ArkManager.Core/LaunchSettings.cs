using System.Globalization;

namespace ArkManager.Core;

public sealed record LaunchSwitch(string Group, string Label, string LegacyProperty, string Argument);

public sealed record TravelSetting(string Name, string Label, string Type);

public static class LaunchSettings
{
    public const string DisableBattlEye = "-NoBattlEye";
    public static IReadOnlyList<TravelSetting> Travel { get; } =
    [
        new("ServerAutoForceRespawnWildDinosInterval", "Wild creature respawn interval in seconds", "integer"),
        new("AllowCrateSpawnsOnTopOfStructures", "Allow supply crates on structures", "boolean"),
        new("ClampItemStats", "Clamp item stats", "boolean"),
        new("EvoEventInterval", "SOTF evolution event interval", "nonnegative decimal"),
        new("RingStartTime", "SOTF ring start time", "nonnegative decimal"),
        new("EventColorsChanceOverride", "Event color chance", "decimal"),
        new("NewYear1UTC", "First New Year event UNIX time", "integer"),
        new("NewYear2UTC", "Second New Year event UNIX time", "integer")
    ];

    public static IReadOnlyList<KeyValuePair<string, string>> ParseTravel(string? value)
    {
        if (value is null || value.Length > 4096)
            throw new ManagerException("Enter one supported map option per line.");
        var options = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var line in value.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var (name, candidate) = SplitTravel(line);
            var setting = Travel.FirstOrDefault(item => item.Name.Equals(name, StringComparison.OrdinalIgnoreCase));
            if (setting is null || Normalize(setting, candidate) is not { } normalized || !options.TryAdd(setting.Name, normalized))
                throw new ManagerException($"Enter one valid value for the supported map option {name}.");
        }
        return options.ToArray();
    }

    public static (string Name, string Value) SplitTravel(string line)
    {
        var pieces = line.TrimStart('?').Split('=', 2, StringSplitOptions.TrimEntries);
        return (pieces[0], pieces.Length == 2 ? pieces[1] : "");
    }

    public static string? Normalize(TravelSetting setting, string value) => setting.Type switch
    {
        "boolean" when bool.TryParse(value, out var boolean) => boolean.ToString(),
        "integer" when long.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var whole) =>
            whole.ToString(CultureInfo.InvariantCulture),
        "decimal" when decimal.TryParse(value, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var fraction)
            && fraction is >= 0 and <= 1 => fraction.ToString(CultureInfo.InvariantCulture),
        "nonnegative decimal" when decimal.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out var number)
            && number >= 0 => number.ToString(CultureInfo.InvariantCulture),
        _ => null
    };

    public static IReadOnlyList<LaunchSwitch> Switches { get; } =
    [
        new("Administration", "Enable the exclusive join list", "EnableExclusiveJoin", "-exclusivejoin"),
        new("Administration", "Disable BattlEye", "", DisableBattlEye),
        new("Administration", "Disable Valve Anti-Cheat", "DisableValveAntiCheatSystem", "-insecure"),
        new("Administration", "Allow Epic and Steam crossplay", "Crossplay", "-crossplay"),
        new("Administration", "Allow Epic players only", "EpicOnly", "-epiconly"),
        new("Administration", "Enable admin command logging", "EnableServerAdminLogs", "-servergamelog"),
        new("Administration", "Include tribe logs in admin logs", "ServerAdminLogsIncludeTribeLogs", "-servergamelogincludetribelogs"),
        new("Administration", "Send tribe logs to RCON", "ServerRCONOutputTribeLogs", "-ServerRCONOutputTribeLogs"),
        new("Administration", "Notify players about admin commands", "NotifyAdminCommandsInChat", "-NotifyAdminCommandsInChat"),
        new("Administration", "Use Vivox voice chat", "UseVivox", "-UseVivox"),
        new("Rules", "Allow cave flyers", "EnableAllowCaveFlyers", "-ForceAllowCaveFlyers"),
        new("Rules", "Destroy old structures automatically", "EnableAutoDestroyStructures", "-AutoDestroyStructures"),
        new("Rules", "Disable railguns in PvP", "DisableRailgunPVP", "-DisableRailgunPVP"),
        new("Rules", "Apply secure item and creature spawn rules", "UseSecureSpawnRules", "-UseSecureSpawnRules"),
        new("Rules", "Check for duplicated items", "UseItemDupeCheck", "-UseItemDupeCheck"),
        new("Rules", "Respawn wild creatures on startup", "ForceRespawnDinos", "-forcerespawndinos"),
        new("Rules", "Disable creatures", "NoDinos", "-NoDinos"),
        new("Rules", "Disable under-mesh checks", "NoUnderMeshChecking", "-noundermeshchecking"),
        new("Rules", "Disable under-mesh deaths", "NoUnderMeshKilling", "-noundermeshkilling"),
        new("Cluster and Performance", "Back up transferred player data", "BackupTransferPlayerDatas", "-BackupTransferPlayerDatas"),
        new("Cluster and Performance", "Disable custom tribute inventory folders", "DisableCustomFoldersInTributeInventories", "-DisableCustomFoldersInTributeInventories"),
        new("Cluster and Performance", "Enable structure stasis grid", "UseStructureStasisGrid", "-UseStructureStasisGrid"),
        new("Cluster and Performance", "Optimize memory for structures", "StructureMemoryOptimizations", "-structurememopts"),
        new("Cluster and Performance", "Keep controllers in stasis", "StasisKeepControllers", "-StasisKeepControllers"),
        new("Cluster and Performance", "Use low-memory mode", "ForceLowMemory", "-lowmemory"),
        new("Cluster and Performance", "Disable client move combining", "DisablePlayerMovePhysicsOptimization", "-nocombineclientmoves"),
        new("Cluster and Performance", "Use the newer world save format", "NewSaveFormat", "-newsaveformat"),
        new("Cluster and Performance", "Disable transfer source filtering", "NoTransferFromFiltering", "-NoTransferFromFiltering"),
        new("Cluster and Performance", "Force DirectX 10", "ForceDirectX10", "-d3d10"),
        new("Cluster and Performance", "Use shader model 4", "ForceShaderModel4", "-sm4"),
        new("Cluster and Performance", "Disable sky effects", "ForceNoManSky", "-nomansky"),
        new("Cluster and Performance", "Disable memory bias", "UseNoMemoryBias", "-nomemorybias"),
        new("Cluster and Performance", "Disable hang detection", "UseNoHangDetection", "-NoHangDetection"),
        new("Administration", "Enable web alarms", "EnableWebAlarm", "-webalarm"),
        new("Administration", "Disable anti-speed-hack checks", "DisableAntiSpeedHackDetection", "-noantispeedhack"),
        new("Administration", "Allow Ansel", "ServerAllowAnsel", "-ServerAllowAnsel"),
        new("Administration", "Secure ARK payloads", "SecureSendArKPayload", "-SecureSendArKPayload"),
        new("Administration", "Enable the in-game store", "UseStore", "-usestore"),
        new("SOTF", "Write game reports", "SOTF_OutputGameReport", "-OutputGameReport"),
        new("SOTF", "Log gameplay", "SOTF_GamePlayLogging", "-gameplaylogging"),
        new("SOTF", "Disable death spectator mode", "SOTF_DisableDeathSPectator", "-DisableDeathSpectator"),
        new("SOTF", "Only admins may rejoin as spectators", "SOTF_OnlyAdminRejoinAsSpectator", "-OnlyAdminRejoinAsSpectator"),
        new("SOTF", "Disable events", "SOTF_NoEvents", "-noevents"),
        new("SOTF", "Disable bosses", "SOTF_NoBosses", "-nobosses"),
        new("SOTF", "Enable both bosses", "SOTF_BothBosses", "-bothbosses")
    ];
}

