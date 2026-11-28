# Windows setup

Use the Windows x64 release and place it in a directory controlled by the administrator. For a framework-dependent build, install the ASP.NET Core 10 runtime. The ASE executable uses its own Windows game dependencies. If needed, install the Microsoft Visual C++ runtime provided with the Steam server or required by the selected game branch.

## First run

From the release directory in PowerShell 7, choose an absolute data directory and initialize the administrator password. The console prompt hides the password.

```powershell
$env:Manager__DataPath = 'C:\ArkManagerData'
$env:ARK_MANAGER_ADMIN_PASSWORD = Read-Host 'New administrator password' -MaskInput
.\ArkManager.Web.exe
```

Open [the local manager](http://127.0.0.1:5080), or use `http://<host-lan-address>:5080` from another device on the same Domain or Private network. The panel listens on all local interfaces and always requires authentication. Use **Manager settings** to download SteamCMD or set `Manager__SteamCmd` to an existing installation. After the first start, the manager reads its password hash from the data directory. Remove the bootstrap password from the shell environment.

The native PowerShell installer prints the generated administrator password only in an interactive fresh-install terminal. Redirected output and CI runs withhold it.

For an existing server use `Manager__ServerRoots__0` with the absolute parent directory of the installation. Multiple configured roots use indexes 0, 1 and so on. The account running the service must own or have write access to the data, server, backup, SteamCMD and cluster directories. Restrict write access to those directories to trusted operators.

## Windows Service

The release uses the Windows Service lifetime when started by the Service Control Manager. Stop the console instance before starting the service on the same data directory. Register the release with a dedicated service account and supply any persistent settings in the release’s `appsettings.json` or the service configuration environment. Set `Manager:DataPath` to the same absolute directory used during the first run.

An administrator can register the service using PowerShell. The chosen account needs permission to log on as a service and access to the configured files.

```powershell
$arkServiceUser = Get-Credential
New-Service -Name ArkManagerWeb -DisplayName 'ARK Server Manager Web' `
    -BinaryPathName '"C:\Apps\ArkManager\ArkManager.Web.exe"' `
    -Credential $arkServiceUser -StartupType Automatic
Start-Service ArkManagerWeb
Get-Service ArkManagerWeb
```

Use `Stop-Service ArkManagerWeb` before replacing binaries. The web process and the ARK processes have separate lifecycles. Gracefully stop ARK through Administration when you intend to stop the game as well. Back up the manager data directory and any edited deployment configuration before upgrading.

## Build a Windows release

```powershell
dotnet publish src/ArkManager.Web -c Release -r win-x64 --self-contained true -o artifacts/win-x64
```

Local-network HTTP works by default. `Manager:AllowLocalNetwork=false` restores loopback-only access. For public HTTPS configuration, see [Linux setup](LINUX_SETUP.md#remote-access); ASP.NET Core uses the same Kestrel configuration on both platforms. The native installer creates the inbound TCP 5080 rule only for Windows Domain and Private profiles.

### Game ports

The profile's **Windows Firewall** controls apply to the dedicated executable's game and query UDP ports on Domain and Private networks. Run the manager with firewall administrator privileges to use them. The rule is scoped to the profile's saved bind address when one is configured. [Windows Firewall command reference](https://learn.microsoft.com/windows-server/administration/windows-commands/netsh-advfirewall)

## Tray shortcut

Run the tray launcher from the extracted Windows release while the web panel is running.

~~~powershell
powershell.exe -NoProfile -STA -File .\deploy\ArkManagerTray.ps1
~~~

Double-click the icon to open the local panel. Other devices can use the host’s LAN address on the same port. Pass -Port if the panel uses a different port. **Exit tray** closes the shortcut.
