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
| Check for a dedicated server update | **Administration → Check for update** compares the installed Steam manifest with the selected branch and shows the outcome and build IDs. Choose **PreAquatica** in the ARK: Survival Evolved profile's Steam branch selector, then install or update to switch builds. |
| Application settings, global actions and theme | Manager settings, release checks, plug-in status, language selection and a persistent theme switch. Host-owned paths come from backend configuration. |
| Installed Workshop files | **Mods → Installed Workshop files** inventories cooked content and descriptor files, including entries outside the saved load order. Complete entries can be added to the draft. Confirmed removals use the profile recovery folder. |
| Open RCON and player or tribe dialogs | Server Monitor links each profile to its console and can show a remote RCON console. **Players and tribes** provides sorting, ID copying, online and offline filters when RCON responds, tribe member links and authenticated save downloads. |
| Desktop settings migration and log folder | **Manager settings** imports supported desktop preferences into a downloadable host configuration and searches or downloads recent operation history across profiles. |
| TEK Launcher server information and wrapper lifecycle | **TEKWrapper** manages documented metadata, cluster sharing and public JSON. It reports native layout identity, checks the official upstream stable release, and offers explicit install, repair, update, rollback and uninstall actions for reviewed official files in stopped servers. |

To add a remote RCON console, set `Manager__RemoteConsoles__0__Name`, `Manager__RemoteConsoles__0__Address` and `Manager__RemoteConsoles__0__Port` on the host. Add further entries with consecutive indices. Use an IPv4 address. The default port is 32330. Enter the server password in the panel when using the console. The manager holds it in the current browser session's circuit memory. Use RCON over a trusted network because the protocol sends its password and commands without encryption.

On Linux, the manager uses GNU `stdbuf` when available to request line buffering for the dedicated server's standard output. The Console also checks for world save file changes and reads game events over configured local RCON every five seconds while the Console is open. ARK engine messages appear as ARK writes them. Some builds hold those messages until shutdown.

The web interface uses distinct typography, colors and components. The profile rail stays visible on desktop and adapts above the main view at mobile widths. Native labels, controls, visible focus and keyboard interaction are available on both themes.

