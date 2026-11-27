# Reverse engineering

## Reference build

The bundled executable is **1.1.447.1**, an AnyCPU WPF program compiled for .NET Framework 4.6.2. The PE container carries CIL and 32 assembly references. REA reported 556 type definitions, 1,432 property definitions and a single manifest resource container. The SHA-256 is `53aaf17d9bb7bdaae7d4475cf2525fcf8ee048314ac8cecb91eee2e553cce2e7`. The MVID is `fd49fc7a-6b58-480c-88bb-be2ed9294c03`.

REA inspected assembly metadata without executing the target. ILSpy project extraction and focused BAML conversion were written under `.reference/`. Neither the build nor the release distribution uses those files. The local `latest/` directory is the reference and was read only. [Binary inventory](BINARY_INVENTORY.md) contains identities for the packaged executables and libraries.

The public ChronosWS fork shows the older GPL-3.0 source lineage and the ServerManagers repository publishes release assets. A matching source revision for the supplied executable was not established. The web implementation uses independently written code and uses the supplied ASM favicon for the panel and browser tab. It carries no extracted BAML, translations or game assets. [Public source lineage](https://github.com/ChronosWS/ARK-Dedicated-Server-Tool) · [Release repository](https://github.com/Bletch1971/ServerManagers)

## Components

| Component | Static evidence |
| --- | --- |
| ARK Server Manager.exe | MainWindow hosts profile tabs and global controls. ServerSettingsControl uses WPF bindings to ServerProfile. ServerRuntime and ServerApp coordinate install, process, mod, backup and query operations. Config contains application- and user-scoped .NET settings. |
| ServerManager.Common.dll | Shared INI model, file and ZIP helpers, date/time and task scheduling utilities, Steam helpers, Windows process, network and firewall utilities, JSON converters and validation rules. |
| ARKServerManager.Common.dll | Game, map, spawn, engram, event and branch data models, including game-data readers. |
| ArkData.dll | Adaptor for ARK serialization and game data types. |
| QueryMaster.dll | Steam UDP query and Source RCON packet transport. RconSource collects command fragments and uses a TCP socket. |
| ServerManager.Discord.dll and ServerManager.Plugin.Common.dll | Discord integration and plugin contracts. |
| NewServerManagerUpdater.exe and ServerManagerUpdater.exe | Separate updater binaries reporting file version 1.0.0.0. |
| Windows and WPF dependencies | EO.Wpf hosts extended tabs. Hardcodet supplies a tray icon. WPFSharp.Globalizer is used by XAML. WindowsAPICodePack, Task Scheduler and WindowsFirewallHelper support OS integrations. |
| Supporting libraries | Newtonsoft.Json, NLog, DotNetZip, NeXt.Vdf, TinyCsvParser, Discord.Net, WebSocket4Net, SuperSocket and .NET compatibility shims. |

## Settings and storage

`.profile` is JSON serialized through the legacy JSON helper. DependencyProperty metadata supplies many defaults. `IniFileEntry` attributes bind properties to one or more sections, including conditions, inversions, omission rules and transformed strings. Array and aggregate serializers handle specialized values. The bundled file list contains no user profiles and no server installation. Existing installations store (Game.ini), (GameUserSettings.ini), and (Engine.ini) under the platform config directory within `ShooterGame/Saved/Config`. The [settings inventory](SETTINGS_INVENTORY.md) records recovered expressions and mappings.

`GetServerArgs` starts with the map, `?listen`, game port, Steam query port and player capacity. It optionally adds `AltSaveDirectoryName`, cluster arguments and other engine flags. ASE dedicated installs use Steam app 376030. Workshop downloads use app 346110. The Windows manager reads `mod.info` and `modmeta.info`, processes `.z` UE4 chunks using zlib, selects cooked content and generates the small binary `.mod` descriptor. Sheer file presence cannot establish mod compatibility.

The shipped WPF definitions also expose manager-level controls for firewall integration, public IP reporting, process priority and affinity, remote Steam queries, save rollback, bots, profile sync, auto-update, announcements, restart, extended mod details and game datasets. Localization dictionaries, themes and GameData resources were inspected as references. Static inspection identified entry points and settings. Exact runtime semantics still need verification for the parity gaps in the matrix.


