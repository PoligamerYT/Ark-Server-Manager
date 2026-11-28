# Native installation

The installers download the latest stable package from the public `PoligamerYT/Ark-Server-Manager` repository. The default installation requires no GitHub token. [GitHub Releases](https://github.com/PoligamerYT/Ark-Server-Manager/releases)

## Linux with systemd

```bash
curl -fsSL https://raw.githubusercontent.com/PoligamerYT/Ark-Server-Manager/main/scripts/install.sh | bash
```

## Windows with PowerShell

```powershell
irm https://raw.githubusercontent.com/PoligamerYT/Ark-Server-Manager/main/scripts/install.ps1 | iex
```

To inspect first, download the same URL to a file with `curl -fLO` or `Invoke-WebRequest -OutFile`. Read the file before running it. The installers verify the selected release package against its GitHub asset SHA-256 digest. The release includes `SHA256SUMS` for independent verification.

The authenticated commands are available if access becomes restricted. Set `ARK_MANAGER_GITHUB_TOKEN` in the shell to a fine-grained credential with read access to repository contents. Set it outside command history. On Windows, use an elevated PowerShell session for the authenticated one-liner.

```bash
printf 'header = "Authorization: Bearer %s"\n' "$ARK_MANAGER_GITHUB_TOKEN" | curl --config - -fsSL -H 'Accept: application/vnd.github.raw+json' 'https://api.github.com/repos/PoligamerYT/Ark-Server-Manager/contents/scripts/install.sh?ref=main' | bash
```

```powershell
irm 'https://api.github.com/repos/PoligamerYT/Ark-Server-Manager/contents/scripts/install.ps1?ref=main' -Headers @{Authorization="Bearer $env:ARK_MANAGER_GITHUB_TOKEN";Accept='application/vnd.github.raw+json'} | iex
```

The panel listens on all local interfaces at port 5080. Open `http://127.0.0.1:5080` on the host, or use the LAN address printed by the installer from another device on the same private or link-local network. The installer prints the protected location of the initial password file. Sign in as `admin` and change the password. Keep the release credential private. Rotate it by replacing `github-release-token` in the protected data directory and restarting the native panel service.

The Windows installer adds a TCP 5080 rule for Domain and Private firewall profiles only. The Linux installer adds TCP 5080 to firewalld or UFW when either firewall is active. Both remove the rule during the documented uninstall. These rules provide local-network access; they do not permit public plaintext HTTP because the application rejects non-local HTTP clients. Use an explicit HTTPS endpoint and `Manager:AllowRemote` for access outside the LAN.

## Installer terminal and credentials

Both installers show the application banner, timestamped stages, actual operation results, download progress where the platform terminal supports it, and a final service summary. `NO_COLOR` disables ANSI styling. Unicode symbols automatically fall back to ASCII for limited terminals or redirected output.

On a successful fresh interactive installation, the final summary displays the actual administrator username and generated password. It reads the password from the existing protected `bootstrap-password` credential file and does not reset the account. Upgrades retain the existing credential and do not reveal it again.

The password is suppressed when `CI` or `GITHUB_ACTIONS` is set, when output is redirected, or when `ARK_MANAGER_NONINTERACTIVE=1`. It is not passed as a process argument and is not included in installer logs, diagnostics, or error output. Save the displayed password securely; the protected credential file remains the fallback for recovery.

Linux needs a supported glibc distribution with systemd, Bash, curl, Python 3, tar and sha256sum. Packages target x64 and ARM64. Windows packages target x64 and ARM64. ARM64 packages have no live ARK compatibility guarantee. The native launcher runs independently of the panel, as `arkmanager-web` under systemd and the service-specific virtual account under Windows. Grant that account access only to the external ARK roots and SteamCMD files it manages.

Linux stores binaries in `/opt/arkmanager-web`, data in `/var/lib/arkmanager-web`, and uses `arkmanager-web.service`. Check logs with `journalctl -u arkmanager-web.service`. Windows uses `%ProgramData%/ArkManagerWeb` for binaries, `%ProgramData%/ArkManagerWebData` for data, and the `ArkManagerWeb` service. Check the Windows Application event log. Host paths and profiles are preserved in the data directory and existing panel settings files are carried forward during updates.

To move an existing manual installation to the native service, stop the old web panel and make a backup of its configured data directory. Copy its application data into the new service data directory before using the new panel. Retain the profile installation paths, restore permissions for the service account, and recreate any environment-based host settings for the service. Use the existing admin password after transferring its saved credentials. The standard installers leave other application data directories and game installations in place. [Migration guide](MIGRATION.md)

For a specific stable release, set `ARK_MANAGER_VERSION` to its three-part version before invoking the installer. Use the panel’s rollback action to move to the previous binary release. To uninstall Linux, set `ARK_MANAGER_ACTION=uninstall` and `ARK_MANAGER_CONFIRM_UNINSTALL=yes` and run the downloaded installer. On Windows run `./install.ps1 -Uninstall -ConfirmRemoval` from an elevated shell. Both preserve persistent data. Windows moves the removed binaries to a sibling recovery directory.

On Linux without systemd, run the extracted self-contained `ArkManager.Web` binary with `Manager__DataPath` pointing outside its directory and supply `ARK_MANAGER_ADMIN_PASSWORD` for the first launch. This manual mode supports release discovery and browser access. The supervised installer enables in-panel binary activation. [Update documentation](UPDATES.md)
