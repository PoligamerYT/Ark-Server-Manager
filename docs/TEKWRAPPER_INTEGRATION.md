# TEK Launcher information

The **TEKWrapper** profile tab manages the documented launcher metadata. It can validate and format JSON, import and export documents, and append the documented `-TWInfoFileUrl` argument to an enabled Survival Evolved profile. Installation diagnostics report the observed Steam library layout. File presence alone cannot identify the native library or its version. [Upstream documentation](https://github.com/Nuclearistt/TEKWrapper/blob/main/README.md)

The metadata feature is off by default. A profile can use an external HTTP or HTTPS information URL. To publish information from the manager, configure `Manager:PublicTekInformationBaseUrl` and enable publication for the profile. Serve only `/tek-information/<profile-id>.json` through the public reverse proxy when the administration site should remain private. The endpoint exposes only upstream-documented fields. Unknown fields stay in the administrator draft and export. Use HTTPS and only put material intended for public distribution into the document.

Profiles can reference a metadata source within their existing cluster. Server-specific names and descriptions remain local to a profile. A blank `ServerName` is distinct from leaving it unset. Numeric values retain JSON number types. `Other` has at most six lines. Discord invites use `https://discord.gg/`.

Native library management is outside this implementation. The upstream MIT-licensed binary changes Steam ownership verification. The web manager does not install, update, repair, remove, or restore that binary and does not change BattlEye settings. SteamCMD may still replace externally managed files. Recheck the read-only layout after game validation. [Upstream release history](https://github.com/Nuclearistt/TEKWrapper/releases)
