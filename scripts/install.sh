#!/usr/bin/env bash
set -euo pipefail
repo=PoligamerYT/Ark-Server-Manager
root=/opt/arkmanager-web
data=/var/lib/arkmanager-web
service=arkmanager-web.service
command=${ARK_MANAGER_ACTION:-install}

[[ $(uname -s) == Linux ]] || { echo 'Use this installer on Linux.' >&2; exit 1; }
case $(uname -m) in x86_64) rid=linux-x64;; aarch64|arm64) rid=linux-arm64;; *) echo 'Unsupported CPU architecture.' >&2; exit 1;; esac
for tool in curl python3 sha256sum tar systemctl; do command -v "$tool" >/dev/null || { echo "Missing dependency: $tool" >&2; exit 1; }; done
[[ -d /run/systemd/system ]] || { echo 'This installer needs a running systemd. See the manual installation instructions.' >&2; exit 1; }
[[ $EUID == 0 ]] && elevated=() || { command -v sudo >/dev/null; elevated=(sudo); }

if [[ $command == uninstall ]]; then
    [[ ${ARK_MANAGER_CONFIRM_UNINSTALL:-} == yes ]] || { echo 'Set ARK_MANAGER_CONFIRM_UNINSTALL=yes to remove the service and panel files.' >&2; exit 1; }
    "${elevated[@]}" systemctl disable --now "$service"
    "${elevated[@]}" rm -f -- "/etc/systemd/system/$service"
    "${elevated[@]}" rm -rf -- "$root"
    "${elevated[@]}" systemctl daemon-reload
    printf 'Persistent data retained at %s\n' "$data"
    exit
fi
[[ $command == install ]] || { echo 'Use install or uninstall.' >&2; exit 1; }

tmp=$(mktemp -d)
trap 'rm -rf -- "$tmp"' EXIT
auth=()
if [[ -n ${ARK_MANAGER_GITHUB_TOKEN:-} ]]; then
    [[ $ARK_MANAGER_GITHUB_TOKEN =~ ^[A-Za-z0-9_.-]+$ ]] || { echo 'Invalid GitHub token format.' >&2; exit 1; }
    printf 'header = "Authorization: Bearer %s"\n' "$ARK_MANAGER_GITHUB_TOKEN" > "$tmp/auth"
    auth=(--config "$tmp/auth")
fi
release=latest
if [[ -n ${ARK_MANAGER_VERSION:-} ]]; then
    [[ $ARK_MANAGER_VERSION =~ ^[0-9]+\.[0-9]+\.[0-9]+$ ]] || { echo 'Use a three-part stable version.' >&2; exit 1; }
    release=tags/v$ARK_MANAGER_VERSION
fi
asset=ark-manager-web-$rid.tar.gz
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
[[ ${#manifest[@]} == 4 ]] || { echo 'No published release for this platform.' >&2; exit 1; }
version=${manifest[0]}

if "${elevated[@]}" test -x "$root/releases/active/ArkManager.Web"; then
    installed=$(curl -fsS --max-time 3 http://127.0.0.1:5080/health | python3 -c 'import json,sys;print(json.load(sys.stdin)["version"])' || true)
    if [[ $installed == "$version" ]]; then echo "Already running $version at http://127.0.0.1:5080"; exit; fi
fi
download=${manifest[1]}
download_options=()
if ((${#auth[@]})); then
    download="https://api.github.com/repos/$repo/releases/assets/${manifest[3]}"
    download_options=("${auth[@]}" --header 'Accept: application/octet-stream')
fi
curl "${download_options[@]}" --proto '=https' --proto-redir '=https' --fail --silent --show-error --location --max-time 300 --max-filesize 300000000 "$download" -o "$tmp/package.tar.gz"
printf '%s  %s\n' "${manifest[2]}" "$tmp/package.tar.gz" | sha256sum --check --status
mkdir "$tmp/files"
tar -tf "$tmp/package.tar.gz" > "$tmp/names"
tar -tvf "$tmp/package.tar.gz" > "$tmp/entries"
if grep -Eq '(^/|(^|/)\.\.(/|$)|\\)' "$tmp/names" || grep -Eq '^[^d-]' "$tmp/entries"; then
    echo 'Release archive contains an unsafe entry.' >&2; exit 1
fi
tar --no-same-owner --no-same-permissions -xzf "$tmp/package.tar.gz" -C "$tmp/files"
[[ -x $tmp/files/ArkManager.Web && -x $tmp/files/supervisor/ArkManager.Supervisor ]] || { echo 'Incomplete release package.' >&2; exit 1; }

if ! id arkmanager-web >/dev/null 2>&1; then "${elevated[@]}" useradd --system --home-dir "$data" --shell /usr/sbin/nologin arkmanager-web; fi
"${elevated[@]}" install -d -m 0755 "$root" "$root/supervisor"
"${elevated[@]}" install -d -m 0700 -o arkmanager-web -g arkmanager-web "$root/releases" "$data"
if ! "${elevated[@]}" test -e "$data/bootstrap-password"; then
    python3 -c 'import secrets;print(secrets.token_urlsafe(27))' > "$tmp/password"
    "${elevated[@]}" install -m 0600 -o arkmanager-web -g arkmanager-web "$tmp/password" "$data/bootstrap-password"
fi
if ((${#auth[@]})); then
    printf '%s' "$ARK_MANAGER_GITHUB_TOKEN" > "$tmp/token"
    "${elevated[@]}" install -m 0600 -o arkmanager-web -g arkmanager-web "$tmp/token" "$data/github-release-token"
fi
if [[ ! -x $root/supervisor/ArkManager.Supervisor ]]; then
    "${elevated[@]}" cp -a "$tmp/files/supervisor/." "$root/supervisor/"
fi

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
if "${elevated[@]}" test -e "$package_dir"; then echo 'Another installation attempt created the destination.' >&2; exit 1; fi
if [[ $target == *.staged ]]; then
    printf '{"phase":"Upgrade","version":"%s","at":"%s"}\n' "$version" "$(date -u +%FT%TZ)" > "$tmp/request"
    "${elevated[@]}" install -o arkmanager-web -g arkmanager-web -m 0600 "$tmp/request" "$root/releases/update-request.json"
fi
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
"${elevated[@]}" systemctl restart "$service"
for ((i=0; i<50; i++)); do
    if curl -fs --max-time 2 http://127.0.0.1:5080/health | grep -Fq "\"version\":\"$version\""; then
        printf 'ARK Server Manager %s is available at http://127.0.0.1:5080\n' "$version"
        printf 'Initial password file (administrator access required): %s/bootstrap-password\n' "$data"
        printf 'Service logs: journalctl -u %s\n' "$service"
        exit
    fi
    sleep 1
done
echo "The expected version did not become ready. Check journalctl -u $service and the update history." >&2
"${elevated[@]}" systemctl status --no-pager --full "$service" >&2 || true
exit 1
