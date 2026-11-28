# Linux setup

Use the Linux x86-64 release on Ubuntu or Debian with an unprivileged service account. A framework-dependent build requires the ASP.NET Core 10 runtime. SteamCMD is a 32-bit launcher. Install the appropriate 32-bit C runtime and GCC runtime for your distribution, such as `lib32gcc-s1` and its dependencies on Ubuntu. A separate packaged SteamCMD is also supported by setting `Manager__SteamCmd`. [Valve SteamCMD instructions](https://developer.valvesoftware.com/wiki/SteamCMD)

## First run

On x86-64 Ubuntu or Debian, install the 32-bit loader and GCC runtime before using the bundled SteamCMD launcher. If `steamcmd.sh` reports `cannot execute: required file not found` for `linux32/steamcmd` even though the binary exists, check that `/lib/ld-linux.so.2` is present on the same host or container as the manager.

```bash
sudo apt update
sudo apt install libc6-i386 lib32gcc-s1
```

Extract the release into a service-owned directory with execute rights on `ArkManager.Web`. Give the service user a writable data directory. In an interactive shell run under that user, read a private administrator password for the first start.

```bash
read -rs -p 'New administrator password: ' ARK_MANAGER_ADMIN_PASSWORD
export ARK_MANAGER_ADMIN_PASSWORD
export Manager__DataPath="$PWD/data"
./ArkManager.Web
```

Open [the local manager](http://127.0.0.1:5080), or use `http://<host-lan-address>:5080` from another device on the same private or link-local network. Use **Manager settings** to install the SteamCMD launcher, or configure the absolute path to an existing launcher. The hash is persistent, so remove the bootstrap password from the environment after the initial run. The manager expects `ShooterGame/Binaries/Linux/ShooterGameServer` and `ShooterGame/Saved/Config/LinuxServer`. Run it under the same OS account as the dedicated server when adopting a running process.

The native Bash installer prints the generated administrator password only in an interactive fresh-install terminal. Redirected output and CI runs withhold it.

## systemd

The example unit uses `/opt/arkmanager` for the release and `/var/lib/arkmanager` for data. Set directory ownership and permissions for the `arkmanager` service account, initialize the admin hash there, then install [the unit](../deploy/arkmanager.service).

```bash
sudo install -m 644 deploy/arkmanager.service /etc/systemd/system/arkmanager.service
sudo systemctl daemon-reload
sudo systemctl enable --now arkmanager
sudo journalctl -u arkmanager -f
```

Use `sudo systemctl stop arkmanager` before replacing the release. The unit uses `KillMode=process` to preserve managed ARK processes across manager restarts. Stop the game in Administration when maintenance also requires game shutdown. Back up the manager data and keep it outside the upgraded release directory.

## Remote access

Local-network access is enabled by default. The installer binds the panel to all local interfaces and opens TCP 5080 in an active firewalld or UFW configuration. The application accepts HTTP only from private, link-local, or loopback clients using a local host name or address. Set `Manager:AllowLocalNetwork=false` to return to loopback-only access.

For access outside the local network, configure Kestrel with an `https://` endpoint and a certificate, then set `Manager:AllowRemote` to `true`. Set `AllowedHosts` to the chosen public DNS name. Public plaintext HTTP remains rejected. A tunnel with SSH local port forwarding also remains suitable for a single operator.

Example endpoint settings in the deployed `appsettings.json` or environment equivalents use the following structure.

```json
{
  "AllowedHosts": "ark-manager.example.internal",
  "Manager": { "AllowRemote": true, "DataPath": "/var/lib/arkmanager" },
  "Kestrel": {
    "Endpoints": {
      "Admin": {
        "Url": "https://192.168.1.25:5443",
        "Certificate": { "Path": "/etc/arkmanager/tls.pfx" }
      }
    }
  }
}
```

Allow the web port only from the intended LAN or VPN. Keep RCON TCP access on the manager host. Open the game and query UDP ports according to the selected ARK profile and intended player access. [ASP.NET Core Kestrel configuration](https://learn.microsoft.com/aspnet/core/fundamentals/servers/kestrel/endpoints)

## Build a Linux release

```bash
dotnet publish src/ArkManager.Web -c Release -r linux-x64 --self-contained true -o artifacts/linux-x64
```


### firewalld

Set Manager__LinuxFirewallZone to an existing firewalld zone that should receive game traffic. Grant the manager account the required firewalld authorization through your host’s policy. **Allow game ports** adds a per-profile service for the game port, its adjacent UDP port, and the query port. **Remove game rule** removes the manager’s service and any matching active zone entries. A new service takes effect when you reload firewalld. The manager leaves the global reload to the operator. [firewalld service setup](https://firewalld.org/documentation/howto/add-a-service.html)
