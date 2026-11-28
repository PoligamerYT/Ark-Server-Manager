#!/usr/bin/env bash
set -euo pipefail
repo=PoligamerYT/Ark-Server-Manager
root=/opt/arkmanager-web
data=/var/lib/arkmanager-web
service=arkmanager-web.service
command=${ARK_MANAGER_ACTION:-install}
firewall_port=5080/tcp
step_index=0
step_total=10
current_step=""
generated_password=0
interactive=0
if [[ -t 1 && -t 2 && -z ${CI:-} && -z ${GITHUB_ACTIONS:-} && ${ARK_MANAGER_NONINTERACTIVE:-0} != 1 ]]; then
    interactive=1
fi
c_reset= c_bold= c_dim= c_red= c_green= c_yellow= c_cyan=
if [[ -t 1 && -z ${NO_COLOR+x} && ${TERM:-} != dumb ]]; then
    c_reset=$'\033[0m'; c_bold=$'\033[1m'; c_dim=$'\033[2m'
    c_red=$'\033[31m'; c_green=$'\033[32m'; c_yellow=$'\033[33m'; c_cyan=$'\033[36m'
fi
unicode=0
if [[ $(locale charmap 2>/dev/null || true) == UTF-8* ]]; then unicode=1; fi
if ((unicode)); then
    sym_ok="✓"; sym_warn="!"; sym_error="×"; sym_info="•"
else
    sym_ok="OK"; sym_warn="WARN"; sym_error="ERROR"; sym_info="*"
fi

timestamp() { date '+%H:%M:%S'; }
info() { printf '%s%s INFO%s  %s\n' "$c_cyan" "$(timestamp)" "$c_reset" "$*"; }
warn() { printf '%s%s %s%s  %s\n' "$c_yellow" "$(timestamp)" "$sym_warn" "$c_reset" "$*" >&2; }
detail() { printf '         %s%s%s %s\n' "$c_dim" "$sym_info" "$c_reset" "$*"; }
step_begin() {
    step_index=$((step_index + 1))
    current_step=$1
    printf '\n%s%s%s %s[%d/%d]%s %s%s%s\n' "$c_cyan" "$(timestamp)" "$c_reset" \
        "$c_bold" "$step_index" "$step_total" "$c_reset" "$c_bold" "$1" "$c_reset"
}
step_complete() {
    printf '         %s%s%s %s\n' "$c_green" "$sym_ok" "$c_reset" "${1:-Complete}"
}
step_failed() {
    printf '         %s%s%s %s\n' "$c_red" "$sym_error" "$c_reset" "${1:-Failed}" >&2
}
fail() {
    step_failed "$1"
    printf '\n%s%s Installation stopped at step [%d/%d]: %s%s\n' "$c_red" "$c_bold" \
        "$step_index" "$step_total" "$current_step" "$c_reset" >&2
    exit 1
}
on_error() {
    local code=$1
    step_failed "Unexpected command failure (exit $code)."
    printf '%s%s Review the previous command output and retry.%s\n' "$c_red" "$c_bold" "$c_reset" >&2
    exit "$code"
}
trap 'on_error $?' ERR

print_banner() {
    printf '\n%s%s' "$c_cyan" "$c_bold"
    if ((unicode)); then
        cat <<'BANNER'
╔════════════════════════════════════════════════════════════╗
║          ARK SERVER MANAGER WEB  ·  NATIVE INSTALLER       ║
╚════════════════════════════════════════════════════════════╝
BANNER
    else
        cat <<'BANNER'
+============================================================+
|          ARK SERVER MANAGER WEB  -  NATIVE INSTALLER       |
+============================================================+
BANNER
    fi
    printf '%s\n' "$c_reset"
}

network_addresses() {
    if command -v hostname >/dev/null; then
        for address in $(hostname -I 2>/dev/null || true); do
            [[ $address == *:* ]] && continue
            printf '%s\n' "$address"
        done
    fi
}

open_firewall() {
    if command -v firewall-cmd >/dev/null && firewall-cmd --state >/dev/null 2>&1; then
        "${elevated[@]}" firewall-cmd --permanent --add-port="$firewall_port" >/dev/null
        "${elevated[@]}" firewall-cmd --reload >/dev/null
    fi
    if command -v ufw >/dev/null && ufw status 2>/dev/null | grep -q '^Status: active'; then
        "${elevated[@]}" ufw allow "$firewall_port" >/dev/null
    fi
}

close_firewall() {
    if command -v firewall-cmd >/dev/null && firewall-cmd --state >/dev/null 2>&1; then
        "${elevated[@]}" firewall-cmd --permanent --remove-port="$firewall_port" >/dev/null || true
        "${elevated[@]}" firewall-cmd --reload >/dev/null || true
    fi
    if command -v ufw >/dev/null && ufw status 2>/dev/null | grep -q '^Status: active'; then
        "${elevated[@]}" ufw delete allow "$firewall_port" >/dev/null || true
    fi
}

print_summary() {
    local installed_version=$1 service_state=$2 password="" network_urls=() address
    if ((generated_password && interactive)); then
        password=$("${elevated[@]}" cat "$data/bootstrap-password" 2>/dev/null || true)
        password=${password//$'\r'/}
        password=${password//$'\n'/}
    fi
    mapfile -t network_urls < <(network_addresses)
    printf '\n%s%s' "$c_green" "$c_bold"
    if ((unicode)); then
        printf '╔════════════════════════════════════════════════════════════╗\n'
        printf '║             INSTALLATION COMPLETED SUCCESSFULLY            ║\n'
        printf '╚════════════════════════════════════════════════════════════╝\n'
    else
        printf '+============================================================+\n'
        printf '|             INSTALLATION COMPLETED SUCCESSFULLY            |\n'
        printf '+============================================================+\n'
    fi
    printf '%s\n' "$c_reset"
    printf '  %-20s %s\n' 'Application:' 'ARK Server Manager Web'
    printf '  %-20s %s\n' 'Version:' "$installed_version"
    printf '  %-20s %s\n' 'Platform:' "Linux $rid"
    printf '  %-20s %s\n' 'Install directory:' "$root"
    printf '  %-20s %s\n' 'Service:' "$service"
    printf '  %-20s %s\n' 'Service status:' "$service_state"
    printf '  %-20s %s\n' 'Web: local:' 'http://127.0.0.1:5080'
    if ((${#network_urls[@]})); then
        for address in "${network_urls[@]}"; do
            printf '  %-20s %s\n' 'Web: network:' "http://$address:5080"
        done
    fi
    printf '\n  %sADMINISTRATOR CREDENTIALS%s\n' "$c_bold" "$c_reset"
    printf '  %-20s %s\n' 'Username:' 'admin'
    if [[ -n $password ]]; then
        printf '  %-20s %s%s%s\n' 'Password:' "$c_yellow$c_bold" "$password" "$c_reset"
        printf '  %sSave this password securely. It will not be shown again by upgrades.%s\n' "$c_yellow" "$c_reset"
    elif ((generated_password)); then
        printf '  %-20s %s\n' 'Password:' 'Generated; hidden because output is non-interactive.'
    else
        printf '  %-20s %s\n' 'Password:' 'Existing credentials retained; password not displayed.'
    fi
    printf '  %-20s %s\n' 'Credential file:' "$data/bootstrap-password (root/service protected)"
    printf '\n  %sSERVICE COMMANDS%s\n' "$c_bold" "$c_reset"
    printf '  %-20s %s\n' 'Status:' "sudo systemctl status $service"
    printf '  %-20s %s\n' 'Restart:' "sudo systemctl restart $service"
    printf '  %-20s %s\n' 'Stop:' "sudo systemctl stop $service"
    printf '  %-20s %s\n' 'Logs:' "sudo journalctl -u $service -f"
    printf '  %-20s %s\n' 'Repository:' "https://github.com/$repo"
    printf '\n'
}

print_banner

if [[ $command == uninstall ]]; then
    step_total=3
    [[ ${ARK_MANAGER_CONFIRM_UNINSTALL:-} == yes ]] || fail 'Set ARK_MANAGER_CONFIRM_UNINSTALL=yes to remove the service and panel files.'
    step_begin 'Checking privileges and stopping the service'
    [[ $EUID == 0 ]] && elevated=() || { command -v sudo >/dev/null || fail 'sudo is required.'; elevated=(sudo); }
    if "${elevated[@]}" systemctl cat "$service" >/dev/null 2>&1; then
        "${elevated[@]}" systemctl disable --now "$service"
        detail "Stopped and disabled $service."
    else
        detail "Service $service is not registered."
    fi
    step_complete
    step_begin 'Removing application binaries and service registration'
    "${elevated[@]}" rm -f -- "/etc/systemd/system/$service"
    "${elevated[@]}" rm -rf -- "$root"
    "${elevated[@]}" systemctl daemon-reload
    step_complete
    step_begin 'Removing the local-network firewall rule'
    close_firewall
    step_complete
    printf '\n%s%s Uninstallation completed. Persistent data was retained at %s%s\n' "$c_green" "$c_bold" "$data" "$c_reset"
    exit
fi
[[ $command == install ]] || fail 'Use install or uninstall.'

step_begin 'Checking Linux compatibility and prerequisites'
os_name=$(uname -s)
[[ $os_name == Linux ]] || fail 'Use this installer on Linux.'
arch=$(uname -m)
case $arch in
    x86_64) rid=linux-x64;;
    aarch64|arm64) rid=linux-arm64;;
    *) fail "Unsupported CPU architecture: $arch";;
esac
detail "Operating system: Linux ($arch)"
detail "Release platform: $rid"
for tool in curl python3 sha256sum tar systemctl; do
    command -v "$tool" >/dev/null || fail "Missing dependency: $tool"
    detail "Found required tool: $tool"
done
[[ -d /run/systemd/system ]] || fail 'This installer needs a running systemd. See the manual installation instructions.'
detail 'systemd is running.'
step_complete

step_begin 'Checking administrator permissions'
if [[ $EUID == 0 ]]; then
    elevated=()
    detail 'Running as root.'
else
    command -v sudo >/dev/null || fail 'sudo is required for the native service installation.'
    if ((interactive)); then
        info 'Elevated permission will be requested through sudo when needed.'
    fi
    elevated=(sudo)
fi
step_complete

tmp=$(mktemp -d)
trap 'rm -rf -- "$tmp"' EXIT
step_begin 'Connecting to GitHub Releases'
detail "Repository: $repo"
auth=()
if [[ -n ${ARK_MANAGER_GITHUB_TOKEN:-} ]]; then
    [[ $ARK_MANAGER_GITHUB_TOKEN =~ ^[A-Za-z0-9_.-]+$ ]] || fail 'Invalid GitHub token format.'
    printf 'header = "Authorization: Bearer %s"\n' "$ARK_MANAGER_GITHUB_TOKEN" > "$tmp/auth"
    auth=(--config "$tmp/auth")
    detail 'Using an authenticated GitHub request.'
else
    detail 'Using public GitHub release discovery.'
fi
release=latest
if [[ -n ${ARK_MANAGER_VERSION:-} ]]; then
    [[ $ARK_MANAGER_VERSION =~ ^[0-9]+\.[0-9]+\.[0-9]+$ ]] || fail 'Use a three-part stable version.'
    release=tags/v$ARK_MANAGER_VERSION
    detail "Requested stable version: $ARK_MANAGER_VERSION"
else
    detail 'Requested channel: latest stable release'
fi
asset=ark-manager-web-$rid.tar.gz
detail "Package: $asset"
curl "${auth[@]}" --proto '=https' --fail --silent --show-error --max-time 30 "https://api.github.com/repos/$repo/releases/$release" > "$tmp/release.json"
mapfile -t manifest < <(python3 - "$tmp/release.json" "$repo" "$asset" <<'PY'
import json, re, sys
with open(sys.argv[1], encoding='utf8') as f:
    release = json.load(f)
tag = release.get('tag_name', '')
if release.get('draft') or release.get('prerelease') or not re.fullmatch(r'v[0-9]+\.[0-9]+\.[0-9]+',tag):
    sys.exit('No eligible stable release.')
asset, = [a for a in release['assets'] if a['name']==sys.argv[3]]
url = 'https://github.com/'+sys.argv[2]+'/releases/download/'+tag+'/'+sys.argv[3]
if asset.get('browser_download_url') != url or not re.fullmatch(r'sha256:[a-fA-F0-9]{64}',asset.get('digest') or ''):
    sys.exit('GitHub did not supply a verified platform asset.')
print(tag[1:]); print(url); print(asset['digest'][7:].lower()); print(int(asset['id']))
PY
)
[[ ${#manifest[@]} == 4 ]] || fail 'No published release for this platform.'
version=${manifest[0]}
detail "Resolved release: v$version"
step_complete

if "${elevated[@]}" test -x "$root/releases/active/ArkManager.Web"; then
    installation_action=upgrade
    installed=$(curl -fsS --max-time 3 http://127.0.0.1:5080/health | python3 -c 'import json,sys;print(json.load(sys.stdin)["version"])' || true)
    if [[ $installed == "$version" ]]; then
        open_firewall
        service_state=$("${elevated[@]}" systemctl is-active "$service" 2>/dev/null || true)
        print_summary "$version" "${service_state:-unknown}"
        exit
    fi
else
    installation_action=fresh
fi
detail "Installation action: $installation_action"

step_begin 'Downloading the application package'
download=${manifest[1]}
download_options=()
if ((${#auth[@]})); then
    download="https://api.github.com/repos/$repo/releases/assets/${manifest[3]}"
    download_options=("${auth[@]}" --header 'Accept: application/octet-stream')
fi
if ((interactive)); then
    download_options+=(--progress-bar)
else
    download_options+=(--silent --show-error)
fi
download_started=$(date +%s)
detail "Downloading self-contained package for $rid..."
curl "${download_options[@]}" --proto '=https' --proto-redir '=https' --fail --location --max-time 300 --max-filesize 300000000 "$download" -o "$tmp/package.tar.gz"
download_seconds=$(( $(date +%s) - download_started ))
download_bytes=$(stat -c '%s' "$tmp/package.tar.gz")
detail "Downloaded $(numfmt --to=iec-i --suffix=B "$download_bytes" 2>/dev/null || printf '%s bytes' "$download_bytes") in ${download_seconds}s."
step_complete

step_begin 'Verifying package integrity'
detail 'Comparing SHA-256 with the GitHub release digest.'
printf '%s  %s\n' "${manifest[2]}" "$tmp/package.tar.gz" | sha256sum --check --status
detail "SHA-256 verified: ${manifest[2]}"
step_complete

step_begin 'Extracting and validating release files'
mkdir "$tmp/files"
tar -tf "$tmp/package.tar.gz" > "$tmp/names"
tar -tvf "$tmp/package.tar.gz" > "$tmp/entries"
if grep -Eq '(^/|(^|/)\.\.(/|$)|\\)' "$tmp/names" || grep -Eq '^[^d-]' "$tmp/entries"; then
    fail 'Release archive contains an unsafe entry.'
fi
tar --no-same-owner --no-same-permissions -xzf "$tmp/package.tar.gz" -C "$tmp/files"
[[ -x $tmp/files/ArkManager.Web && -x $tmp/files/supervisor/ArkManager.Supervisor ]] || fail 'Incomplete release package.'
detail "Archive entries: $(wc -l < "$tmp/names")"
detail 'Archive paths and executable files validated.'
step_complete

step_begin 'Creating directories, service account and credentials'
if ! id arkmanager-web >/dev/null 2>&1; then "${elevated[@]}" useradd --system --home-dir "$data" --shell /usr/sbin/nologin arkmanager-web; fi
detail 'Service account: arkmanager-web'
"${elevated[@]}" install -d -m 0755 "$root" "$root/supervisor"
"${elevated[@]}" install -d -m 0700 -o arkmanager-web -g arkmanager-web "$root/releases" "$data"
if ! "${elevated[@]}" test -e "$data/bootstrap-password"; then
    python3 -c 'import secrets;print(secrets.token_urlsafe(27))' > "$tmp/password"
    "${elevated[@]}" install -m 0600 -o arkmanager-web -g arkmanager-web "$tmp/password" "$data/bootstrap-password"
    generated_password=1
    detail 'Generated new administrator credentials in the protected data directory.'
else
    detail 'Retained the existing administrator credentials.'
fi
if ((${#auth[@]})); then
    printf '%s' "$ARK_MANAGER_GITHUB_TOKEN" > "$tmp/token"
    "${elevated[@]}" install -m 0600 -o arkmanager-web -g arkmanager-web "$tmp/token" "$data/github-release-token"
fi
if [[ ! -x $root/supervisor/ArkManager.Supervisor ]]; then
    "${elevated[@]}" cp -a "$tmp/files/supervisor/." "$root/supervisor/"
fi
detail "Application directory: $root"
detail "Persistent data directory: $data"

if "${elevated[@]}" test -e "$root/releases/active"; then
    target=$root/releases/active.staged
    "${elevated[@]}" test ! -e "$target"
else
    target=$root/releases/active
fi
package_dir=$("${elevated[@]}" mktemp -d "$root/install.XXXXXXXX")
"${elevated[@]}" cp -a "$tmp/files/." "$package_dir/"
if [[ $target == *.staged ]]; then
    printf '%s' "$version" | "${elevated[@]}" tee "$package_dir/.ark-update-version" >/dev/null
fi
"${elevated[@]}" chown -R arkmanager-web:arkmanager-web "$package_dir"
"${elevated[@]}" mv -T --no-clobber -- "$package_dir" "$target"
if "${elevated[@]}" test -e "$package_dir"; then fail 'Another installation attempt created the destination.'; fi
if [[ $target == *.staged ]]; then
    printf '{"phase":"Upgrade","version":"%s","at":"%s"}\n' "$version" "$(date -u +%FT%TZ)" > "$tmp/request"
    "${elevated[@]}" install -o arkmanager-web -g arkmanager-web -m 0600 "$tmp/request" "$root/releases/update-request.json"
fi

step_complete

step_begin 'Configuring and installing the systemd service'
cat > "$tmp/service" <<'UNIT'
[Unit]
Description=ARK Server Manager Web
After=network.target
[Service]
User=arkmanager-web
Group=arkmanager-web
WorkingDirectory=/opt/arkmanager-web/supervisor
ExecStart=/opt/arkmanager-web/supervisor/ArkManager.Supervisor /opt/arkmanager-web/releases /var/lib/arkmanager-web 5080
Restart=on-failure
RestartSec=5
KillMode=process
NoNewPrivileges=true
UMask=0077
[Install]
WantedBy=multi-user.target
UNIT
"${elevated[@]}" install -m 0644 "$tmp/service" "/etc/systemd/system/$service"
"${elevated[@]}" systemctl daemon-reload
"${elevated[@]}" systemctl enable "$service"
detail "Enabled $service for automatic startup."
step_complete

step_begin 'Starting the application and configuring local-network access'
"${elevated[@]}" systemctl restart "$service"
open_firewall
detail 'Panel bound to all local interfaces; private/link-local HTTP access is enabled.'
detail 'Applied TCP 5080 to an active firewalld or UFW configuration when present.'
step_complete

step_begin 'Verifying service health and installed version'
for ((i=0; i<50; i++)); do
    if curl -fs --max-time 2 http://127.0.0.1:5080/health | grep -Fq "\"version\":\"$version\""; then
        step_complete "Healthy: version $version responds on /health."
        service_state=$("${elevated[@]}" systemctl is-active "$service" 2>/dev/null || true)
        print_summary "$version" "${service_state:-unknown}"
        exit
    fi
    sleep 1
done
"${elevated[@]}" systemctl status --no-pager --full "$service" >&2 || true
fail "The expected version did not become ready. Check journalctl -u $service and the update history."
