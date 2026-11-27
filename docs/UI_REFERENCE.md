# UI reference

The reference UI was inspected through MainWindow and ServerSettingsControl BAML converted to XAML. The main window has global tools above a row of profile tabs. Each profile uses a long scrollable control with collapsible settings, while RCON, backup, mod details, server monitor and global settings open separate windows.

| Original area | Web treatment |
| --- | --- |
| Profile tabs with inline create and close | Profile rail with create, select, import and a confirmed profile removal in Administration. |
| Administration header, status and update controls | Header with server status and primary action. Administration surfaces installation, update, validation, restart, force stop and per-profile details. |
| Automatic Management and Server Details | Administration fields and separate Scheduler and Activity screens. |
| Rules, Chat and Notifications, HUD, Players, Dinos, Environment, Structures and Engrams | Collapsible, searchable groups for supported scalar fields and a raw editor per INI file. |
| Custom INI, Level, Spawn, Stack and Supply Crate sections | Raw and structured editors for stat arrays, level ramps, engrams, spawn rules, stack sizes, crafting costs, supply crates, transfer restrictions and procedural terrain. |
| RCON, mod list and save restoration windows | Console, Mods and Backups sections within the selected profile. |
| Application settings, global actions and theme | Manager settings, release checks, plug-in status, language selection and a persistent theme switch. Host-owned paths come from backend configuration. |

The web interface uses distinct typography, colors and components. The profile rail stays visible on desktop and adapts above the main view at mobile widths. Native labels, controls, visible focus and keyboard interaction are available on both themes.

