# Validation

The v1.4.5 working revision passes a zero-warning Release build and all 60 C# tests. A supervised panel started with a legacy loopback `--urls` argument listened on `0.0.0.0:5091`; the authenticated browser smoke test passed through the host LAN address, loopback health passed, and an HTTP request carrying a non-local host name was rejected with 403. The browser test was repeated against the same persistent disposable manager after making its global preset, synchronization targets and batch selection idempotent. Its TEK path downloaded and installed the official reviewed Windows release, verified SHA-256 and native state, uninstalled it, and checked restoration of the original fixture bytes. A fresh `win-x64` 1.4.5 package then passed the local supervisor fixture for activation, rollback, failed-candidate recovery, profile persistence and authenticated-session persistence. [TEK details](TEKWRAPPER_INTEGRATION.md)

Both installer scripts pass their native syntax parsers. The PowerShell installer completed its nonadministrator preflight with the colored/fallback stage UI. Controlled summary checks confirmed that generated-password output appears only in the interactive path and is replaced by a hidden/non-displayed message when output is noninteractive. Complete fresh service installation and published-upgrade checks remain the responsibility of the native Windows and Linux GitHub Actions jobs; no production service on this workstation was modified during local verification.

Live game checks use a short runtime budget and an independent process cleanup deadline. Installation, backup and Workshop checks can run with the game stopped.

## Native releases

The v1.4.4 TEK native-state pass ran all 48 automated tests on Windows x64 and Ubuntu WSL2 x64. It covers normal, incomplete, unrecognized and unsupported native layouts. The prior v1.4.3 pass ran all 47 tests and exercised the browser workflows for profile synchronization, Workshop scanning, remote RCON, save downloads, preference import, activity filtering, metadata editing and the narrow mobile layout. No ARK game server was required.

- All 44 automated tests passed on Windows x64 and Ubuntu WSL2 x64. The browser smoke test passed in Edge with a disposable manager. It covered sign-in, configuration, Workshop, scheduling, backups, themes, and the TEK metadata editor.
- The public v1.4.0 Windows and Linux x64 downloads matched their GitHub SHA-256 digests. GitHub Actions built x64 and ARM64 packages for both systems. The ARM64 binaries were cross-published.
- The v1.4.2 release run passed on both native x64 runners using the public feed. Each installed v1.4.1 twice, upgraded to v1.4.2 through the browser, rolled back, verified the profile and signed-in session, and uninstalled while preserving the data directory. The published checksum list matched the GitHub digest for each platform package. [v1.4.2 release run](https://github.com/PoligamerYT/Ark-Server-Manager/actions/runs/46088628273)
- On a disposable GitHub Windows host, the PowerShell installer registered and started the Windows service. A repeat install preserved it. The browser upgraded v1.4.0 to v1.4.1 from GitHub and rolled back. The same profile and signed-in session survived both restarts. The uninstall step preserved the data directory. [Windows verification job](https://github.com/PoligamerYT/Ark-Server-Manager/actions/runs/46087834355/job/140802910684)
- On Ubuntu WSL2, the Linux installer started the systemd service after its working directory was fixed. A repeat install reused it. The browser upgraded v1.4.0 to v1.4.1 from GitHub, rolled back, and verified the same profile and session. The test removed the disposable service.
- Local supervisor fixtures on Windows and Linux also verified automatic recovery from a candidate that failed to start. These release checks did not launch an ARK game server.

## Earlier game and compatibility checks

| Scope | Windows | Linux |
| --- | --- | --- |
| Build | Windows 11 x64 and the .NET 10 SDK. | Ubuntu WSL2 x86-64 and the .NET 10 SDK. |
| Automated C# | 37 tests passed, including INI, legacy backups, rule parsing, Workshop map import, catalogs, scheduling, Steam queries, RCON, desktop schedule import, schedule pause and manual runs, launch flags, edition-specific manifests and Workshop caches, backup deletion, and real OS process control with a dedicated fixture. The fixture verifies live backup archives the saved world and leaves the process running. | 37 tests passed with the Linux process fixture. |
| Browser and API | Edge desktop and 390 px viewport. Sign-in, API authentication, CSRF rejection, Blazor interaction, raw and scalar INI edits, unknown-setting preservation, mod order, backups, scheduler setup, theme and sign-out passed. Extended browser coverage exercises scalar ASM profile migration, presets, catalog search, nested rules, recovered ranges and conditions, player access lists, saved players and tribes, metrics, structured ASM import, language switching, and a live Steam directory lookup using a reserved test address. The Windows tray launcher initialized from the release staging directory. The release manifest parser and multipart RCON also have automated coverage. The preferences export ran against an XML fixture. Windows fixtures verified both the base plug-in dispatcher and alert plug-in delivery through the legacy ABI. The browser verified desktop schedule import, multiline MOTD migration, German setting labels from the original dictionary, and authentication for support ZIP downloads. The update runner recovered an interrupted installation and activated a staged release against a simulated service. | The manager was exercised through its HTTP API. The released self-contained Linux x64 binary served the login page in Ubuntu WSL2. An HTTPS fixture staged a release and rejected a mismatched checksum. |
| Real ASE | SteamCMD installed public build 21241282. The manager detected the live ASE process and returned its startup log, which identified ARK 361.7. A short follow-up run did not reach RCON readiness within its time limit and was cleaned up. On the stopped installation, the manager completed backup, restore and installation of Workshop item 731604991. | SteamCMD verified and installed public build 21241282 under CPU and memory limits. The native Linux binary resolves its shared libraries. The manager completed backup, restore, and installation of Workshop item 731604991 with the game stopped. Game startup is unverified. |

SteamCMD returned standalone Survival of the Fittest app 445400, listed Windows and Linux, and reported public build 10837725. This release used metadata and fixtures for that edition.

The C# protocol fixture tests packet transport. The browser test uses a disposable profile and test INI. In-game Workshop loading and graceful shutdown of a ready ASE process remain unverified.

## Repeat a dedicated-server check

Use a disposable manager with dedicated working space. Set `ARK_TEST_URL`, `ARK_TEST_PASSWORD`, `ARK_TEST_RCON_PASSWORD` and `ARK_TEST_PROFILE`. The script edits the fixture's INI. Use `ARK_TEST_MAX_GAME_MS` to set the game budget, which defaults to 120 seconds. Set `ARK_TEST_OFFLINE=1` to run installation, backup, restoration, and optional Workshop checks without launching ASE. Override the ports with `ARK_TEST_GAME_PORT`, `ARK_TEST_QUERY_PORT` and `ARK_TEST_RCON_PORT`. Enable `ARK_TEST_VALIDATE=1` to validate the Steam installation or set `ARK_TEST_MOD_ID` to exercise a Workshop download.

```text
npm ci --prefix tests/ArkManager.WebTests
node tests/ArkManager.WebTests/real-ark.mjs
```



