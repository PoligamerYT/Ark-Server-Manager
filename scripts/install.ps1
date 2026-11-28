[CmdletBinding()]
param([string]$Version = $env:ARK_MANAGER_VERSION, [switch]$Uninstall, [switch]$ConfirmRemoval)

$ErrorActionPreference = 'Stop'
if ($env:OS -ne 'Windows_NT') { throw 'Use this installer on Windows.' }
$repo = 'PoligamerYT/Ark-Server-Manager'
$source = "https://raw.githubusercontent.com/$repo/main/scripts/install.ps1"
$root = Join-Path $env:ProgramData 'ArkManagerWeb'
$data = Join-Path $env:ProgramData 'ArkManagerWebData'
$service = 'ArkManagerWeb'
$principal = New-Object Security.Principal.WindowsPrincipal([Security.Principal.WindowsIdentity]::GetCurrent())
if ($Version -and $Version -notmatch '^\d+\.\d+\.\d+$') { throw 'Use a three-part stable version.' }
if (!$principal.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)) {
    if ($Uninstall) { throw 'Run the explicit uninstall command in an elevated PowerShell session.' }
    if ($env:ARK_MANAGER_GITHUB_TOKEN) { throw 'Run the authenticated installer command from an elevated PowerShell session.' }
    $command = "`$env:ARK_MANAGER_VERSION = '$Version'; Invoke-RestMethod '$source' | Invoke-Expression"
    $encoded = [Convert]::ToBase64String([Text.Encoding]::Unicode.GetBytes($command))
    $elevated = Start-Process -FilePath (Join-Path $env:WINDIR 'System32/WindowsPowerShell/v1.0/powershell.exe') -ArgumentList '-NoProfile','-EncodedCommand',$encoded -Verb RunAs -PassThru -Wait
    if ($elevated.ExitCode) { throw 'The elevated installation did not succeed.' }
    return
}

function Run-Sc([string[]]$Arguments) {
    & sc.exe @Arguments
    if ($LASTEXITCODE -ne 0) { throw 'Windows Service configuration failed.' }
}

function Check-RealDirectory([string]$Path) {
    for ($item = Get-Item -LiteralPath $Path -Force -ErrorAction SilentlyContinue; $item; $item = $item.Parent) {
        if ($item -isnot [IO.DirectoryInfo] -or ($item.Attributes -band [IO.FileAttributes]::ReparsePoint)) {
            throw 'The native installation requires directories without junctions or symbolic links.'
        }
    }
}

Check-RealDirectory $root
Check-RealDirectory $data
$supervisor = Join-Path $root 'supervisor/ArkManager.Supervisor.exe'
$binaryPath = '"{0}" "{1}" "{2}" 5080' -f $supervisor,(Join-Path $root 'releases'),$data
$registered = Get-CimInstance Win32_Service -Filter "Name='$service'"
if ($registered -and $registered.PathName -ne $binaryPath) {
    throw 'A different Windows service already uses the ArkManagerWeb name.'
}
if ($Uninstall) {
    if (!$ConfirmRemoval) { throw 'Use -Uninstall -ConfirmRemoval to remove the service and panel files.' }
    if (Get-Service -Name $service -ErrorAction SilentlyContinue) { Stop-Service -Name $service; Run-Sc @('delete',$service) }
    if (Test-Path -LiteralPath $root) {
        $resolved = (Resolve-Path -LiteralPath $root).ProviderPath
        $expected = [IO.Path]::GetFullPath((Join-Path $env:ProgramData 'ArkManagerWeb'))
        if ($resolved -ne $expected) { throw 'Unexpected panel directory.' }
        [IO.Directory]::Move($resolved, "$expected.removed-$([Guid]::NewGuid().ToString('N'))")
    }
    Write-Output "Persistent data retained at $data. Panel binaries were moved to a sibling recovery directory."
    return
}

$arch = if ($env:PROCESSOR_ARCHITEW6432) { $env:PROCESSOR_ARCHITEW6432 } else { $env:PROCESSOR_ARCHITECTURE }
$rid = switch ($arch) { 'AMD64' { 'win-x64' } 'ARM64' { 'win-arm64' } default { throw 'Unsupported CPU architecture.' } }
$endpoint = if ($Version) { "tags/v$Version" } else { 'latest' }
$headers = @{ 'User-Agent' = 'ArkManagerWeb-Installer'; Accept = 'application/vnd.github+json' }
if ($env:ARK_MANAGER_GITHUB_TOKEN) { $headers.Authorization = 'Bearer ' + $env:ARK_MANAGER_GITHUB_TOKEN }
$release = Invoke-RestMethod "https://api.github.com/repos/$repo/releases/$endpoint" -Headers $headers -TimeoutSec 30
if ($release.draft -or $release.prerelease -or $release.tag_name -notmatch '^v\d+\.\d+\.\d+$') { throw 'No eligible stable release.' }
$targetVersion = $release.tag_name.Substring(1)
$assetName = "ark-manager-web-$rid.zip"
$asset = @($release.assets | Where-Object name -eq $assetName)
$assetUrl = "https://github.com/$repo/releases/download/$($release.tag_name)/$assetName"
if ($asset.Count -ne 1 -or $asset[0].browser_download_url -cne $assetUrl -or $asset[0].digest -notmatch '^sha256:[a-fA-F0-9]{64}$') {
    throw 'GitHub did not supply a verified package for this platform.'
}
$active = Join-Path $root 'releases/active'
$serviceAccount = "NT SERVICE\$service"
if (Test-Path -LiteralPath (Join-Path $active 'ArkManager.Web.dll')) {
    $installed = [Reflection.AssemblyName]::GetAssemblyName((Join-Path $active 'ArkManager.Web.dll')).Version
    if ($installed.ToString(3) -eq $targetVersion -and $registered.State -eq 'Running') {
        $healthy = try { (Invoke-RestMethod 'http://127.0.0.1:5080/health' -TimeoutSec 2).version -eq $targetVersion } catch { $false }
        if (!$healthy) { throw 'The installed service is running but the expected panel is unavailable. Check the Application event log.' }
        Write-Output "Already installed $targetVersion. Open http://127.0.0.1:5080"
        return
    }
    if ($installed -gt ([version]"$targetVersion.0")) { throw 'Use the panel rollback action to return to an earlier release.' }
}

$tmp = Join-Path ([IO.Path]::GetTempPath()) ('ark-manager-install-' + [Guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $tmp | Out-Null
try {
    $zip = Join-Path $tmp $assetName
    if ($env:ARK_MANAGER_GITHUB_TOKEN) {
        if ([string]$asset[0].id -notmatch '^\d+$') { throw 'Invalid GitHub asset ID.' }
        Add-Type -AssemblyName System.Net.Http
        $handler = New-Object System.Net.Http.HttpClientHandler
        $handler.AllowAutoRedirect = $false
        $client = New-Object System.Net.Http.HttpClient($handler)
        $client.Timeout = [TimeSpan]::FromMinutes(5)
        try {
            $client.DefaultRequestHeaders.Add('User-Agent', 'ArkManagerWeb-Installer')
            $client.DefaultRequestHeaders.Add('Accept', 'application/octet-stream')
            $client.DefaultRequestHeaders.Add('Authorization', $headers.Authorization)
            $response = $client.GetAsync("https://api.github.com/repos/$repo/releases/assets/$($asset[0].id)",
                [System.Net.Http.HttpCompletionOption]::ResponseHeadersRead).GetAwaiter().GetResult()
            try {
                if ([int]$response.StatusCode -in 301,302,303,307,308) {
                    $location = $response.Headers.Location
                    if (!$location -or !$location.IsAbsoluteUri -or $location.Scheme -ne 'https' -or $location.UserInfo -or
                        $location.Host -notin 'release-assets.githubusercontent.com','objects.githubusercontent.com') {
                        throw 'Unexpected GitHub download redirect.'
                    }
                    Invoke-WebRequest -UseBasicParsing -Uri $location -OutFile $zip -TimeoutSec 300
                } else {
                    [void]$response.EnsureSuccessStatusCode()
                    $archiveStream = [IO.File]::Create($zip)
                    try { $response.Content.CopyToAsync($archiveStream).GetAwaiter().GetResult() } finally { $archiveStream.Dispose() }
                }
            } finally { $response.Dispose() }
        } finally { $client.Dispose() }
    } else { Invoke-WebRequest -UseBasicParsing -Uri $assetUrl -OutFile $zip -TimeoutSec 300 }
    if ((Get-FileHash -LiteralPath $zip -Algorithm SHA256).Hash -ne $asset[0].digest.Substring(7)) { throw 'Release checksum mismatch.' }
    Add-Type -AssemblyName System.IO.Compression.FileSystem
    $archive = [IO.Compression.ZipFile]::OpenRead($zip)
    try {
        [long]$size = 0
        foreach ($entry in $archive.Entries) {
            $size += $entry.Length
            if ($size -gt 800000000 -or $entry.FullName -match '(^[\\/]|:|(^|[\\/])\.\.([\\/]|$))' -or
                (($entry.ExternalAttributes -shr 16) -band 0xF000) -eq 0xA000 -or ($entry.ExternalAttributes -band 0x400)) {
                throw 'Unsafe release entry.'
            }
        }
    } finally { $archive.Dispose() }
    $files = Join-Path $tmp 'files'
    [IO.Compression.ZipFile]::ExtractToDirectory($zip, $files)
    if (!(Test-Path -LiteralPath (Join-Path $files 'ArkManager.Web.exe')) -or
        !(Test-Path -LiteralPath (Join-Path $files 'supervisor/ArkManager.Supervisor.exe')) -or
        [Reflection.AssemblyName]::GetAssemblyName((Join-Path $files 'ArkManager.Web.dll')).Version.ToString(3) -ne $targetVersion) {
        throw 'The release package is incomplete or has the wrong version.'
    }
    foreach ($dir in $root,$data,(Join-Path $root 'releases'),(Join-Path $root 'supervisor')) { New-Item -ItemType Directory -Force -Path $dir | Out-Null }
    if (!(Test-Path -LiteralPath $supervisor)) {
        Copy-Item -Path (Join-Path $files 'supervisor/*') -Destination (Split-Path -Parent $supervisor) -Recurse
    }
    if (!(Get-Service -Name $service -ErrorAction SilentlyContinue)) {
        New-Service -Name $service -BinaryPathName $binaryPath `
            -DisplayName 'ARK Server Manager Web' -StartupType Automatic | Out-Null
        Run-Sc @('config',$service,'obj=',$serviceAccount)
        Run-Sc @('failure',$service,'reset=','86400','actions=','restart/5000/restart/5000/none/0')
    }
    foreach ($path in $data,(Join-Path $root 'releases')) {
        & icacls.exe $path /inheritance:r /grant:r '*S-1-5-18:(OI)(CI)F' '*S-1-5-32-544:(OI)(CI)F' "$($serviceAccount):(OI)(CI)M" | Out-Null
        if ($LASTEXITCODE) { throw 'Could not restrict panel directory permissions.' }
    }
    $secret = Join-Path $data 'bootstrap-password'
    if ($env:ARK_MANAGER_GITHUB_TOKEN) { [IO.File]::WriteAllText((Join-Path $data 'github-release-token'), $env:ARK_MANAGER_GITHUB_TOKEN) }
    if (!(Test-Path -LiteralPath $secret)) {
        $bytes = New-Object byte[] 24
        $rng = [Security.Cryptography.RandomNumberGenerator]::Create()
        try { $rng.GetBytes($bytes) } finally { $rng.Dispose() }
        [IO.File]::WriteAllText($secret, [Convert]::ToBase64String($bytes))
    }
    if (Test-Path -LiteralPath $active) {
        $candidate = "$active.staged"
        if (Test-Path -LiteralPath $candidate) { throw 'A panel update is already staged.' }
        [IO.File]::WriteAllText((Join-Path $files '.ark-update-version'), $targetVersion)
    } else { $candidate = $active }
    [IO.Directory]::Move($files, $candidate)
    & icacls.exe $candidate /inheritance:e /grant:r "$($serviceAccount):(OI)(CI)M" /T /C | Out-Null
    if ($LASTEXITCODE) { throw 'Could not grant the service access to the release.' }
    if ($candidate -eq "$active.staged") {
        @{ phase='Upgrade'; version=$targetVersion; at=[DateTimeOffset]::UtcNow.ToString('o') } | ConvertTo-Json -Compress |
            Set-Content -LiteralPath (Join-Path $root 'releases/update-request.json') -Encoding utf8
    }
    if ((Get-Service $service).Status -eq 'Running') { Restart-Service $service } else { Start-Service $service }
    for ($index=0; $index -lt 55; $index++) {
        try {
            if ((Invoke-RestMethod 'http://127.0.0.1:5080/health' -TimeoutSec 2).version -eq $targetVersion) {
                Write-Output "ARK Server Manager $targetVersion is available at http://127.0.0.1:5080"
                Write-Output "Initial password file (administrator access required): $secret"
                return
            }
        } catch { }
        Start-Sleep -Seconds 1
    }
    throw 'The expected version did not become ready. Check the Windows Application event log and update history.'
} finally {
    if (Test-Path -LiteralPath $tmp) {
        $resolved = (Resolve-Path -LiteralPath $tmp).ProviderPath
        if ($resolved -eq [IO.Path]::GetFullPath($tmp) -and (Split-Path -Leaf $resolved) -match '^ark-manager-install-[a-f0-9]{32}$') {
            Remove-Item -LiteralPath $resolved -Recurse -Force
        }
    }
}
