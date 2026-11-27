namespace ArkManager.Core;

public sealed record LaunchSwitch(string Group, string Label, string LegacyProperty, string Argument);

public static class LaunchSettings
{
    public static IReadOnlyList<LaunchSwitch> Switches { get; } =
    [
        new("Administration", "Enable the exclusive join list", "EnableExclusiveJoin", "-exclusivejoin"),
        new("Administration", "Disable BattlEye", "", "-NoBattlEye"),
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
        new("Cluster and Performance", "Use the newer world save format", "NewSaveFormat", "-newsaveformat")
    ];
}

