# TEK Launcher information

The **TEKWrapper** profile tab manages the documented launcher metadata. It validates and formats JSON, imports and exports documents, optionally publishes the documented fields, shares cluster metadata, and appends the documented `-TWInfoFileUrl` argument to an enabled Survival Evolved profile. It also requests the latest stable release metadata from the official TEKWrapper GitHub repository and manages the official native library lifecycle for a stopped server. [Upstream documentation](https://github.com/Nuclearistt/TEKWrapper/blob/main/README.md)

The metadata feature is off by default. A profile can use an external HTTP or HTTPS information URL. To publish information from the manager, configure `Manager:PublicTekInformationBaseUrl` and enable publication for the profile. Serve only `/tek-information/<profile-id>.json` through the public reverse proxy when the administration site should remain private. The endpoint exposes only upstream-documented fields. Unknown fields stay in the administrator draft and export. Use HTTPS and only put material intended for public distribution into the document.

Profiles can reference a metadata source within their existing cluster. Server-specific names and descriptions remain local to a profile. A blank `ServerName` is distinct from leaving it unset. Numeric values retain JSON number types. `Other` has at most six lines. Discord invites use `https://discord.gg/`.

## Native identity and release checks

The integration observes the two documented x64 library paths for Survival Evolved. It identifies the primary file by SHA-256 against the official release assets for versions 1.1.1.0 and 1.0.0.0. It reports normal Steam layout, an official upstream build, an incomplete companion layout, an unrecognized pair, unsupported profile or architecture, or files that cannot be read. The panel also records the companion file hash and the check time.

The panel retrieves `Nuclearistt/TEKWrapper` release metadata through the GitHub API. Discovery accepts only a non-draft, non-prerelease release whose release page and documented `steam_api64.dll` and `libsteam_api.so` assets resolve to the official repository. Results are cached for 15 minutes; the manual button bypasses the cache. The overview shows the latest official version, publication date, release notes, assets, any GitHub-provided SHA-256 digest, and whether the recognized installed version is current. GitHub does not currently publish digests for the upstream libraries, so this check must not be presented as a download-integrity guarantee.

The automatic installer therefore verifies the reviewed SHA-256 fingerprints embedded for upstream versions 1.0.0.0 and 1.1.1.0. It accepts only the latest stable release through the normal UI and fails closed if the asset changes. Downloads are bounded and restricted to GitHub release origins. [Upstream release history](https://github.com/Nuclearistt/TEKWrapper/releases)

## Managed lifecycle

Administrators can install, repair, update, roll back and uninstall the unmodified official library from the TEKWrapper profile tab. The web control requests confirmation and performs an authenticated backend operation; it does not display a simulated status.

The operation requires a stopped, x64 Survival Evolved dedicated-server profile. It supports the normal Steam layout and a known official wrapper. It refuses an external wrapper without manager ownership, an incomplete layout, unreadable files, modified or unrecognized pairs, Survival of the Fittest, and unsupported architectures. The server process is checked again while the profile's operation gate is held.

Before the first replacement, the manager copies the primary and companion files to `tek-wrapper/<profile-id>/backups` under the persistent manager data directory. A normal Steam layout is copied to the wrapper companion path before the official wrapper is written to the primary Steam API path. Every write uses a sibling temporary file and moves into place only after download verification. The installed primary is then checked against the reviewed source hash and native layout before durable state is recorded. A failed activation restores the backup.

A second install or a newer reviewed version preserves the previous manager-owned release for rollback. Uninstall restores the original primary and companion state exactly; files that did not exist before installation are removed. Recovery backups remain available for diagnostics. Uninstalling or updating TEKWrapper does not remove profiles, saves, clusters, mods, game installations, or unrelated INI entries.

Install, update, rollback and uninstall write a durable transaction marker after their recovery backup is complete. A process interruption leaves that marker visible in the panel and API. The administrator can select **Recover interrupted operation** after confirming the game server is stopped; the manager restores the recorded backup and removes the marker only after native-layout verification. A failed in-process activation also attempts the same restoration immediately.

SteamCMD install, update and validation operations compare the library layout before and after the command. If a prior managed or external layout changes, the operation reports that change and does not silently reinstall TEKWrapper. Use **Check native layout** and then **Repair TEKWrapper** after reviewing the reported state. [Upstream release history](https://github.com/Nuclearistt/TEKWrapper/releases)

## Security and scope

The upstream MIT-licensed project states that its primary purpose is to bypass Steam ownership checks and that BattlEye must be disabled for clients without the game license. The manager integrates only the unmodified published binaries. It does not implement Steam authentication logic, reverse engineer ownership verification, disable BattlEye, alter anti-cheat, or change process security settings. Installation is optional, disabled by default, requires an authenticated administrator and explicit confirmation, and applies only inside a profile the host is authorized to manage.

Administrators are responsible for checking that their use complies with applicable licenses, platform terms, and server-security requirements. A wrapper installed outside the manager remains externally managed: the manager reports its layout and metadata but does not overwrite or uninstall it. The metadata editor, public metadata endpoint, release check and launch argument remain usable without the wrapper.

## Verification

Windows and Linux tests create isolated fixture paths for a normal Steam library, an incomplete companion layout, and an unrecognized pair. They also verify unsupported Survival of the Fittest profiles and exact recovery of original primary and companion files. Release metadata tests accept the documented official libraries and reject prerelease and foreign asset links.

On Windows x64, the v1.4.5 local integration check installed the published 1.1.1.0 `steam_api64.dll` into a disposable stopped server tree, verified the reviewed SHA-256 and official native condition, created a rollback backup on a second install, rolled back, uninstalled, and restored the original fixture hash. The generated companion file was removed. No ARK process was started and no downloaded native library was executed.
