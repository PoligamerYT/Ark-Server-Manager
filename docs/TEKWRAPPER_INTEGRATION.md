# TEK Launcher information

The **TEKWrapper** profile tab manages the documented launcher metadata. It validates and formats JSON, imports and exports documents, optionally publishes the documented fields, shares cluster metadata, and appends the documented `-TWInfoFileUrl` argument to an enabled Survival Evolved profile. [Upstream documentation](https://github.com/Nuclearistt/TEKWrapper/blob/main/README.md)

The metadata feature is off by default. A profile can use an external HTTP or HTTPS information URL. To publish information from the manager, configure `Manager:PublicTekInformationBaseUrl` and enable publication for the profile. Serve only `/tek-information/<profile-id>.json` through the public reverse proxy when the administration site should remain private. The endpoint exposes only upstream-documented fields. Unknown fields stay in the administrator draft and export. Use HTTPS and only put material intended for public distribution into the document.

Profiles can reference a metadata source within their existing cluster. Server-specific names and descriptions remain local to a profile. A blank `ServerName` is distinct from leaving it unset. Numeric values retain JSON number types. `Other` has at most six lines. Discord invites use `https://discord.gg/`.

## Native identity checks

The integration observes the two documented x64 library paths for Survival Evolved. It identifies the primary file by SHA-256 against the official release assets for versions 1.1.1.0 and 1.0.0.0. It reports normal Steam layout, an official upstream build, an incomplete companion layout, an unrecognized pair, unsupported profile or architecture, or files that cannot be read. The panel also records the companion file hash and the check time.

SteamCMD install, update and validation operations compare the library layout before and after the command. If a prior external layout changes, the operation reports that change and does not repair it. [Upstream release history](https://github.com/Nuclearistt/TEKWrapper/releases)

## Security and scope

The upstream MIT-licensed project states that its primary purpose is to bypass Steam ownership checks. Requirement 14 of the supplied implementation prompt also prohibits new ownership-check circumvention. The manager therefore does not install, copy, rename, repair, update, remove, restore, or otherwise modify that wrapper library, and it does not change BattlEye settings. Treat a detected wrapper as an externally managed server component and verify its provenance, license, server-security requirements, and legal applicability independently.

The metadata editor, hosted metadata endpoint, and launch argument remain usable without the wrapper. They do not alter Steam or ARK binaries.

## Verification

Windows and Linux tests create isolated fixture paths for a normal Steam library, an incomplete companion layout, and an unrecognized pair. They also verify unsupported Survival of the Fittest profiles. The Windows build reads the documented PE version resources from both official Windows releases. No downloaded native library is executed or substituted during unit or browser tests.
