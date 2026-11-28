# Settings inventory

Bindings recovered from ServerProfile and Config in ASM 1.1.447.1. Defaults are the legacy metadata expressions. The web catalog includes direct numeric ranges and supported field dependencies recovered from the legacy controls. Recovered converter-dependent ranges are recorded in native INI units. Custom serializers and derived defaults still require individual review.

The optional idle timeout and tribute limits accept an empty value to omit the corresponding INI key. The eight item-stat caps are written as `ItemStatClamps[0]` through `ItemStatClamps[7]` in `Game.ini`. A saved cap enables `ClampItemStats` at launch unless the profile sets an explicit map URL value. The imprint limit is a profile-level launch setting, serialized as `-imprintlimit` when enabled.

| Legacy property | Type | Default expression | Category | File | Section | Key | Serialization options |
| --- | --- | --- | --- | --- | --- | --- | --- |
| ServerName | string | Config.Default.DefaultServerName | Administration | GameUserSettings.ini | SessionSettings | SessionName |  |
| ServerPassword | string | string.Empty | Administration | GameUserSettings.ini | ServerSettings | ServerPassword |  |
| AdminPassword | string | string.Empty | Administration | GameUserSettings.ini | ServerSettings | ServerAdminPassword |  |
| SpectatorPassword | string | string.Empty | Administration | GameUserSettings.ini | ServerSettings | SpectatorPassword |  |
| ServerPort | int | 7777 | Administration | GameUserSettings.ini | SessionSettings | Port |  |
| QueryPort | int | 27015 | Administration | GameUserSettings.ini | SessionSettings | QueryPort |  |
| ServerIP | string | string.Empty | Administration | GameUserSettings.ini | SessionSettings | MultiHome |  |
| ServerIP | string | string.Empty | Administration | GameUserSettings.ini | MultiHome | MultiHome | WriteBoolValueIfNonEmpty = true |
| BanListURL | string | "http://arkdedicated.com/banlist.txt" | Administration | GameUserSettings.ini | ServerSettings | BanListURL | ConditionedOn = "EnableBanListURL", QuotedString = QuotedStringType.True |
| CustomDynamicConfigUrl | string | "" | Administration | GameUserSettings.ini | ServerSettings | CustomDynamicConfigUrl | ConditionedOn = "EnableCustomDynamicConfigUrl", QuotedString = QuotedStringType.True |
| CustomLiveTuningUrl | string | "" | Administration | GameUserSettings.ini | ServerSettings | CustomLiveTuningUrl | ConditionedOn = "EnableCustomLiveTuningUrl", QuotedString = QuotedStringType.True |
| MaxPlayers | int | 70 | Administration | GameUserSettings.ini | /Script/Engine.GameSession | MaxPlayers |  |
| RCONEnabled | bool | false | Administration | GameUserSettings.ini | ServerSettings | RCONEnabled |  |
| RCONPort | int | 32330 | Administration | GameUserSettings.ini | ServerSettings | RCONPort |  |
| RCONServerGameLogBuffer | int | 600 | Administration | GameUserSettings.ini | ServerSettings | RCONServerGameLogBuffer |  |
| AdminLogging | bool | false | Administration | GameUserSettings.ini | ServerSettings | AdminLogging |  |
| ServerModIds | string | string.Empty | Administration | GameUserSettings.ini | ServerSettings | ActiveMods |  |
| ExtinctionEventTimeInterval | int | 2592000 | Administration | GameUserSettings.ini | ServerSettings | ExtinctionEventTimeInterval | ConditionedOn = "EnableExtinctionEvent" |
| ExtinctionEventUTC | int | 0 | Administration | Game.ini | /Script/ShooterGame.ShooterGameMode | NextExtinctionEventUTC | ClearWhenOff = "EnableExtinctionEvent" |
| AutoSavePeriodMinutes | float | 15f | Administration | GameUserSettings.ini | ServerSettings | AutoSavePeriodMinutes |  |
| MOTD | string | string.Empty | Administration | GameUserSettings.ini | MessageOfTheDay | Message | ClearSection = true, Multiline = true, QuotedString = QuotedStringType.Remove |
| MOTDDuration | int | 20 | Administration | GameUserSettings.ini | MessageOfTheDay | Duration |  |
| MaxTribeLogs | int | 400 | Administration | Game.ini | /Script/ShooterGame.ShooterGameMode | MaxTribeLogs |  |
| TribeLogDestroyedEnemyStructures | bool | false | Administration | GameUserSettings.ini | ServerSettings | TribeLogDestroyedEnemyStructures |  |
| AllowHideDamageSourceFromLogs | bool | false | Administration | GameUserSettings.ini | ServerSettings | AllowHideDamageSourceFromLogs |  |
| BadWordListURL | string | "" | Administration | GameUserSettings.ini | ServerSettings | BadWordListURL | ConditionedOn = "EnableBadWordListURL", QuotedString = QuotedStringType.True |
| BadWordWhiteListURL | string | "" | Administration | GameUserSettings.ini | ServerSettings | BadWordWhiteListURL | ConditionedOn = "EnableBadWordWhiteListURL", QuotedString = QuotedStringType.True |
| FilterTribeNames | bool | false | Administration | GameUserSettings.ini | ServerSettings | bFilterTribeNames |  |
| FilterCharacterNames | bool | false | Administration | GameUserSettings.ini | ServerSettings | bFilterCharacterNames |  |
| FilterChat | bool | false | Administration | GameUserSettings.ini | ServerSettings | bFilterChat |  |
| AllowSharedConnections | bool | true | Administration | GameUserSettings.ini | ServerSettings | AllowSharedConnections |  |
| EnableHardcore | bool | false | Rules | GameUserSettings.ini | ServerSettings | ServerHardcore |  |
| EnablePVP | bool | false | Rules | GameUserSettings.ini | ServerSettings | ServerPVE | InvertBoolean = true |
| EnableCreativeMode | bool | false | Rules | Game.ini | /Script/ShooterGame.ShooterGameMode | bShowCreativeMode | WriteIfNotValue = false |
| AllowCaveBuildingPvE | bool | false | Rules | GameUserSettings.ini | ServerSettings | AllowCaveBuildingPvE |  |
| DisableFriendlyFirePvP | bool | false | Rules | Game.ini | /Script/ShooterGame.ShooterGameMode | bDisableFriendlyFire |  |
| DisableFriendlyFirePvE | bool | false | Rules | Game.ini | /Script/ShooterGame.ShooterGameMode | bPvEDisableFriendlyFire |  |
| AllowCaveBuildingPvP | bool | true | Rules | GameUserSettings.ini | ServerSettings | AllowCaveBuildingPvP |  |
| DisableLootCrates | bool | false | Rules | Game.ini | /Script/ShooterGame.ShooterGameMode | bDisableLootCrates |  |
| EnableExtraStructurePreventionVolumes | bool | false | Rules | GameUserSettings.ini | ServerSettings | EnableExtraStructurePreventionVolumes |  |
| UseSingleplayerSettings | bool | false | Rules | Game.ini | /Script/ShooterGame.ShooterGameMode | bUseSingleplayerSettings | ConditionedOn = "UseSingleplayerSettings" |
| OverrideOfficialDifficulty | float | 4f | Rules | GameUserSettings.ini | ServerSettings | OverrideOfficialDifficulty | ConditionedOn = "EnableDifficultyOverride" |
| DifficultyOffset | float | 1f | Rules | GameUserSettings.ini | ServerSettings | DifficultyOffset | ConditionedOn = "EnableDifficultyOverride" |
| DestroyTamesOverLevelClamp | int | 0 | Rules | Game.ini | /Script/ShooterGame.ShooterGameMode | DestroyTamesOverLevelClamp | WriteIfNotValue = 0 |
| EnableTributeDownloads | bool | false | Rules | GameUserSettings.ini | ServerSettings | NoTributeDownloads | InvertBoolean = true |
| PreventDownloadSurvivors | bool | true | Rules | GameUserSettings.ini | ServerSettings | PreventDownloadSurvivors | ConditionedOn = "EnableTributeDownloads" |
| PreventDownloadItems | bool | true | Rules | GameUserSettings.ini | ServerSettings | PreventDownloadItems | ConditionedOn = "EnableTributeDownloads" |
| PreventDownloadDinos | bool | true | Rules | GameUserSettings.ini | ServerSettings | PreventDownloadDinos | ConditionedOn = "EnableTributeDownloads" |
| PreventUploadSurvivors | bool | true | Rules | GameUserSettings.ini | ServerSettings | PreventUploadSurvivors |  |
| PreventUploadItems | bool | true | Rules | GameUserSettings.ini | ServerSettings | PreventUploadItems |  |
| PreventUploadDinos | bool | true | Rules | GameUserSettings.ini | ServerSettings | PreventUploadDinos |  |
| TributeCharacterExpirationSeconds | int | 86400 | Rules | GameUserSettings.ini | ServerSettings | TributeCharacterExpirationSeconds | ConditionedOn = "SaveTributeCharacterExpirationSeconds" |
| TributeItemExpirationSeconds | int | 86400 | Rules | GameUserSettings.ini | ServerSettings | TributeItemExpirationSeconds | ConditionedOn = "SaveTributeItemExpirationSeconds" |
| TributeDinoExpirationSeconds | int | 86400 | Rules | GameUserSettings.ini | ServerSettings | TributeDinoExpirationSeconds | ConditionedOn = "SaveTributeDinoExpirationSeconds" |
| MinimumDinoReuploadInterval | int | 43200 | Rules | GameUserSettings.ini | ServerSettings | MinimumDinoReuploadInterval | ConditionedOn = "SaveMinimumDinoReuploadInterval" |
| CrossARKAllowForeignDinoDownloads | bool | false | Rules | GameUserSettings.ini | ServerSettings | CrossARKAllowForeignDinoDownloads |  |
| IncreasePvPRespawnInterval | bool | false | Rules | Game.ini | /Script/ShooterGame.ShooterGameMode | bIncreasePvPRespawnInterval |  |
| IncreasePvPRespawnIntervalCheckPeriod | int | 300 | Rules | Game.ini | /Script/ShooterGame.ShooterGameMode | IncreasePvPRespawnIntervalCheckPeriod | ConditionedOn = "IncreasePvPRespawnInterval" |
| IncreasePvPRespawnIntervalMultiplier | float | 1f | Rules | Game.ini | /Script/ShooterGame.ShooterGameMode | IncreasePvPRespawnIntervalMultiplier | ConditionedOn = "IncreasePvPRespawnInterval" |
| IncreasePvPRespawnIntervalBaseAmount | int | 60 | Rules | Game.ini | /Script/ShooterGame.ShooterGameMode | IncreasePvPRespawnIntervalBaseAmount | ConditionedOn = "IncreasePvPRespawnInterval" |
| PreventOfflinePvP | bool | false | Rules | GameUserSettings.ini | ServerSettings | PreventOfflinePvP |  |
| PreventOfflinePvPInterval | int | 900 | Rules | GameUserSettings.ini | ServerSettings | PreventOfflinePvPInterval | ConditionedOn = "PreventOfflinePvP" |
| PreventOfflinePvPConnectionInvincibleInterval | int | 5 | Rules | Game.ini | /Script/ShooterGame.ShooterGameMode | PreventOfflinePvPConnectionInvincibleInterval | ConditionedOn = "PreventOfflinePvP" |
| AutoPvETimer | bool | false | Rules | Game.ini | /Script/ShooterGame.ShooterGameMode | bAutoPvETimer |  |
| AutoPvEUseSystemTime | bool | false | Rules | Game.ini | /Script/ShooterGame.ShooterGameMode | bAutoPvEUseSystemTime | ConditionedOn = "AutoPvETimer" |
| AutoPvEStartTimeSeconds | int | 0 | Rules | Game.ini | /Script/ShooterGame.ShooterGameMode | AutoPvEStartTimeSeconds | ConditionedOn = "AutoPvETimer" |
| AutoPvEStopTimeSeconds | int | 0 | Rules | Game.ini | /Script/ShooterGame.ShooterGameMode | AutoPvEStopTimeSeconds | ConditionedOn = "AutoPvETimer" |
| MaxNumberOfPlayersInTribe | int | 70 | Rules | Game.ini | /Script/ShooterGame.ShooterGameMode | MaxNumberOfPlayersInTribe |  |
| TribeNameChangeCooldown | int | 15 | Rules | GameUserSettings.ini | ServerSettings | TribeNameChangeCooldown |  |
| TribeSlotReuseCooldown | float | 0f | Rules | Game.ini | /Script/ShooterGame.ShooterGameMode | TribeSlotReuseCooldown | WriteIfNotValue = 0f |
| AllowTribeAlliances | bool | true | Rules | GameUserSettings.ini | ServerSettings | PreventTribeAlliances | InvertBoolean = true |
| MaxAlliancesPerTribe | int | 10 | Rules | Game.ini | /Script/ShooterGame.ShooterGameMode | MaxAlliancesPerTribe | ConditionedOn = "AllowTribeAlliances" |
| MaxTribesPerAlliance | int | 10 | Rules | Game.ini | /Script/ShooterGame.ShooterGameMode | MaxTribesPerAlliance | ConditionedOn = "AllowTribeAlliances" |
| AllowTribeWarPvE | bool | true | Rules | Game.ini | /Script/ShooterGame.ShooterGameMode | bPvEAllowTribeWar |  |
| AllowTribeWarCancelPvE | bool | false | Rules | Game.ini | /Script/ShooterGame.ShooterGameMode | bPvEAllowTribeWarCancel |  |
| AllowCustomRecipes | bool | true | Rules | Game.ini | /Script/ShooterGame.ShooterGameMode | bAllowCustomRecipes |  |
| CustomRecipeEffectivenessMultiplier | float | 1f | Rules | Game.ini | /Script/ShooterGame.ShooterGameMode | CustomRecipeEffectivenessMultiplier | WriteIfNotValue = 1f |
| CustomRecipeSkillMultiplier | float | 1f | Rules | Game.ini | /Script/ShooterGame.ShooterGameMode | CustomRecipeSkillMultiplier | WriteIfNotValue = 1f |
| EnableDiseases | bool | true | Rules | GameUserSettings.ini | ServerSettings | PreventDiseases | InvertBoolean = true |
| NonPermanentDiseases | bool | false | Rules | GameUserSettings.ini | ServerSettings | NonPermanentDiseases | ConditionedOn = "EnableDiseases" |
| NPCNetworkStasisRangeScalePlayerCountStart | int | 70 | Rules | GameUserSettings.ini | ServerSettings | NPCNetworkStasisRangeScalePlayerCountStart | ConditionedOn = "OverrideNPCNetworkStasisRangeScale" |
| NPCNetworkStasisRangeScalePlayerCountEnd | int | 120 | Rules | GameUserSettings.ini | ServerSettings | NPCNetworkStasisRangeScalePlayerCountEnd | ConditionedOn = "OverrideNPCNetworkStasisRangeScale" |
| NPCNetworkStasisRangeScalePercentEnd | float | 0.5f | Rules | GameUserSettings.ini | ServerSettings | NPCNetworkStasisRangeScalePercentEnd | ConditionedOn = "OverrideNPCNetworkStasisRangeScale" |
| UseCorpseLocator | bool | false | Rules | Game.ini | /Script/ShooterGame.ShooterGameMode | bUseCorpseLocator |  |
| PreventSpawnAnimations | bool | false | Rules | GameUserSettings.ini | ServerSettings | PreventSpawnAnimations |  |
| AllowUnlimitedRespecs | bool | false | Rules | Game.ini | /Script/ShooterGame.ShooterGameMode | bAllowUnlimitedRespecs |  |
| AllowPlatformSaddleMultiFloors | bool | false | Rules | Game.ini | /Script/ShooterGame.ShooterGameMode | bAllowPlatformSaddleMultiFloors |  |
| PlatformSaddleBuildAreaBoundsMultiplier | float | 1f | Rules | GameUserSettings.ini | ServerSettings | PlatformSaddleBuildAreaBoundsMultiplier |  |
| MaxGateFrameOnSaddles | int | 2 | Rules | GameUserSettings.ini | ServerSettings | MaxGateFrameOnSaddles |  |
| OxygenSwimSpeedStatMultiplier | float | 1f | Rules | GameUserSettings.ini | ServerSettings | OxygenSwimSpeedStatMultiplier | WriteIfNotValue = 1f |
| SupplyCrateLootQualityMultiplier | float | 1f | Rules | Game.ini | /Script/ShooterGame.ShooterGameMode | SupplyCrateLootQualityMultiplier | WriteIfNotValue = 1f |
| FishingLootQualityMultiplier | float | 1f | Rules | Game.ini | /Script/ShooterGame.ShooterGameMode | FishingLootQualityMultiplier | WriteIfNotValue = 1f |
| UseCorpseLifeSpanMultiplier | float | 1f | Rules | Game.ini | /Script/ShooterGame.ShooterGameMode | UseCorpseLifeSpanMultiplier | WriteIfNotValue = 1f |
| GlobalPoweredBatteryDurabilityDecreasePerSecond | float | 3f | Rules | Game.ini | /Script/ShooterGame.ShooterGameMode | GlobalPoweredBatteryDurabilityDecreasePerSecond | WriteIfNotValue = 4f |
| RandomSupplyCratePoints | bool | false | Rules | GameUserSettings.ini | ServerSettings | RandomSupplyCratePoints |  |
| FuelConsumptionIntervalMultiplier | float | 1f | Rules | Game.ini | /Script/ShooterGame.ShooterGameMode | FuelConsumptionIntervalMultiplier | WriteIfNotValue = 1f |
| LimitNonPlayerDroppedItemsRange | int | 0 | Rules | Game.ini | /Script/ShooterGame.ShooterGameMode | LimitNonPlayerDroppedItemsRange | WriteIfNotValue = 0 |
| LimitNonPlayerDroppedItemsCount | int | 0 | Rules | Game.ini | /Script/ShooterGame.ShooterGameMode | LimitNonPlayerDroppedItemsCount | WriteIfNotValue = 0 |
| EnableCryopodNerf | bool | false | Rules | GameUserSettings.ini | ServerSettings | EnableCryopodNerf | ConditionedOn = "EnableCryopodNerf" |
| CryopodNerfDuration | float | 10f | Rules | GameUserSettings.ini | ServerSettings | CryopodNerfDuration | ConditionedOn = "EnableCryopodNerf" |
| CryopodNerfDamageMultiplier | float | 1f | Rules | GameUserSettings.ini | ServerSettings | CryopodNerfDamageMult | ConditionedOn = "EnableCryopodNerf" |
| CryopodNerfIncomingDamageMultiplierPercent | float | 0f | Rules | GameUserSettings.ini | ServerSettings | CryopodNerfIncomingDamageMultPercent | ConditionedOn = "EnableCryopodNerf" |
| DisableGenesisMissions | bool | false | Rules | Game.ini | /Script/ShooterGame.ShooterGameMode | bDisableGenesisMissions |  |
| AllowTekSuitPowersInGenesis | bool | false | Rules | GameUserSettings.ini | ServerSettings | AllowTekSuitPowersInGenesis |  |
| DisableDefaultMapItemSets | bool | false | Rules | Game.ini | /Script/ShooterGame.ShooterGameMode | bDisableDefaultMapItemSets |  |
| DisableWorldBuffs | bool | false | Rules | Game.ini | /Script/ShooterGame.ShooterGameMode | bDisableWorldBuffs |  |
| EnableWorldBuffScaling | bool | false | Rules | Game.ini | /Script/ShooterGame.ShooterGameMode | bEnableWorldBuffScaling |  |
| WorldBuffScalingEfficacy | float | 1f | Rules | Game.ini | /Script/ShooterGame.ShooterGameMode | WorldBuffScalingEfficacy | ConditionedOn = "EnableWorldBuffScaling" |
| AdjustableMutagenSpawnDelayMultiplier | float | 1f | Rules | Game.ini | /Script/ShooterGame.ShooterGameMode | AdjustableMutagenSpawnDelayMultiplier |  |
| EnableCryoSicknessPVE | bool | false | Rules | GameUserSettings.ini | ServerSettings | EnableCryoSicknessPVE |  |
| MaxHexagonsPerCharacter | int | 2000000000 | Rules | GameUserSettings.ini | ServerSettings | MaxHexagonsPerCharacter |  |
| DisableHexagonStore | bool | false | Rules | Game.ini | /Script/ShooterGame.ShooterGameMode | bDisableHexagonStore | ConditionedOn = "DisableHexagonStore" |
| HexStoreAllowOnlyEngramTradeOption | bool | false | Rules | Game.ini | /Script/ShooterGame.ShooterGameMode | bHexStoreAllowOnlyEngramTradeOption | ConditionedOn = "HexStoreAllowOnlyEngramTradeOption" |
| HexagonRewardMultiplier | float | 1f | Rules | Game.ini | /Script/ShooterGame.ShooterGameMode | BaseHexagonRewardMultiplier |  |
| HexagonCostMultiplier | float | 1f | Rules | Game.ini | /Script/ShooterGame.ShooterGameMode | HexagonCostMultiplier |  |
| Ragnarok_AllowMultipleTamedUnicorns | bool | false | Rules | GameUserSettings.ini | Ragnarok | AllowMultipleTamedUnicorns | ConditionedOn = "Ragnarok_EnableSettings", ClearSectionIfEmpty = true |
| Ragnarok_UnicornSpawnInterval | int | 24 | Rules | GameUserSettings.ini | Ragnarok | UnicornSpawnInterval | ConditionedOn = "Ragnarok_EnableSettings", ClearSectionIfEmpty = true |
| Ragnarok_EnableVolcano | bool | true | Rules | GameUserSettings.ini | Ragnarok | EnableVolcano | ConditionedOn = "Ragnarok_EnableSettings", ClearSectionIfEmpty = true |
| Ragnarok_VolcanoInterval | float | 1f | Rules | GameUserSettings.ini | Ragnarok | VolcanoInterval | ConditionedOn = "Ragnarok_EnableSettings", ClearSectionIfEmpty = true |
| Ragnarok_VolcanoIntensity | float | 1f | Rules | GameUserSettings.ini | Ragnarok | VolcanoIntensity | ConditionedOn = "Ragnarok_EnableSettings", ClearSectionIfEmpty = true |
| UseFjordurTraversalBuff | bool | true | Rules | GameUserSettings.ini | ServerSettings | UseFjordurTraversalBuff | ConditionedOn = "Fjordur_EnableSettings" |
| EnableGlobalVoiceChat | bool | false | ChatAndNotifications | GameUserSettings.ini | ServerSettings | globalVoiceChat |  |
| EnableProximityChat | bool | false | ChatAndNotifications | GameUserSettings.ini | ServerSettings | proximityChat |  |
| EnablePlayerLeaveNotifications | bool | false | ChatAndNotifications | GameUserSettings.ini | ServerSettings | alwaysNotifyPlayerLeft |  |
| EnablePlayerJoinedNotifications | bool | false | ChatAndNotifications | GameUserSettings.ini | ServerSettings | DontAlwaysNotifyPlayerJoined |  |
| AllowCrosshair | bool | true | HudAndVisuals | GameUserSettings.ini | ServerSettings | ServerCrosshair |  |
| AllowHUD | bool | true | HudAndVisuals | GameUserSettings.ini | ServerSettings | ServerForceNoHud | InvertBoolean = true |
| AllowThirdPersonView | bool | false | HudAndVisuals | GameUserSettings.ini | ServerSettings | AllowThirdPersonPlayer |  |
| AllowMapPlayerLocation | bool | false | HudAndVisuals | GameUserSettings.ini | ServerSettings | ShowMapPlayerLocation |  |
| AllowPVPGamma | bool | false | HudAndVisuals | GameUserSettings.ini | ServerSettings | EnablePVPGamma |  |
| AllowPvEGamma | bool | false | HudAndVisuals | GameUserSettings.ini | ServerSettings | DisablePvEGamma | InvertBoolean = true |
| ShowFloatingDamageText | bool | false | HudAndVisuals | GameUserSettings.ini | ServerSettings | ShowFloatingDamageText |  |
| AllowHitMarkers | bool | true | HudAndVisuals | GameUserSettings.ini | ServerSettings | AllowHitMarkers |  |
| EnableFlyerCarry | bool | false | Players | GameUserSettings.ini | ServerSettings | AllowFlyerCarryPVE |  |
| XPMultiplier | float | 1f | Players | GameUserSettings.ini | ServerSettings | XPMultiplier | WriteIfNotValue = 1f |
| PlayerDamageMultiplier | float | 1f | Players | GameUserSettings.ini | ServerSettings | PlayerDamageMultiplier | WriteIfNotValue = 1f |
| PlayerResistanceMultiplier | float | 1f | Players | GameUserSettings.ini | ServerSettings | PlayerResistanceMultiplier | WriteIfNotValue = 1f |
| PlayerCharacterWaterDrainMultiplier | float | 1f | Players | GameUserSettings.ini | ServerSettings | PlayerCharacterWaterDrainMultiplier | WriteIfNotValue = 1f |
| PlayerCharacterFoodDrainMultiplier | float | 1f | Players | GameUserSettings.ini | ServerSettings | PlayerCharacterFoodDrainMultiplier | WriteIfNotValue = 1f |
| PlayerCharacterStaminaDrainMultiplier | float | 1f | Players | GameUserSettings.ini | ServerSettings | PlayerCharacterStaminaDrainMultiplier | WriteIfNotValue = 1f |
| PlayerCharacterHealthRecoveryMultiplier | float | 1f | Players | GameUserSettings.ini | ServerSettings | PlayerCharacterHealthRecoveryMultiplier | WriteIfNotValue = 1f |
| PlayerHarvestingDamageMultiplier | float | 1f | Players | Game.ini | /Script/ShooterGame.ShooterGameMode | PlayerHarvestingDamageMultiplier | WriteIfNotValue = 1f |
| CraftingSkillBonusMultiplier | float | 1f | Players | Game.ini | /Script/ShooterGame.ShooterGameMode | CraftingSkillBonusMultiplier | WriteIfNotValue = 1f |
| MaxFallSpeedMultiplier | float | 1f | Players | Game.ini | /Script/ShooterGame.ShooterGameMode | MaxFallSpeedMultiplier | WriteIfNotValue = 1f |
| PlayerBaseStatMultipliers | StatsMultiplierFloatArray | null | Players | Game.ini | /Script/ShooterGame.ShooterGameMode | PlayerBaseStatMultipliers |  |
| PerLevelStatsMultiplier_Player | StatsMultiplierFloatArray | null | Players | Game.ini | /Script/ShooterGame.ShooterGameMode | PerLevelStatsMultiplier_Player |  |
| DinoDamageMultiplier | float | 1f | Dinos | GameUserSettings.ini | ServerSettings | DinoDamageMultiplier | WriteIfNotValue = 1f |
| TamedDinoDamageMultiplier | float | 1f | Dinos | GameUserSettings.ini | ServerSettings | TamedDinoDamageMultiplier | WriteIfNotValue = 1f |
| DinoResistanceMultiplier | float | 1f | Dinos | GameUserSettings.ini | ServerSettings | DinoResistanceMultiplier | WriteIfNotValue = 1f |
| TamedDinoResistanceMultiplier | float | 1f | Dinos | GameUserSettings.ini | ServerSettings | TamedDinoResistanceMultiplier | WriteIfNotValue = 1f |
| DinoCharacterFoodDrainMultiplier | float | 1f | Dinos | GameUserSettings.ini | ServerSettings | DinoCharacterFoodDrainMultiplier | WriteIfNotValue = 1f |
| DinoCharacterStaminaDrainMultiplier | float | 1f | Dinos | GameUserSettings.ini | ServerSettings | DinoCharacterStaminaDrainMultiplier | WriteIfNotValue = 1f |
| DinoCharacterHealthRecoveryMultiplier | float | 1f | Dinos | GameUserSettings.ini | ServerSettings | DinoCharacterHealthRecoveryMultiplier | WriteIfNotValue = 1f |
| DinoHarvestingDamageMultiplier | float | 3.2f | Dinos | Game.ini | /Script/ShooterGame.ShooterGameMode | DinoHarvestingDamageMultiplier | WriteIfNotValue = 3f |
| DinoTurretDamageMultiplier | float | 1f | Dinos | Game.ini | /Script/ShooterGame.ShooterGameMode | DinoTurretDamageMultiplier | WriteIfNotValue = 1f |
| AllowRaidDinoFeeding | bool | false | Dinos | GameUserSettings.ini | ServerSettings | AllowRaidDinoFeeding |  |
| RaidDinoCharacterFoodDrainMultiplier | float | 1f | Dinos | GameUserSettings.ini | ServerSettings | RaidDinoCharacterFoodDrainMultiplier | WriteIfNotValue = 1f |
| AllowFlyingStaminaRecovery | bool | false | Dinos | GameUserSettings.ini | ServerSettings | AllowFlyingStaminaRecovery | ConditionedOn = "AllowFlyingStaminaRecovery" |
| AllowFlyerSpeedLeveling | bool | false | Dinos | Game.ini | /Script/ShooterGame.ShooterGameMode | bAllowFlyerSpeedLeveling | ConditionedOn = "AllowFlyerSpeedLeveling" |
| PreventMateBoost | bool | false | Dinos | GameUserSettings.ini | ServerSettings | PreventMateBoost | ConditionedOn = "PreventMateBoost" |
| DisableDinoDecayPvE | bool | false | Dinos | GameUserSettings.ini | ServerSettings | DisableDinoDecayPvE |  |
| DisableDinoDecayPvP | bool | true | Dinos | GameUserSettings.ini | ServerSettings | PvPDinoDecay | InvertBoolean = true |
| AutoDestroyDecayedDinos | bool | false | Dinos | GameUserSettings.ini | ServerSettings | AutoDestroyDecayedDinos |  |
| UseDinoLevelUpAnimations | bool | true | Dinos | Game.ini | /Script/ShooterGame.ShooterGameMode | bUseDinoLevelUpAnimations |  |
| PvEDinoDecayPeriodMultiplier | float | 1f | Dinos | GameUserSettings.ini | ServerSettings | PvEDinoDecayPeriodMultiplier | WriteIfNotValue = 1f |
| AllowMultipleAttachedC4 | bool | false | Dinos | GameUserSettings.ini | ServerSettings | AllowMultipleAttachedC4 | ConditionedOn = "AllowMultipleAttachedC4" |
| AllowUnclaimDinos | bool | true | Dinos | Game.ini | /Script/ShooterGame.ShooterGameMode | bAllowUnclaimDinos |  |
| DisableDinoRiding | bool | false | Dinos | Game.ini | /Script/ShooterGame.ShooterGameMode | bDisableDinoRiding | ConditionedOn = "DisableDinoRiding" |
| DisableDinoTaming | bool | false | Dinos | Game.ini | /Script/ShooterGame.ShooterGameMode | bDisableDinoTaming | ConditionedOn = "DisableDinoTaming" |
| DisableDinoBreeding | bool | false | Dinos | Game.ini | /Script/ShooterGame.ShooterGameMode | bDisableDinoBreeding | ConditionedOn = "DisableDinoBreeding" |
| MaxTamedDinos | int | 5000 | Dinos | GameUserSettings.ini | ServerSettings | MaxTamedDinos |  |
| MaxPersonalTamedDinos | float | 40f | Dinos | GameUserSettings.ini | ServerSettings | MaxPersonalTamedDinos |  |
| PersonalTamedDinosSaddleStructureCost | int | 19 | Dinos | GameUserSettings.ini | ServerSettings | PersonalTamedDinosSaddleStructureCost |  |
| UseTameLimitForStructuresOnly | bool | false | Dinos | Game.ini | /Script/ShooterGame.ShooterGameMode | bUseTameLimitForStructuresOnly | ConditionedOn = "UseTameLimitForStructuresOnly" |
| ForceCanRideFliers | bool | true | Dinos | GameUserSettings.ini | ServerSettings | bForceCanRideFliers | ConditionedOn = "EnableForceCanRideFliers" |
| MatingIntervalMultiplier | float | 1f | Dinos | Game.ini | /Script/ShooterGame.ShooterGameMode | MatingIntervalMultiplier | WriteIfNotValue = 1f |
| MatingSpeedMultiplier | float | 1f | Dinos | Game.ini | /Script/ShooterGame.ShooterGameMode | MatingSpeedMultiplier | WriteIfNotValue = 1f |
| EggHatchSpeedMultiplier | float | 1f | Dinos | Game.ini | /Script/ShooterGame.ShooterGameMode | EggHatchSpeedMultiplier | WriteIfNotValue = 1f |
| BabyMatureSpeedMultiplier | float | 1f | Dinos | Game.ini | /Script/ShooterGame.ShooterGameMode | BabyMatureSpeedMultiplier | WriteIfNotValue = 1f |
| BabyFoodConsumptionSpeedMultiplier | float | 1f | Dinos | Game.ini | /Script/ShooterGame.ShooterGameMode | BabyFoodConsumptionSpeedMultiplier | WriteIfNotValue = 1f |
| DisableImprintDinoBuff | bool | false | Dinos | GameUserSettings.ini | ServerSettings | DisableImprintDinoBuff |  |
| AllowAnyoneBabyImprintCuddle | bool | false | Dinos | GameUserSettings.ini | ServerSettings | AllowAnyoneBabyImprintCuddle |  |
| BabyImprintingStatScaleMultiplier | float | 1f | Dinos | Game.ini | /Script/ShooterGame.ShooterGameMode | BabyImprintingStatScaleMultiplier | WriteIfNotValue = 1f |
| BabyImprintAmountMultiplier | float | 1f | Dinos | Game.ini | /Script/ShooterGame.ShooterGameMode | BabyImprintAmountMultiplier | WriteIfNotValue = 1f |
| BabyCuddleIntervalMultiplier | float | 1f | Dinos | Game.ini | /Script/ShooterGame.ShooterGameMode | BabyCuddleIntervalMultiplier | WriteIfNotValue = 1f |
| BabyCuddleGracePeriodMultiplier | float | 1f | Dinos | Game.ini | /Script/ShooterGame.ShooterGameMode | BabyCuddleGracePeriodMultiplier | WriteIfNotValue = 1f |
| BabyCuddleLoseImprintQualitySpeedMultiplier | float | 1f | Dinos | Game.ini | /Script/ShooterGame.ShooterGameMode | BabyCuddleLoseImprintQualitySpeedMultiplier | WriteIfNotValue = 1f |
| WildDinoCharacterFoodDrainMultiplier | float | 1f | Dinos | Game.ini | /Script/ShooterGame.ShooterGameMode | WildDinoCharacterFoodDrainMultiplier | WriteIfNotValue = 1f |
| TamedDinoCharacterFoodDrainMultiplier | float | 1f | Dinos | Game.ini | /Script/ShooterGame.ShooterGameMode | TamedDinoCharacterFoodDrainMultiplier | WriteIfNotValue = 1f |
| WildDinoTorporDrainMultiplier | float | 1f | Dinos | Game.ini | /Script/ShooterGame.ShooterGameMode | WildDinoTorporDrainMultiplier | WriteIfNotValue = 1f |
| TamedDinoTorporDrainMultiplier | float | 1f | Dinos | Game.ini | /Script/ShooterGame.ShooterGameMode | TamedDinoTorporDrainMultiplier | WriteIfNotValue = 1f |
| PassiveTameIntervalMultiplier | float | 1f | Dinos | Game.ini | /Script/ShooterGame.ShooterGameMode | PassiveTameIntervalMultiplier | WriteIfNotValue = 1f |
| PerLevelStatsMultiplier_DinoWild | StatsMultiplierFloatArray | null | Dinos | Game.ini | /Script/ShooterGame.ShooterGameMode | PerLevelStatsMultiplier_DinoWild |  |
| PerLevelStatsMultiplier_DinoTamed | StatsMultiplierFloatArray | null | Dinos | Game.ini | /Script/ShooterGame.ShooterGameMode | PerLevelStatsMultiplier_DinoTamed |  |
| PerLevelStatsMultiplier_DinoTamed_Add | StatsMultiplierFloatArray | null | Dinos | Game.ini | /Script/ShooterGame.ShooterGameMode | PerLevelStatsMultiplier_DinoTamed_Add |  |
| PerLevelStatsMultiplier_DinoTamed_Affinity | StatsMultiplierFloatArray | null | Dinos | Game.ini | /Script/ShooterGame.ShooterGameMode | PerLevelStatsMultiplier_DinoTamed_Affinity |  |
| MutagenLevelBoost | StatsMultiplierIntegerArray | null | Dinos | Game.ini | /Script/ShooterGame.ShooterGameMode | MutagenLevelBoost |  |
| MutagenLevelBoost_Bred | StatsMultiplierIntegerArray | null | Dinos | Game.ini | /Script/ShooterGame.ShooterGameMode | MutagenLevelBoost_Bred |  |
| PreventDinoTameClassNames | StringIniValueList | null | Dinos | Game.ini | /Script/ShooterGame.ShooterGameMode | PreventDinoTameClassNames |  |
| PreventBreedingForClassNames | StringIniValueList | null | Dinos | Game.ini | /Script/ShooterGame.ShooterGameMode | PreventBreedingForClassNames |  |
| DinoCountMultiplier | float | 1f | Environment | GameUserSettings.ini | ServerSettings | DinoCountMultiplier | WriteIfNotValue = 1f |
| TamingSpeedMultiplier | float | 1f | Environment | GameUserSettings.ini | ServerSettings | TamingSpeedMultiplier | WriteIfNotValue = 1f |
| HarvestAmountMultiplier | float | 1f | Environment | GameUserSettings.ini | ServerSettings | HarvestAmountMultiplier | WriteIfNotValue = 1f |
| ResourcesRespawnPeriodMultiplier | float | 1f | Environment | GameUserSettings.ini | ServerSettings | ResourcesRespawnPeriodMultiplier | WriteIfNotValue = 1f |
| ResourceNoReplenishRadiusPlayers | float | 1f | Environment | Game.ini | /Script/ShooterGame.ShooterGameMode | ResourceNoReplenishRadiusPlayers | WriteIfNotValue = 1f |
| ResourceNoReplenishRadiusStructures | float | 1f | Environment | Game.ini | /Script/ShooterGame.ShooterGameMode | ResourceNoReplenishRadiusStructures | WriteIfNotValue = 1f |
| HarvestHealthMultiplier | float | 1f | Environment | GameUserSettings.ini | ServerSettings | HarvestHealthMultiplier | WriteIfNotValue = 1f |
| UseOptimizedHarvestingHealth | bool | false | Environment | GameUserSettings.ini | ServerSettings | UseOptimizedHarvestingHealth |  |
| ClampResourceHarvestDamage | bool | false | Environment | GameUserSettings.ini | ServerSettings | ClampResourceHarvestDamage |  |
| ClampItemSpoilingTimes | bool | false | Environment | GameUserSettings.ini | ServerSettings | ClampItemSpoilingTimes |  |
| BaseTemperatureMultiplier | float | 1f | Environment | Game.ini | /Script/ShooterGame.ShooterGameMode | BaseTemperatureMultiplier | WriteIfNotValue = 1f |
| DayCycleSpeedScale | float | 1f | Environment | GameUserSettings.ini | ServerSettings | DayCycleSpeedScale | WriteIfNotValue = 1f |
| DayTimeSpeedScale | float | 1f | Environment | GameUserSettings.ini | ServerSettings | DayTimeSpeedScale | WriteIfNotValue = 1f |
| NightTimeSpeedScale | float | 1f | Environment | GameUserSettings.ini | ServerSettings | NightTimeSpeedScale | WriteIfNotValue = 1f |
| DisableWeatherFog | bool | false | Environment | GameUserSettings.ini | ServerSettings | DisableWeatherFog | ConditionedOn = "DisableWeatherFog" |
| GlobalSpoilingTimeMultiplier | float | 1f | Environment | Game.ini | /Script/ShooterGame.ShooterGameMode | GlobalSpoilingTimeMultiplier | WriteIfNotValue = 1f |
| GlobalItemDecompositionTimeMultiplier | float | 1f | Environment | Game.ini | /Script/ShooterGame.ShooterGameMode | GlobalItemDecompositionTimeMultiplier | WriteIfNotValue = 1f |
| GlobalCorpseDecompositionTimeMultiplier | float | 1f | Environment | Game.ini | /Script/ShooterGame.ShooterGameMode | GlobalCorpseDecompositionTimeMultiplier | WriteIfNotValue = 1f |
| CropDecaySpeedMultiplier | float | 1f | Environment | Game.ini | /Script/ShooterGame.ShooterGameMode | CropDecaySpeedMultiplier | WriteIfNotValue = 1f |
| CropGrowthSpeedMultiplier | float | 1f | Environment | Game.ini | /Script/ShooterGame.ShooterGameMode | CropGrowthSpeedMultiplier | WriteIfNotValue = 1f |
| LayEggIntervalMultiplier | float | 1f | Environment | Game.ini | /Script/ShooterGame.ShooterGameMode | LayEggIntervalMultiplier | WriteIfNotValue = 1f |
| PoopIntervalMultiplier | float | 1f | Environment | Game.ini | /Script/ShooterGame.ShooterGameMode | PoopIntervalMultiplier | WriteIfNotValue = 1f |
| HairGrowthSpeedMultiplier | float | 1f | Environment | Game.ini | /Script/ShooterGame.ShooterGameMode | HairGrowthSpeedMultiplier | WriteIfNotValue = 1f |
| CraftXPMultiplier | float | 1f | Environment | Game.ini | /Script/ShooterGame.ShooterGameMode | CraftXPMultiplier | WriteIfNotValue = 1f |
| GenericXPMultiplier | float | 1f | Environment | Game.ini | /Script/ShooterGame.ShooterGameMode | GenericXPMultiplier | WriteIfNotValue = 1f |
| HarvestXPMultiplier | float | 1f | Environment | Game.ini | /Script/ShooterGame.ShooterGameMode | HarvestXPMultiplier | WriteIfNotValue = 1f |
| KillXPMultiplier | float | 1f | Environment | Game.ini | /Script/ShooterGame.ShooterGameMode | KillXPMultiplier | WriteIfNotValue = 1f |
| SpecialXPMultiplier | float | 1f | Environment | Game.ini | /Script/ShooterGame.ShooterGameMode | SpecialXPMultiplier | WriteIfNotValue = 1f |
| HarvestResourceItemAmountClassMultipliers | ResourceClassMultiplierList | null | Environment | Game.ini | /Script/ShooterGame.ShooterGameMode | HarvestResourceItemAmountClassMultipliers |  |
| StructureResistanceMultiplier | float | 1f | Structures | GameUserSettings.ini | ServerSettings | StructureResistanceMultiplier | WriteIfNotValue = 1f |
| StructureDamageMultiplier | float | 1f | Structures | GameUserSettings.ini | ServerSettings | StructureDamageMultiplier | WriteIfNotValue = 1f |
| StructureDamageRepairCooldown | int | 180 | Structures | Game.ini | /Script/ShooterGame.ShooterGameMode | StructureDamageRepairCooldown |  |
| PvPStructureDecay | bool | false | Structures | GameUserSettings.ini | ServerSettings | PvPStructureDecay |  |
| PvPZoneStructureDamageMultiplier | float | 6f | Structures | Game.ini | /Script/ShooterGame.ShooterGameMode | PvPZoneStructureDamageMultiplier |  |
| MaxStructuresInRange | int | 10500 | Structures | GameUserSettings.ini | ServerSettings | TheMaxStructuresInRange |  |
| PerPlatformMaxStructuresMultiplier | float | 1f | Structures | GameUserSettings.ini | ServerSettings | PerPlatformMaxStructuresMultiplier | WriteIfNotValue = 1f |
| MaxPlatformSaddleStructureLimit | int | 0 | Structures | GameUserSettings.ini | ServerSettings | MaxPlatformSaddleStructureLimit | WriteIfNotValue = 0 |
| OverrideStructurePlatformPrevention | bool | false | Structures | GameUserSettings.ini | ServerSettings | OverrideStructurePlatformPrevention | ConditionedOn = "OverrideStructurePlatformPrevention" |
| FlyerPlatformAllowUnalignedDinoBasing | bool | false | Structures | Game.ini | /Script/ShooterGame.ShooterGameMode | bFlyerPlatformAllowUnalignedDinoBasing | ConditionedOn = "FlyerPlatformAllowUnalignedDinoBasing" |
| PvEAllowStructuresAtSupplyDrops | bool | false | Structures | GameUserSettings.ini | ServerSettings | PvEAllowStructuresAtSupplyDrops | ConditionedOn = "PvEAllowStructuresAtSupplyDrops" |
| EnableStructureDecayPvE | bool | false | Structures | GameUserSettings.ini | ServerSettings | DisableStructureDecayPVE | InvertBoolean = true |
| PvEStructureDecayPeriodMultiplier | float | 1f | Structures | GameUserSettings.ini | ServerSettings | PvEStructureDecayPeriodMultiplier | ConditionedOn = "EnableStructureDecayPvE" |
| AutoDestroyOldStructuresMultiplier | float | 0f | Structures | GameUserSettings.ini | ServerSettings | AutoDestroyOldStructuresMultiplier | WriteIfNotValue = 0f |
| ForceAllStructureLocking | bool | false | Structures | GameUserSettings.ini | ServerSettings | ForceAllStructureLocking |  |
| PassiveDefensesDamageRiderlessDinos | bool | false | Structures | Game.ini | /Script/ShooterGame.ShooterGameMode | bPassiveDefensesDamageRiderlessDinos |  |
| OnlyAutoDestroyCoreStructures | bool | false | Structures | GameUserSettings.ini | ServerSettings | OnlyAutoDestroyCoreStructures |  |
| OnlyDecayUnsnappedCoreStructures | bool | false | Structures | GameUserSettings.ini | ServerSettings | OnlyDecayUnsnappedCoreStructures |  |
| FastDecayUnsnappedCoreStructures | bool | false | Structures | GameUserSettings.ini | ServerSettings | FastDecayUnsnappedCoreStructures |  |
| DestroyUnconnectedWaterPipes | bool | false | Structures | GameUserSettings.ini | ServerSettings | DestroyUnconnectedWaterPipes |  |
| DisableStructurePlacementCollision | bool | false | Structures | Game.ini | /Script/ShooterGame.ShooterGameMode | bDisableStructurePlacementCollision |  |
| IgnoreLimitMaxStructuresInRangeTypeFlag | bool | false | Structures | GameUserSettings.ini | ServerSettings | IgnoreLimitMaxStructuresInRangeTypeFlag |  |
| FastDecayInterval | int | 43200 | Structures | Game.ini | /Script/ShooterGame.ShooterGameMode | FastDecayInterval | ConditionedOn = "EnableFastDecayInterval" |
| LimitTurretsInRange | bool | false | Structures | Game.ini | /Script/ShooterGame.ShooterGameMode | bLimitTurretsInRange |  |
| LimitTurretsRange | int | 10000 | Structures | Game.ini | /Script/ShooterGame.ShooterGameMode | LimitTurretsRange | ConditionedOn = "LimitTurretsInRange" |
| LimitTurretsNum | int | 100 | Structures | Game.ini | /Script/ShooterGame.ShooterGameMode | LimitTurretsNum | ConditionedOn = "LimitTurretsInRange" |
| HardLimitTurretsInRange | bool | false | Structures | Game.ini | /Script/ShooterGame.ShooterGameMode | bHardLimitTurretsInRange |  |
| AlwaysAllowStructurePickup | bool | false | Structures | GameUserSettings.ini | ServerSettings | AlwaysAllowStructurePickup |  |
| StructurePickupTimeAfterPlacement | float | 30f | Structures | GameUserSettings.ini | ServerSettings | StructurePickupTimeAfterPlacement |  |
| StructurePickupHoldDuration | float | 0.5f | Structures | GameUserSettings.ini | ServerSettings | StructurePickupHoldDuration |  |
| AllowIntegratedSPlusStructures | bool | true | Structures | GameUserSettings.ini | ServerSettings | AllowIntegratedSPlusStructures |  |
| IgnoreStructuresPreventionVolumes | bool | false | Structures | Game.ini | /Script/ShooterGame.ShooterGameMode | bIgnoreStructuresPreventionVolumes |  |
| GenesisUseStructuresPreventionVolumes | bool | false | Structures | Game.ini | /Script/ShooterGame.ShooterGameMode | bGenesisUseStructuresPreventionVolumes |  |
| AutoUnlockAllEngrams | bool | false | Engrams | Game.ini | /Script/ShooterGame.ShooterGameMode | bAutoUnlockAllEngrams | ConditionedOn = "AutoUnlockAllEngrams" |
| OnlyAllowSpecifiedEngrams | bool | false | Engrams | Game.ini | /Script/ShooterGame.ShooterGameMode | bOnlyAllowSpecifiedEngrams | ConditionedOn = "OnlyAllowSpecifiedEngrams" |
| OverrideNamedEngramEntries | EngramEntryList | null | Engrams | Game.ini | /Script/ShooterGame.ShooterGameMode | OverrideNamedEngramEntries |  |
| EngramEntryAutoUnlocks | EngramAutoUnlockList | null | Engrams | Game.ini | /Script/ShooterGame.ShooterGameMode | EngramEntryAutoUnlocks |  |
| ConfigOverrideItemCraftingCosts | CraftingOverrideList | null | CraftingOverrides | Game.ini | /Script/ShooterGame.ShooterGameMode | ConfigOverrideItemCraftingCosts |  |
| CustomGameUserSettings | CustomList | null | CustomGameUserSettings | GameUserSettings.ini | Custom | CustomGameUserSettings | IsCustom = true |
| CustomGameSettings | CustomList | null | CustomGameSettings | Game.ini | Custom | CustomGameSettings | IsCustom = true |
| CustomEngineSettings | CustomList | null | CustomEngineSettings | Engine.ini | Custom | CustomEngineSettings | IsCustom = true |
| PGM_Name | string | Config.Default.DefaultPGMapName | PGM | Game.ini | /Script/ShooterGame.ShooterGameMode | PGMapName | ConditionedOn = "PGM_Enabled" |
| PGM_Terrain | PGMTerrain | null | PGM | Game.ini | /Script/ShooterGame.ShooterGameMode | PGTerrainPropertiesString | ConditionedOn = "PGM_Enabled" |
| ConfigOverrideSupplyCrateItems | SupplyCrateOverrideList | null | SupplyCrateOverrides | Game.ini | /Script/ShooterGame.ShooterGameMode | ConfigOverrideSupplyCrateItems |  |
| ExcludeItemIndices | ExcludeItemIndicesOverrideList | null | ExcludeItemIndicesOverrides | Game.ini | /Script/ShooterGame.ShooterGameMode | ExcludeItemIndices |  |
| ItemStackSizeMultiplier | float | 1f | StackSizeOverrides | GameUserSettings.ini | ServerSettings | ItemStackSizeMultiplier | WriteIfNotValue = 1f |
| ConfigOverrideItemMaxQuantity | StackSizeOverrideList | null | StackSizeOverrides | Game.ini | /Script/ShooterGame.ShooterGameMode | ConfigOverrideItemMaxQuantity |  |
| PreventTransferForClassNames | PreventTransferOverrideList | null | PreventTransferOverrides | Game.ini | /Script/ShooterGame.ShooterGameMode | PreventTransferForClassNames |  |
| SOTF_MaxNumberOfPlayersInTribe | int | 2 | SOTF | GameUserSettings.ini | ServerSettings | MaxNumberOfPlayersInTribe | ConditionedOn = "SOTF_Enabled" |
| SOTF_BattleNumOfTribesToStartGame | int | 15 | SOTF | GameUserSettings.ini | ServerSettings | BattleNumOfTribesToStartGame | ConditionedOn = "SOTF_Enabled" |
| SOTF_TimeToCollapseROD | int | 9000 | SOTF | GameUserSettings.ini | ServerSettings | TimeToCollapseROD | ConditionedOn = "SOTF_Enabled" |
| SOTF_BattleAutoStartGameInterval | int | 60 | SOTF | GameUserSettings.ini | ServerSettings | BattleAutoStartGameInterval | ConditionedOn = "SOTF_Enabled" |
| SOTF_BattleAutoRestartGameInterval | int | 45 | SOTF | GameUserSettings.ini | ServerSettings | BattleAutoRestartGameInterval | ConditionedOn = "SOTF_Enabled" |
| SOTF_BattleSuddenDeathInterval | int | 300 | SOTF | GameUserSettings.ini | ServerSettings | BattleSuddenDeathInterval | ConditionedOn = "SOTF_Enabled" |

## Other profile properties

| Property | Type | Default expression |
| --- | --- | --- |
| ProfileID | string | Guid.NewGuid().ToString() |
| ProfileName | string | Config.Default.DefaultServerProfileName |
| InstallDirectory | string | string.Empty |
| LastInstalledVersion | string | new Version(0, 0).ToString() |
| LastStarted | DateTime | DateTime.MinValue |
| Sequence | int | 99 |
| ProfileToolTip | string | string.Empty |
| ServerNameLength | int | 0 |
| ServerNameLengthToLong | bool | false |
| ServerPeerPort | int | 7778 |
| PortsString | string | string.Empty |
| EnableBanListURL | bool | false |
| EnableCustomDynamicConfigUrl | bool | false |
| EnableCustomLiveTuningUrl | bool | false |
| KickIdlePlayersPeriod | NullableValue<int> | new NullableValue<int>(hasValue: false, 3600) |
| ServerMap | string | string.Empty |
| TotalConversionModId | string | string.Empty |
| EnableExtinctionEvent | bool | false |
| MaxNumOfSaveBackups | int | 20 |
| MOTDLineCount | int | 0 |
| MOTDLineCountToLong | bool | false |
| MOTDLength | int | 0 |
| MOTDLengthToLong | bool | false |
| MOTDInterval | NullableValue<int> | new NullableValue<int>(hasValue: false, 60) |
| DisableValveAntiCheatSystem | bool | false |
| DisablePlayerMovePhysicsOptimization | bool | false |
| DisableAntiSpeedHackDetection | bool | false |
| SpeedHackBias | float | 1f |
| UseBattlEye | bool | false |
| ForceRespawnDinos | bool | false |
| EnableServerAutoForceRespawnWildDinosInterval | bool | false |
| ServerAutoForceRespawnWildDinosInterval | int | 86400 |
| EnableServerAdminLogs | bool | false |
| ServerAdminLogsIncludeTribeLogs | bool | false |
| ServerRCONOutputTribeLogs | bool | false |
| NotifyAdminCommandsInChat | bool | false |
| ForceDirectX10 | bool | false |
| ForceShaderModel4 | bool | false |
| ForceLowMemory | bool | false |
| ForceNoManSky | bool | false |
| UseNoMemoryBias | bool | false |
| StasisKeepControllers | bool | false |
| UseNoHangDetection | bool | false |
| ServerAllowAnsel | bool | false |
| StructureMemoryOptimizations | bool | false |
| UseStructureStasisGrid | bool | false |
| NoUnderMeshChecking | bool | false |
| NoUnderMeshKilling | bool | false |
| NoDinos | bool | false |
| Crossplay | bool | false |
| EpicOnly | bool | false |
| EnablePublicIPForEpic | bool | false |
| UseVivox | bool | false |
| EnableBadWordListURL | bool | false |
| EnableBadWordWhiteListURL | bool | false |
| OutputServerLog | bool | true |
| AltSaveDirectoryName | string | string.Empty |
| EnableWebAlarm | bool | false |
| WebAlarmKey | string | string.Empty |
| WebAlarmUrl | string | string.Empty |
| CrossArkClusterId | string | string.Empty |
| ClusterDirOverride | bool | false |
| SecureSendArKPayload | bool | false |
| UseItemDupeCheck | bool | false |
| UseSecureSpawnRules | bool | false |
| ProcessPriority | string | "normal" |
| ProcessAffinity | BigInteger | BigInteger.Zero |
| AdditionalArgs | string | string.Empty |
| LauncherArgs | string | string.Empty |
| LauncherArgsOverride | bool | false |
| LauncherArgsPrefix | bool | false |
| NewSaveFormat | bool | false |
| UseStore | bool | false |
| BackupTransferPlayerDatas | bool | false |
| EnableAutoBackup | bool | false |
| EnableAutoStart | bool | false |
| AutoStartOnLogin | bool | false |
| EnableAutoUpdate | bool | false |
| EnableAutoShutdown1 | bool | false |
| AutoShutdownTime1 | string | "00:00" |
| ShutdownDaysOfTheWeek1 | DaysOfTheWeek | DaysOfTheWeek.AllDays |
| RestartAfterShutdown1 | bool | true |
| UpdateAfterShutdown1 | bool | false |
| EnableAutoShutdown2 | bool | false |
| AutoShutdownTime2 | string | "00:00" |
| ShutdownDaysOfTheWeek2 | DaysOfTheWeek | DaysOfTheWeek.AllDays |
| RestartAfterShutdown2 | bool | true |
| UpdateAfterShutdown2 | bool | false |
| AutoRestartIfShutdown | bool | false |
| DiscordChannelId | string | string.Empty |
| DiscordAlias | string | string.Empty |
| AllowDiscordClusterAlias | bool | true |
| AllowDiscordBackup | bool | true |
| AllowDiscordRestart | bool | true |
| AllowDiscordShutdown | bool | true |
| AllowDiscordStart | bool | true |
| AllowDiscordStop | bool | true |
| AllowDiscordUpdate | bool | true |
| Culture | string | string.Empty |
| BranchName | string | string.Empty |
| BranchPassword | string | string.Empty |
| EventName | string | string.Empty |
| EventColorsChanceOverride | float | 0f |
| NewYear1UTC | NullableValue<DateTime> | new NullableValue<DateTime>() |
| NewYear2UTC | NullableValue<DateTime> | new NullableValue<DateTime>() |
| DisableRailgunPVP | bool | false |
| AllowCrateSpawnsOnTopOfStructures | bool | true |
| EnableDifficultyOverride | bool | false |
| MaxTributeDinos | NullableValue<int> | new NullableValue<int>(hasValue: false, 20) |
| MaxTributeItems | NullableValue<int> | new NullableValue<int>(hasValue: false, 50) |
| NoTransferFromFiltering | bool | false |
| DisableCustomFoldersInTributeInventories | bool | false |
| OverrideTributeCharacterExpirationSeconds | bool | false |
| OverrideTributeItemExpirationSeconds | bool | false |
| OverrideTributeDinoExpirationSeconds | bool | false |
| OverrideMinimumDinoReuploadInterval | bool | false |
| OverrideNPCNetworkStasisRangeScale | bool | false |
| MinimumTimeBetweenInventoryRetrieval | int | 3600 |
| Ragnarok_EnableSettings | bool | false |
| Fjordur_EnableSettings | bool | false |
| ItemStatClamps_GenericQuality | NullableValue<int> | new NullableValue<int>(hasValue: false, 0) |
| ItemStatClamps_Armor | NullableValue<int> | new NullableValue<int>(hasValue: false, 0) |
| ItemStatClamps_MaxDurability | NullableValue<int> | new NullableValue<int>(hasValue: false, 0) |
| ItemStatClamps_WeaponDamagePercent | NullableValue<int> | new NullableValue<int>(hasValue: false, 0) |
| ItemStatClamps_WeaponClipAmmo | NullableValue<int> | new NullableValue<int>(hasValue: false, 0) |
| ItemStatClamps_HypothermalInsulation | NullableValue<int> | new NullableValue<int>(hasValue: false, 0) |
| ItemStatClamps_Weight | NullableValue<int> | new NullableValue<int>(hasValue: false, 0) |
| ItemStatClamps_HyperthermalInsulation | NullableValue<int> | new NullableValue<int>(hasValue: false, 0) |
| EnableAllowCaveFlyers | bool | false |
| EnableForceCanRideFliers | bool | false |
| Imprintlimit | NullableValue<int> | new NullableValue<int>(hasValue: false, 101) |
| DinoSpawnWeightMultipliers | AggregateIniValueList<DinoSpawn> | null |
| TamedDinoClassDamageMultipliers | AggregateIniValueList<ClassMultiplier> | null |
| TamedDinoClassResistanceMultipliers | AggregateIniValueList<ClassMultiplier> | null |
| DinoClassDamageMultipliers | AggregateIniValueList<ClassMultiplier> | null |
| DinoClassResistanceMultipliers | AggregateIniValueList<ClassMultiplier> | null |
| NPCReplacements | AggregateIniValueList<NPCReplacement> | null |
| DinoSettings | DinoSettingsList | null |
| EnableAutoDestroyStructures | bool | false |
| EnableFastDecayInterval | bool | false |
| EngramSettings | EngramSettingsList | null |
| OverrideMaxExperiencePointsPlayer | NullableValue<long> | new NullableValue<long>(hasValue: false, GameData.DefaultMaxExperiencePointsPlayer) |
| OverrideMaxExperiencePointsDino | NullableValue<long> | new NullableValue<long>(hasValue: false, GameData.DefaultMaxExperiencePointsDino) |
| EnableLevelProgressions | bool | false |
| PlayerLevels | LevelList |  |
| EnableDinoLevelProgressions | bool | false |
| DinoLevels | LevelList |  |
| ServerFilesAdmins | PlayerUserList | null |
| EnableExclusiveJoin | bool | false |
| ServerFilesExclusive | PlayerUserList | null |
| ServerFilesWhitelisted | PlayerUserList | null |
| PGM_Enabled | bool | false |
| ConfigAddNPCSpawnEntriesContainer | NPCSpawnContainerList<NPCSpawnContainer> | null |
| ConfigSubtractNPCSpawnEntriesContainer | NPCSpawnContainerList<NPCSpawnContainer> | null |
| ConfigOverrideNPCSpawnEntriesContainer | NPCSpawnContainerList<NPCSpawnContainer> | null |
| NPCSpawnSettings | NPCSpawnSettingsList | null |
| SOTF_Enabled | bool | false |
| SOTF_DisableDeathSPectator | bool | false |
| SOTF_OnlyAdminRejoinAsSpectator | bool | false |
| SOTF_GamePlayLogging | bool | false |
| SOTF_OutputGameReport | bool | false |
| SOTF_NoEvents | bool | false |
| SOTF_NoBosses | bool | false |
| SOTF_BothBosses | bool | false |
| SOTF_EvoEventInterval | float | 1f |
| SOTF_RingStartTime | float | 1000f |
| RCONWindowExtents | Rect | new Rect(0.0, 0.0, 0.0, 0.0) |
| RCONPlayerListWidth | double | 200.0 |
| PlayerListWindowExtents | Rect | new Rect(0.0, 0.0, 0.0, 0.0) |

## Manager preferences

| Preference | Type | Default |
| --- | --- | --- |
| SteamCmdUrl | string | https://steamcdn-a.akamaihd.net/client/installer/steamcmd.zip |
| SteamCmdExe | string | SteamCMD.exe |
| SteamCmdDir | string | SteamCMD |
| SteamCmdZip | string | SteamCMD.zip |
| SteamCmdInstallArgs | string | +login anonymous +quit |
| ConfigDirectory | string |  |
| SteamCmdInstallServerArgsFormat | string | +force_install_dir \"{1}\"  +login {0} \"+app_update {2} {3} {4}\" +quit |
| ServersInstallDir | string | Servers |
| DefaultServerProfileName | string | Unnamed Profile |
| DefaultServerName | string | Unnamed Server |
| ServerBinaryRelativePath | string | ShooterGame\\Binaries\\Win64 |
| ServerConfigRelativePath | string | ShooterGame\\Saved\\Config\\WindowsServer |
| ServerExe | string | ShooterGameServer.exe |
| ServerCommandLineArgsMatchFormat | string | ?QueryPort={0} |
| ServerCommandLineStandardArgs | string | -nosteamclient -game -server |
| ProfilesDir | string | Profiles |
| ProfileExtension | string | .profile |
| DataDir | string |  |
| ServerProcessName | string | ShooterGameServer |
| ServerGameUserSettingsConfigFile | string | GameUserSettings.ini |
| IniExtension | string | .ini |
| LoadProfileExtensionList | string | *.profile,*.ini |
| MachinePublicIP | string |  |
| ManageFirewallAutomatically | bool | True |
| LogsDir | string | Logs |
| ServerCommandLineArgsIPMatchFormat | string | ?MultiHome={0} |
| LatestASMVersionUrl | string | https://raw.githubusercontent.com/Bletch1971/ServerManagers/master/ASM/latest.txt |
| UpdateCheckTime | int | 720 |
| SavedFilesRelativePath | string | ShooterGame\\Saved\\SavedArks |
| UpgradeConfig | bool | True |
| RCON_PlayerListSort | int | 1 |
| RCON_PlayerListFilter | int | 2 |
| RCON_AdminName | string |  |
| HelpUrl | string | https://arkservermanager.freeforums.net/thread/1194/faq-frequently-asked |
| OpenRCON_ServerIP | string |  |
| OpenRCON_RCONPort | int | 32330 |
| CultureName | string | en-US |
| SectionAdministrationIsExpanded | bool | False |
| SectionAutomaticManagementIsExpanded | bool | False |
| SectionRulesIsExpanded | bool | False |
| SectionChatAndNotificationsIsExpanded | bool | False |
| SectionHUDAndVisualsIsExpanded | bool | False |
| SectionPlayerSettingsIsExpanded | bool | False |
| SectionDinoSettingsIsExpanded | bool | False |
| SectionEnvironmentIsExpanded | bool | False |
| SectionStructuresIsExpanded | bool | False |
| SectionEngramsIsExpanded | bool | False |
| SectionCustomLevelsIsExpanded | bool | False |
| SectionSOTFIsExpanded | bool | False |
| CustomLevelXPIncrease_Player | int | 1000 |
| CustomLevelXPIncrease_Dino | int | 1000 |
| AppPatchNotesUrl | string | https://survivetheark.com/index.php?/forums/forum/5-changelog-patch-notes/ |
| AppPatchNotesUrlSotF | string | https://survivetheark.com/index.php?/forums/forum/9-changelog-patch-notes/ |
| RunAsAdministratorPrompt | bool | True |
| AutoUpdate_EnableUpdate | bool | False |
| AutoUpdate_UpdatePeriod | int | 60 |
| ServerShutdown_GracePeriod | int | 15 |
| ServerShutdown_GraceMessage1 | string | Server shutdown required. Server will shutdown in {minutes} minutes. Please logout before shutdown to prevent character corruption. |
| ServerShutdown_GraceMessage2 | string | Server shutdown required. Server will shutdown in 1 minute. Please logout before shutdown to prevent character corruption. |
| ServerShutdown_GraceMessage3 | string | Server shutdown required. Server is shutting down now. |
| LastUpdatedTimeFile | string | LastUpdatedASM.txt |
| ServerShutdown_WorldSaveMessage | string | Server shutdown required. Server is about to shutdown, performing a world save. |
| ServerShutdown_EnableWorldSave | bool | True |
| LauncherFile | string | RunServer.cmd |
| SteamCmdInstallModArgsFormat | string | +login {0} +workshop_download_item {1} {2} +quit |
| AppSteamWorkshopFolderRelativePath | string | steamapps\\workshop\\content\\{0}\\ |
| ServerModsRelativePath | string | ShooterGame\\Content\\Mods |
| AutoUpdate_CacheDir | string |  |
| ServerUpdate_UpdateModsWhenUpdatingServer | bool | True |
| ServerUpdate_ForceUpdateMods | bool | False |
| ServerUpdate_ForceCopyMods | bool | False |
| WebAlarmFile | string | AlarmPostCredentials.txt |
| SavedRelativePath | string | ShooterGame\\Saved |
| SteamCmdRedirectOutput | bool | False |
| SteamCmdIgnoreExitStatusCodes | string |  |
| AutoUpdate_UseSmartCopy | bool | True |
| StyleName | string |  |
| WorkshopCacheFile | string | workshopcache_{0}.json |
| Email_Host | string |  |
| Email_Port | int | 25 |
| Email_UseSSL | bool | False |
| Email_UseDetaultCredentials | bool | False |
| Email_Username | string |  |
| Email_Password | string | Empty |
| Email_From | string |  |
| Email_To | string |  |
| EmailNotify_AutoUpdate | bool | False |
| EmailNotify_AutoRestart | bool | False |
| SteamCmd_Username | string |  |
| SteamCmd_AnonymousUsername | string | anonymous |
| SteamCmd_UseAnonymousCredentials | bool | True |
| SteamCmdAuthenticateArgs | string | +login {0} {1} +quit |
| SteamWorkshopFolderRelativePath | string | steamapps\\workshop |
| AppSteamWorkshopFile | string | appworkshop_{0}.acf |
| SteamCmd_Password | string | Empty |
| ValidateProfileOnServerStart | bool | True |
| SectionCustomGameUserSettingsIsExpanded | bool | False |
| SectionCustomGameSettingsIsExpanded | bool | False |
| ServerUpdate_OnServerStart | bool | False |
| AppId | string | 346110 |
| AppId_SotF | string | 407530 |
| AppIdServer | string | 376030 |
| AppIdServer_SotF | string | 445400 |
| ServerAppIdFile | string | steam_appid.txt |
| ClustersDir | string | Clusters |
| LatestASMBetaVersionUrl | string | https://raw.githubusercontent.com/Bletch1971/ServerManagers/master/ASM/beta/latest.txt |
| LatestASMBetaDownloadUrl | string | https://raw.githubusercontent.com/Bletch1971/ServerManagers/master/ASM/beta/latest.zip |
| LatestASMDownloadUrl | string | https://raw.githubusercontent.com/Bletch1971/ServerManagers/master/ASM/latest.zip |
| LatestASMPatchNotesUrl | string | https://arkservermanager.freeforums.net/thread/5193/downloads |
| LatestASMBetaPatchNotesUrl | string | https://arkservermanager.freeforums.net/board/11/beta-testers |
| ServerWhitelistFile | string | PlayersJoinNoCheckList.txt |
| ServerAdminFile | string | AllowedCheaterSteamIDs.txt |
| SectionServerFilesIsExpanded | bool | False |
| ServerExclusiveFile | string | PlayersExclusiveJoinList.txt |
| EmailNotify_ShutdownRestart | bool | False |
| DefaultServerFolderName | string | Server |
| ServerStatusUrlFormat | string | https://servermanagers.azurewebsites.net/api/server/{0}/{1}/{2}/{3} |
| DefaultServerMap_PGM | string | PGARK |
| SavedPGMRelativePath | string | PGArks |
| DefaultPGMapName | string | AsmPGArk |
| SectionPGMIsExpanded | string | False |
| BackupDir | string | _backup_ |
| ServerGameConfigFile | string | Game.ini |
| SectionMapSpawnerOverridesIsExpanded | bool | False |
| ServerShutdown_CancelMessage | string | Server shutdown has been cancelled. |
| SectionCraftingOverridesIsExpanded | bool | False |
| SectionSupplyCrateOverridesIsExpanded | bool | False |
| SectionExcludeItemIndicesOverridesIsExpanded | bool | False |
| SteamAPIKeyUrl | string | Credential default omitted |
| ServerUpdate_ForceUpdateModsIfNoSteamInfo | bool | True |
| AutoBackup_EnableBackup | bool | False |
| AutoBackup_BackupPeriod | int | 60 |
| AutoBackup_ParallelBackup | bool | True |
| AutoBackup_SequencialDelayPeriod | int | 10 |
| EmailNotify_AutoBackup | bool | False |
| AutoBackup_DeleteOldFiles | bool | True |
| AutoBackup_DeleteInterval | int | 30 |
| ServerBackup_WorldSaveMessage | string | A world save is about to be performed, you may experience some lag during this process. Please be patient. |
| AutoUpdate_RetryOnFail | bool | False |
| SteamWebAPIKeyHelpUrl | string | Credential default omitted |
| AutoUpdate_ShowUpdateReason | bool | True |
| BackupServerExtension | string | .asmbak |
| ScheduledTasksCheckTime | int | 5 |
| AutoUpdate_ValidateServerFiles | bool | True |
| AutoUpdate_OverrideServerStartup | bool | False |
| ServerManagerUniqueKey | string |  |
| SectionSupplyCrateOverridesEnabled | bool | True |
| SectionExcludeItemIndicesOverridesEnabled | bool | True |
| SectionCraftingOverridesEnabled | bool | True |
| SectionMapSpawnerOverridesEnabled | bool | True |
| AutoUpdate_ParallelUpdate | bool | False |
| AutoUpdate_UpdateReasonPrefix | string | Server Update Reason: |
| Alert_ServerStopMessage | string | The server is stopping. |
| Alert_ServerShutdownMessage | string | The server is shutting down. |
| Alert_ServerStartedMessage | string | The server is starting. |
| Alert_BackupProcessError | string | The server backup process was performed but an error occurred. |
| Alert_ShutdownProcessError | string | The server shutdown process was performed but an error occurred. |
| Alert_RestartProcessError | string | The server restart process was performed but an error occurred. |
| Alert_UpdateProcessError | string | The server update process was performed but an error occurred. |
| Alert_ModUpdateDetected | string | Mod updates have been detected: |
| ServerManagerPluginUrl | string | https://arkservermanager.freeforums.net/board/22/plugins |
| PlayerFileExtension | string | .arkprofile |
| TribeFileExtension | string | .arktribe |
| BackupExtension | string | .zip |
| MapExtension | string | .ark |
| UpdaterPrefix | string | ASM_ |
| UpdaterFile | string | ServerManagerUpdater.exe |
| PlayerImageFileExtension | string | .png |
| ServerShutdown_WorldSaveDelay | int | 60 |
| ServerShutdown_UseShutdownCommand | bool | True |
| Alert_ServerStatusChange | string | Server Status: |
| Alert_ServerUpdate | string | Game Server Update |
| Alert_UpdateResults | string | Update performed, includes: |
| Alert_ForceRespawnDinos | string | A wild dino wipe is scheduled after the server starts and may delay login until it is complete. Please be patient. |
| ServerManagerCode | string | 6DCE02B1-8F41-4AF8-A6EA-E2E026CAB023 |
| BackupPath | string |  |
| ServerShutdown_AllMessagesShowReason | bool | False |
| GameDataDir | string | GameData |
| GameDataExtension | string | .gamedata |
| FirewallRulePrefix | string | ARK Server: |
| DonationUrl | string | https://www.paypal.com/cgi-bin/webscr?cmd=_donations&business=bletch1971%40hotmail%2ecom&lc=US&item_name=Server%20Manager&currency_code=USD&bn=PP%2dDonationsBF%3abtn_donate_SM%2egif%3aNonHosted |
| GameDataApplication | string | ark |
| TributeTribeFileExtension | string | .arktributetribe |
| SendMessageDelay | int | 5000 |
| CloseShutdownWindowWhenFinished | bool | True |
| PlayerListFilter | int | 63 |
| PlayerListSort | int | 1 |
| ServerManagerVersionFeedUrl | string | https://raw.githubusercontent.com/Bletch1971/ServerManagers/master/ASM/VersionFeed.xml |
| ServerManagerVersionBetaFeedUrl | string | https://raw.githubusercontent.com/Bletch1971/ServerManagers/master/ASM/beta/VersionFeed.xml |
| DefaultServerBranchName | string | live |
| SteamCmdInstallServerBetaNameArgsFormat | string | -beta {0} |
| SteamCmdInstallServerBetaPasswordArgsFormat | string | Credential default omitted |
| ServerBranchFolderPrefix | string | __ |
| AppSteamManifestFile | string | appmanifest_{0}.acf |
| SteamManifestFolderRelativePath | string | steamapps |
| SectionPGMEnabled | bool | False |
| SectionSOTFEnabled | bool | False |
| DefaultGlobalizationFile | string | Globalization\\en-US\\en-US.xaml |
| ServerShutdownCommand | string | doexit |
| ServerSaveCommand | string | saveworld |
| ServerStatus_EnableActions | bool | True |
| ServerStatus_ShowActionConfirmation | bool | True |
| DefaultStyleFile | string | Styles\\Default.xaml |
| ScheduledTaskFolder | string | ArkServerManager |
| AutoUpdate_SequencialDelayPeriod | int | 10 |
| SectionStackSizeOverridesEnabled | bool | True |
| SectionStackSizeOverridesIsExpanded | bool | True |
| BackupWorldFile | bool | True |
| AutoUpdate_VerifyServerAfterUpdate | bool | False |
| GameDataUrl | string | https://arkservermanager.freeforums.net/board/25/game-data |
| MainWindow_Width | double | 1100 |
| MainWindow_Height | double | 900 |
| ServerMonitorWindow_Width | double | 900 |
| ServerMonitorWindow_Height | double | 500 |
| UpdateDirectoryPermissions | bool | False |
| ServerShutdown_CheckForOnlinePlayers | bool | True |
| ServerShutdown_SendShutdownMessages | bool | True |
| AutoRestart_EnabledGracePeriod | bool | False |
| AutoRestart_GracePeriod | int | 0 |
| ServerStatusWatcher_LocalStatusQueryDelay | int | 5000 |
| ServerStatusWatcher_RemoteStatusQueryDelay | int | 60000 |
| MainWindow_MinimizeToTray | bool | False |
| ServerEngineConfigFile | string | Engine.ini |
| SectionCustomEngineSettingsIsExpanded | bool | False |
| SectionCustomEngineSettingsEnabled | bool | False |
| ServerMonitorMessageOutput_Height | double | 100 |
| Alert_ServerStartedMessageIncludeIPandPort | bool | True |
| ManagePublicIPAutomatically | bool | True |
| VersionFile | string | version.txt |
| SectionPreventTransferOverridesIsExpanded | bool | False |
| SectionPreventTransferOverridesEnabled | bool | True |
| PreventTransferOverrideGridHeight | GridLength | 400 |
| SupplyCratesGridHeight | GridLength | 200 |
| SupplyCrateItemSetsGridHeight | GridLength | 200 |
| SupplyCrateItemSetEntriesGridHeight | GridLength | 200 |
| SupplyCrateItemsGridHeight | GridLength | 200 |
| ExcludeItemIndicesOverrideGridHeight | GridLength | 200 |
| NPCSpawnSettingsGridHeight | GridLength | 400 |
| StackSizeOverrideGridHeight | GridLength | 400 |
| CraftingOverrideItemGridHeight | GridLength | 400 |
| CustomLevelsGridHeight | GridLength | 400 |
| CustomEngineSettingsGridHeight | GridLength | 400 |
| CustomGameSettingsGridHeight | GridLength | 400 |
| CustomGameUserSettingsGridHeight | GridLength | 400 |
| ServerFilesGridHeight | GridLength | 250 |
| EngramsGridHeight | GridLength | 400 |
| EnvironmentListBoxHeight | GridLength | 400 |
| DinoSettingsGridHeight | GridLength | 400 |
| MOTDHeight | GridLength | 100 |
| MainWindow_WindowState | WindowState | Normal |
| MainWindow_Left | double | 50 |
| MainWindow_Top | double | 50 |
| DefaultDataDirectoryName | string | asmdata |
| DiscordBotEnabled | bool | False |
| DiscordBotPrefix | string | asm! |
| DiscordBotToken | string | Empty |
| DiscordBotServerId | string |  |
| DiscordBotApplyUrl | string | https://discord.com/developers/applications |
| DiscordBotHelpUrl | string | https://arkservermanager.freeforums.net/thread/8764/get-own-discord-bot |
| SectionDiscordBotIsExpanded | bool | False |
| AllowDiscordBackup | bool | True |
| AllowDiscordUpdate | bool | True |
| AllowDiscordStart | bool | True |
| AllowDiscordRestart | bool | True |
| AllowDiscordShutdown | bool | True |
| AllowDiscordStop | bool | True |
| ServerMonitorWindow_Left | double | 50 |
| ServerMonitorWindow_Top | double | 50 |
| DiscordBotPrefixFixed | bool | False |
| DiscordBotLogLevel | LogLevel | Info |
| DiscordBotStatusCheckTime | int | 10 |
| DiscordBotAllowAllBots | bool | False |
| LoggingEnabled | bool | True |
| LoggingMaxArchiveFiles | int | 30 |
| LoggingMaxArchiveDays | int | 30 |
| ServerCallUrlFormat | string | https://servermanagers.azurewebsites.net/api/server/call/{0}/{1}/ |
| ServerCallUrlDelay | int | 12 |
| ServerCallUrlLast | DateTime | 2000-01-01 |
| CheckIfServerManagerRunningOnStartup | bool | True |
| ServerStartMinimized | bool | False |
| ServerMonitorWindow_WindowState | WindowState | Normal |
| SectionServerDetailsIsExpanded | bool | False |
| RCON_MessageCommand | string | Broadcast |
| DiscordBotAllServersKeyword | string | all |
| SaveGamesRelativePath | string | SaveGames |
| RCON_BackupMessageCommand | string |  |
| AutoBackup_IncludeSaveGamesFolder | bool | False |
| Alert_ServerStartedMessageIPandPort | string | {ipaddress}:{port} |
| AutoBackup_TaskPriority | ProcessPriorityClass | Normal |
| AutoUpdate_TaskPriority | ProcessPriorityClass | Normal |
| AutoShutdown_TaskPriority | ProcessPriorityClass | Normal |
| AutoStart_TaskPriority | ProcessPriorityClass | Normal |
| DiscordUrl | string | https://discord.gg/cJdHJSG |
| Alert_OnlinePlayerCountChange | string | Online Player Count: |
| ServicePointManager_SecurityProtocol | int | 3072 |
| TaskSchedulerUsername | string |  |
| TaskSchedulerPassword | string | Empty |
| ProfileSyncServerModIdsEnabled | bool | False |
| ProfileSyncCrossArkClusterIdEnabled | bool | False |
| ProfileSyncAutoShutdownEnabled | bool | False |
