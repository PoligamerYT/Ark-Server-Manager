# Architecture

`ArkManager.Web` hosts Blazor Interactive Server, authenticated minimal APIs, cookies and the background scheduler. Blazor sends render updates over SignalR. The UI refreshes live status every two seconds and leaves long-running operations to the server. `ArkManager.Core` owns the validated profile and INI models. `ArkManager.Infrastructure` owns host paths, SteamCMD, Workshop, process lifecycle, RCON, backups and persistence.

## State and processes

Profiles reject stale revisions, and profile and schedule files use atomic JSON replacement and one host process holds a data-directory lease. The in-process operation gate allows one file-mutating or lifecycle operation per profile. SteamCMD uses one host-wide gate because its cache and login state are shared. The recurring scheduler claims each due time before it runs and advances to the next future interval. An interrupted job is reported at startup. The most recent activity is buffered in memory and recorded in a bounded per-profile log.

Server installations must be in a configured root. Profile paths cannot overlap. The manager chooses a fixed native executable relative to an installation. It starts processes through .NET argument lists and verifies executable paths when locating an existing process. It leaves the ARK process running when the web host exits. The next instance discovers it again. Game RCON stays on the loopback address. The manager needs the same OS account or privileges as the ARK process for adoption and inspection.

The INI editor checks the file version observed at load time before writing. Scalar edits preserve unrelated lines. UE4 arrays and custom data can be edited in the raw file. Backup and restore require a quiescent profile. Restoration extracts and validates into a staging tree, retains the previous save directory and then replaces the live tree. A restore journal lets subsequent manager operations roll back an interrupted directory swap.

## Authorization

The administrator password is hashed using ASP.NET Core Identity. Authenticated mutations require a CSRF token for HTTP APIs. The UI uses authenticated Blazor circuits, short periodic session checks and authenticated form posts. Kestrel listens on all local interfaces by default. HTTP is accepted only from loopback, private, link-local, or carrier-grade NAT clients using a local host name or address. Public HTTP is rejected; HTTPS from other addresses requires the explicit `AllowRemote` setting. `AllowLocalNetwork=false` restores loopback-only access. The service account owns configuration and game files. ASE stores game passwords in the game INIs. Restrict OS access to those files and the backup directory. Store certificates and host secret configuration outside the distribution.

## HTTP API

Use the authentication cookie from `POST /session/login`. The login form at `GET /login` supplies its required antiforgery token. For API writes, request `GET /api/token` and send its token in the `RequestVerificationToken` header while keeping the matching cookies.

| Path | Methods and behavior |
| --- | --- |
| `/api/steamcmd`, `/api/steamcmd/setup` | GET detection, POST bootstrap from Valve |
| `/api/profiles` | GET list, POST create or save profile |
| `/api/profiles/import` | POST legacy JSON and an optional installation directory override |
| `/api/profiles/{id}/export` | GET the profile JSON |
| `/api/profiles/{id}` | DELETE remove the profile record |
| `/api/tekwrapper/upstream-release` | GET cached official TEKWrapper release metadata; `force=true` bypasses the cache |
| `/api/profiles/{id}/tekwrapper/install` | POST a stable version after the official asset hash and stopped-profile checks |
| `/api/profiles/{id}/tekwrapper/rollback`, `/uninstall`, `/recover` | POST a manager-owned previous version, restore the original native layout, or recover a durable interrupted transaction |
| `/api/profiles/{id}/status`, `/query`, `/installation`, `/activity`, `/log`, `/backups` | GET profile status and operational data |
| `/api/profiles/{id}/ini/{kind}` | GET and PUT with the original version and edited text |
| `/api/profiles/{id}/operations/{operation}` | POST background operation, optional `argument` for a backup name or announcement |
| `/api/profiles/{id}/console` | POST a JSON command for a running server |
| `/api/profiles/{id}/schedules` | GET jobs and POST a recurrence |
| `/api/profiles/{id}/schedules/{job}` | DELETE a recurrence |



