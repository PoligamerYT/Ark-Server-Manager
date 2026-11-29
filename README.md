# ARK Server Manager Web

A C# and ASP.NET Core 10 manager for ARK: Survival Evolved dedicated servers. The Blazor interface groups work by server profile and retains the original manager’s Administration and configuration workflows.

## Native installation

**Linux with systemd**

```bash
curl -fsSL https://raw.githubusercontent.com/PoligamerYT/Ark-Server-Manager/main/scripts/install.sh | bash
```

**Windows PowerShell**

```powershell
irm https://raw.githubusercontent.com/PoligamerYT/Ark-Server-Manager/main/scripts/install.ps1 | iex
```

Both installers use self-contained packages and run the panel as a native service. [Installation and recovery documentation](docs/INSTALLATION.md)

The supervised service enables **Manager updates** in the panel, including version verification, restart and rollback. Stable packages and checksums are published by the release workflow. [GitHub Releases](https://github.com/PoligamerYT/Ark-Server-Manager/releases) · [Update documentation](docs/UPDATES.md)

The panel listens on all local interfaces by default. Open `http://127.0.0.1:5080` on the host or `http://<host-lan-address>:5080` from another device on the same private or link-local network. Authentication is always required. Internet-facing HTTP is rejected; public HTTPS remains opt-in through `Manager:AllowRemote`.

The native installer displays numbered progress stages, verified operations, service details, local and LAN URLs, and a final summary. On a successful interactive first installation it prints the generated `admin` password once. Passwords are never printed in redirected output or CI logs and are not written to installer logs.


## Run locally

Install the .NET 10 SDK. Set `ARK_MANAGER_ADMIN_PASSWORD` in your environment to a private password of at least 12 characters before the first launch. The application stores a password hash in its data directory.

```text
dotnet run --project src/ArkManager.Web --no-launch-profile
```

Open [ARK Server Manager Web](http://127.0.0.1:5080), or use the host’s LAN address from another device, then sign in and create or import a profile. Use **Manager settings** to install the SteamCMD launcher or discover the one configured on the host. Choose a server directory under a configured server root, then use **Administration** to install or start the server. Configure `RCONEnabled`, `RCONPort`, and `ServerAdminPassword` in **Configuration** for graceful shutdown and console access.

The manager serves local-network HTTP by default. Private and link-local addresses can open the authenticated panel; public HTTP is rejected. Set `Manager:AllowRemote` with an HTTPS certificate only when access from outside the local network is required. Set `Manager:AllowLocalNetwork` to `false` to return to loopback-only access.

## Documentation

- [Feature matrix](docs/FEATURE_MATRIX.md) records implementation and evidence for each workflow.
- [Settings inventory](docs/SETTINGS_INVENTORY.md) records mappings, defaults and unresolved legacy behavior.
- [Reverse engineering](docs/REVERSE_ENGINEERING.md) identifies the reference build and the inspected components.
- [UI reference](docs/UI_REFERENCE.md) maps the legacy windows to the web interface.
- [Architecture](docs/ARCHITECTURE.md) covers state, host processes and the API.
- [Windows setup](docs/WINDOWS_SETUP.md) and [Linux setup](docs/LINUX_SETUP.md) cover hosting and release builds.
- [Migration](docs/MIGRATION.md) covers reuse of existing servers and saved games.
- [Validation](docs/VALIDATION.md) distinguishes test fixtures and dedicated-server results.

## Integrations

**Community Workshop** lets you subscribe to server templates, save and edit private templates, and publish approved versions with optional mod lists. Both official settings variants are available when creating a server profile. [Community Workshop](docs/COMMUNITY_WORKSHOP.md)

**TEK Server Information** provides a per-profile visual and JSON editor, cluster sharing, export and optional public hosting. The TEKWrapper tab also detects native layouts and can install, update, back up, roll back or uninstall a reviewed official release in a stopped server made by an authorized administrator. [TEKWrapper integration](docs/TEKWRAPPER_INTEGRATION.md)

Set `Manager__GameDataPath` to an existing ASM `GameData` folder to enable the game data browser. Set `Manager__DiscordWebhookUrl` on the host to enable Discord operation notifications. The webhook URL contains a secret and belongs in private host configuration. [Discord webhook documentation](https://docs.discord.com/developers/resources/webhook#execute-webhook)

For email notices, set the host, port, sender and recipients under the Manager:Smtp section. SMTP uses STARTTLS by default. For implicit TLS, set ImplicitTls to true and configure the relay port, commonly 465. Set Username and Password together when the relay requires authentication. The To field accepts a comma-separated list of mailboxes.

For Discord slash commands install a Discord application with bot and application-command access in your server. Set Manager:DiscordBot:Token, Manager:DiscordBot:GuildId and Manager:DiscordBot:OperatorIds. The bot registers /ark in that guild. Authorized operators can list profiles and check status using an exact name or profile ID. To permit operations explicitly, set Manager:DiscordBot:AllowedOperations with entries drawn from start, stop, restart, backup and update. With environment variables, replace colons with double underscores and append __0, __1 and so on for array entries. Store the bot token and SMTP password in private host configuration.

## Build and test

```text
dotnet build ARK-Server-Manager-Web.sln
dotnet test ARK-Server-Manager-Web.sln
```

The browser test needs a disposable running manager and Microsoft Edge or a Chromium executable. Set `ARK_TEST_URL` and `ARK_TEST_PASSWORD` for that manager. Set `ARK_TEST_BROWSER` to an absolute browser executable path if needed.

```text
npm ci --prefix tests/ArkManager.WebTests
npm test --prefix tests/ArkManager.WebTests
```

The original ASM audit covers the available web workflows and recovered INI bindings. [Original ASM audit](docs/PARITY_AUDIT.md) · [Configuration comparison](docs/CONFIGURATION_PARITY.md)


## Panel preferences and directory lookup

In a profile’s **Administration** tab, **Public availability** fills in the host’s detected public IPv4 address and the profile’s query port. Edit `IP:port` before checking Steam’s directory. Use **Save IP as default** to reuse an address, or configure `Manager__PublicGameAddress` on the host. [Steamworks server directory](https://partner.steamgames.com/doc/webapi/isteamapps#GetServersAtAddress)

Choose a language from sign-in or **Manager settings**. The panel includes English, Australian English, German, Spanish, French, Brazilian Portuguese, Russian, Turkish, and Simplified Chinese. The preference is saved in the browser. If the configured desktop `GameData` directory has a sibling `Globalization` directory, the manager uses those language files for configuration labels and help. Set `Manager:LegacyLocalizationPath` to select a different directory.

## Host-managed extensions and updates

Set Manager__AllowedServerExecutables__0 and subsequent entries to approved relative binaries such as custom/ArkServer.exe. Select one under the server's **Administration** tab. Keep the binary and its dependencies in the corresponding installation directory. SteamCMD continues to verify its standard installation path.

Use **Game data → Manage catalog files** to import or remove .gamedata files, refresh the catalog and validate it. Imports are stored in the web manager data directory. Reloading combines them with the host catalog.

To send events to a plug-in, configure a Manager:Plugins entry with a unique Code and an HTTPS Endpoint. Name, Token and an Events allowlist are optional. The endpoint receives JSON POSTs with schema, plugin, type, at, profile ID, profile name and optional operation, result or value fields. The manager sends initialize and shutdown lifecycle events and supports startup, shutdown, restart, backup, updateResults, announcement, error, operation, serverStatusChange and onlinePlayerCountChanged. The initialization event carries profile IDs and names. View delivery status in **Manager settings**.

On Windows, run `deploy/Legacy-AlertAdapter.ps1` in Windows PowerShell 5.1 with `-STA` to host trusted desktop ASM plug-ins that implement `IPlugin`. Supply `-LegacyDirectory`, `-PluginDll`, `-DataDirectory`, and `-Code`. Set `LegacyAlertSpool` to `true` for an `IAlertPlugin` code to receive web manager alerts. Use `-Configure` to open the plug-in’s configuration window and `-Language` or `-Beta` to pass through the corresponding desktop settings.

### Maintenance and diagnostics

The Scheduler can import backup, update, and weekly shutdown jobs from a desktop ASM `.profile`. A live backup sends `SaveWorld` over RCON, waits for `Manager:LiveBackupSaveDelaySeconds`, and archives the `Saved` directory while the server runs. Stop the game before restoring. Optional host settings `Manager:ShutdownNoticeSeconds`, `Manager:ShutdownSaveDelaySeconds`, and `Manager:ScheduledRestartGraceMinutes` control the RCON countdown, wait after `SaveWorld`, and how long after startup a scheduled restart is skipped.

In **Administration**, **Download support ZIP** exports installation status, Workshop installation status, backup and schedule metadata, and the catalog's numeric and Boolean INI settings. The archive omits raw logs, paths, commands, custom INI settings, and passwords.

In **Mods**, **Browse Workshop** searches the public Steam Community Workshop without a Steam Web API key. Import `workshopcache_346110.json` from desktop ASM to search offline. Add results to the load-order draft, then use **Edit load order** to move or remove entries before saving.

Use **Run now** to queue one scheduled operation without changing a future run. **Pause** suspends recurring runs and **Resume** continues on the original schedule. In **Backups**, archives and stopped-server snapshots can be deleted after confirmation.

Open **Server monitor** to see status, player counts, and resource use across profiles. Select profiles to start, stop, update, or back them up in sequence.

For the standalone **Survival of the Fittest** edition, enable it in the profile or import a desktop ASM profile with that edition enabled. The manager uses the edition's separate dedicated-server app and Workshop catalog.

To automate manager upgrades, schedule deploy/Update-Manager.ps1 in PowerShell 7 on Windows or Linux under an account that can restart the manager service. Supply -Installation, -DataDirectory and -Manifest. Keep persistent data and scheduled launcher configuration outside the replaceable release directory. The updater requires an operator-controlled HTTPS manifest and a matching package checksum. It stages the package, verifies the version reported by the new service, and restores the previous release if activation fails.
