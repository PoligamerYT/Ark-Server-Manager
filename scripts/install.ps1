[CmdletBinding()]
param([string]$Version = $env:ARK_MANAGER_VERSION, [switch]$Uninstall, [switch]$ConfirmRemoval)

$ErrorActionPreference = 'Stop'
$repo = 'PoligamerYT/Ark-Server-Manager'
$source = "https://raw.githubusercontent.com/$repo/main/scripts/install.ps1"
$root = Join-Path $env:ProgramData 'ArkManagerWeb'
$data = Join-Path $env:ProgramData 'ArkManagerWebData'
$service = 'ArkManagerWeb'
$firewallRule = 'ARK Server Manager Web (Private TCP 5080)'
$esc = [char]27
$script:UseColor = $false
$script:UseUnicode = $false
try {
    $script:UseColor = $null -eq $env:NO_COLOR -and !$env:CI -and !$env:GITHUB_ACTIONS -and
        ![Console]::IsOutputRedirected -and $Host.UI.SupportsVirtualTerminal
    $script:UseUnicode = ![Console]::IsOutputRedirected -and [Console]::OutputEncoding.CodePage -eq 65001
} catch { }
$script:Interactive = try {
    !$env:CI -and !$env:GITHUB_ACTIONS -and $env:ARK_MANAGER_NONINTERACTIVE -ne '1' -and
        [Environment]::UserInteractive -and ![Console]::IsOutputRedirected
} catch { $false }
$script:StepIndex = 0
$script:StepTotal = 10
if ($Uninstall) { $script:StepTotal = 3 }
$script:CurrentStep = ''
$script:GeneratedPassword = $false
$script:Style = @{
    Reset = if ($script:UseColor) { "$esc[0m" } else { '' }
    Bold = if ($script:UseColor) { "$esc[1m" } else { '' }
    Dim = if ($script:UseColor) { "$esc[2m" } else { '' }
    Red = if ($script:UseColor) { "$esc[31m" } else { '' }
    Green = if ($script:UseColor) { "$esc[32m" } else { '' }
    Yellow = if ($script:UseColor) { "$esc[33m" } else { '' }
    Cyan = if ($script:UseColor) { "$esc[36m" } else { '' }
}
$script:Symbols = if ($script:UseUnicode) {
    @{ Ok = '✓'; Warn = '!'; Error = '×'; Info = '•' }
} else {
    @{ Ok = 'OK'; Warn = 'WARN'; Error = 'ERROR'; Info = '*' }
}

function Write-Banner {
    Write-Output ''
    if ($script:UseUnicode) {
        Write-Output "$($Style.Cyan)$($Style.Bold)╔════════════════════════════════════════════════════════════╗$($Style.Reset)"
        Write-Output "$($Style.Cyan)$($Style.Bold)║          ARK SERVER MANAGER WEB  ·  NATIVE INSTALLER       ║$($Style.Reset)"
        Write-Output "$($Style.Cyan)$($Style.Bold)╚════════════════════════════════════════════════════════════╝$($Style.Reset)"
    } else {
        Write-Output "$($Style.Cyan)$($Style.Bold)+============================================================+$($Style.Reset)"
        Write-Output "$($Style.Cyan)$($Style.Bold)|          ARK SERVER MANAGER WEB  -  NATIVE INSTALLER       |$($Style.Reset)"
        Write-Output "$($Style.Cyan)$($Style.Bold)+============================================================+$($Style.Reset)"
    }
    Write-Output ''
}

function Write-UiInfo([string]$Message) {
    $time = [DateTime]::Now.ToString('HH:mm:ss')
    Write-Output "$($Style.Cyan)$time INFO$($Style.Reset)  $Message"
}

function Write-UiDetail([string]$Message) {
    Write-Output "         $($Style.Dim)$($Symbols.Info)$($Style.Reset) $Message"
}

function Begin-Step([string]$Title) {
    $script:StepIndex++
    $script:CurrentStep = $Title
    Write-Output ''
    $time = [DateTime]::Now.ToString('HH:mm:ss')
    Write-Output "$($Style.Cyan)$time$($Style.Reset) $($Style.Bold)[$($script:StepIndex)/$($script:StepTotal)]$($Style.Reset) $($Style.Bold)$Title$($Style.Reset)"
}

function Complete-Step([string]$Message = 'Complete') {
    Write-Output "         $($Style.Green)$($Symbols.Ok)$($Style.Reset) $Message"
}

function Write-UiError([string]$Message) {
    [Console]::Error.WriteLine("$($Style.Red)$($Symbols.Error) $Message$($Style.Reset)")
}

function Fail-Step([string]$Message) {
    Write-UiError $Message
    throw "Installation stopped at step [$($script:StepIndex)/$($script:StepTotal)]: $script:CurrentStep"
}

function Get-PanelAddresses {
    try {
        [Net.NetworkInformation.NetworkInterface]::GetAllNetworkInterfaces() |
            Where-Object { $_.OperationalStatus -eq 'Up' } |
            ForEach-Object { $_.GetIPProperties().UnicastAddresses } |
            Where-Object {
                $_.Address.AddressFamily -eq [Net.Sockets.AddressFamily]::InterNetwork -and
                !$_.Address.Equals([Net.IPAddress]::Loopback) -and
                !$_.Address.ToString().StartsWith('169.254.')
            } |
            ForEach-Object { $_.Address.ToString() } |
            Select-Object -Unique
    } catch { @() }
}

function Write-InstallSummary([string]$InstalledVersion, [string]$ServiceState) {
    $password = $null
    if ($script:GeneratedPassword -and $script:Interactive) {
        $password = [IO.File]::ReadAllText((Join-Path $data 'bootstrap-password')).Trim()
    }
    Write-Output ''
    if ($script:UseUnicode) {
        Write-Output "$($Style.Green)$($Style.Bold)╔════════════════════════════════════════════════════════════╗$($Style.Reset)"
        Write-Output "$($Style.Green)$($Style.Bold)║             INSTALLATION COMPLETED SUCCESSFULLY            ║$($Style.Reset)"
        Write-Output "$($Style.Green)$($Style.Bold)╚════════════════════════════════════════════════════════════╝$($Style.Reset)"
    } else {
        Write-Output "$($Style.Green)$($Style.Bold)+============================================================+$($Style.Reset)"
        Write-Output "$($Style.Green)$($Style.Bold)|             INSTALLATION COMPLETED SUCCESSFULLY            |$($Style.Reset)"
        Write-Output "$($Style.Green)$($Style.Bold)+============================================================+$($Style.Reset)"
    }
    Write-Output ("  {0,-20} {1}" -f 'Application:', 'ARK Server Manager Web')
    Write-Output ("  {0,-20} {1}" -f 'Version:', $InstalledVersion)
    Write-Output ("  {0,-20} {1}" -f 'Platform:', "Windows $rid")
    Write-Output ("  {0,-20} {1}" -f 'Install directory:', $root)
    Write-Output ("  {0,-20} {1}" -f 'Service:', $service)
    Write-Output ("  {0,-20} {1}" -f 'Service status:', $ServiceState)
    Write-Output ("  {0,-20} {1}" -f 'Web: local:', 'http://127.0.0.1:5080')
    foreach ($address in @(Get-PanelAddresses)) {
        Write-Output ("  {0,-20} {1}" -f 'Web: network:', "http://${address}:5080")
    }
    Write-Output ''
    Write-Output "  $($Style.Bold)ADMINISTRATOR CREDENTIALS$($Style.Reset)"
    Write-Output ("  {0,-20} {1}" -f 'Username:', 'admin')
    if ($password) {
        Write-Output ("  {0,-20} {1}{2}{3}{4}" -f 'Password:', $Style.Yellow, $Style.Bold, $password, $Style.Reset)
        Write-Output "  $($Style.Yellow)Save this password securely. It will not be shown again by upgrades.$($Style.Reset)"
    } elseif ($script:GeneratedPassword) {
        Write-Output ("  {0,-20} {1}" -f 'Password:', 'Generated; hidden because output is non-interactive.')
    } else {
        Write-Output ("  {0,-20} {1}" -f 'Password:', 'Existing credentials retained; password not displayed.')
    }
    Write-Output ("  {0,-20} {1}" -f 'Credential file:', (Join-Path $data 'bootstrap-password') + ' (service protected)')
    Write-Output ''
    Write-Output "  $($Style.Bold)SERVICE COMMANDS$($Style.Reset)"
    Write-Output ("  {0,-20} {1}" -f 'Status:', "Get-Service $service")
    Write-Output ("  {0,-20} {1}" -f 'Restart:', "Restart-Service $service")
    Write-Output ("  {0,-20} {1}" -f 'Stop:', "Stop-Service $service")
    Write-Output ("  {0,-20} {1}" -f 'Repository:', "https://github.com/$repo")
    Write-Output ''
}

trap {
    Write-UiError $_.Exception.Message
    Write-UiError 'Review the previous output and retry.'
    exit 1
}

Write-Banner
Begin-Step 'Checking Windows compatibility and PowerShell'
if ($env:OS -ne 'Windows_NT') { Fail-Step 'Use this installer on Windows.' }
if ($Version -and $Version -notmatch '^\d+\.\d+\.\d+$') { Fail-Step 'Use a three-part stable version.' }
Write-UiDetail "Operating system: $([Environment]::OSVersion.VersionString)"
Write-UiDetail "PowerShell: $($PSVersionTable.PSVersion)"
$arch = if ($env:PROCESSOR_ARCHITEW6432) { $env:PROCESSOR_ARCHITEW6432 } else { $env:PROCESSOR_ARCHITECTURE }
$rid = switch ($arch) { 'AMD64' { 'win-x64' } 'ARM64' { 'win-arm64' } default { Fail-Step "Unsupported CPU architecture: $arch" } }
Write-UiDetail "CPU architecture: $arch"
Write-UiDetail "Release platform: $rid"
Complete-Step

Begin-Step 'Checking administrator permissions'
$principal = New-Object Security.Principal.WindowsPrincipal([Security.Principal.WindowsIdentity]::GetCurrent())
if (!$principal.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)) {
    if ($Uninstall) { Fail-Step 'Run the explicit uninstall command in an elevated PowerShell session.' }
    if ($env:ARK_MANAGER_GITHUB_TOKEN) { Fail-Step 'Run the authenticated installer command from an elevated PowerShell session.' }
    Write-UiInfo 'Administrator rights are required. Opening an elevated installer window that remains open for the final summary...'
    $command = "`$env:ARK_MANAGER_VERSION = '$Version'; Invoke-RestMethod '$source' | Invoke-Expression"
    $encoded = [Convert]::ToBase64String([Text.Encoding]::Unicode.GetBytes($command))
    $elevated = Start-Process -FilePath (Join-Path $env:WINDIR 'System32/WindowsPowerShell/v1.0/powershell.exe') -ArgumentList '-NoProfile','-NoExit','-EncodedCommand',$encoded -Verb RunAs -PassThru -Wait
    if ($elevated.ExitCode) { Fail-Step 'The elevated installation did not succeed.' }
    return
}
Write-UiDetail 'Running in an elevated administrator session.'
Complete-Step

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

function Ensure-PanelFirewallRule {
    if (!(Get-NetFirewallRule -DisplayName $firewallRule -ErrorAction SilentlyContinue)) {
        New-NetFirewallRule -DisplayName $firewallRule -Direction Inbound -Action Allow `
            -Protocol TCP -LocalPort 5080 -Profile Domain,Private | Out-Null
        Write-UiDetail 'Created an inbound TCP 5080 rule for Domain and Private networks.'
    } else {
        Write-UiDetail 'Retained the existing inbound TCP 5080 firewall rule.'
    }
}

$supervisor = Join-Path $root 'supervisor/ArkManager.Supervisor.exe'
$binaryPath = '"{0}" "{1}" "{2}" 5080' -f $supervisor,(Join-Path $root 'releases'),$data
$registered = Get-CimInstance Win32_Service -Filter "Name='$service'"
if ($registered -and $registered.PathName -ne $binaryPath) {
    throw 'A different Windows service already uses the ArkManagerWeb name.'
}
if ($Uninstall) {
    Begin-Step 'Removing the service, firewall rule and panel files'
    if (!$ConfirmRemoval) { Fail-Step 'Use -Uninstall -ConfirmRemoval to remove the service and panel files.' }
    if (Get-Service -Name $service -ErrorAction SilentlyContinue) {
        Stop-Service -Name $service
        Run-Sc @('delete',$service)
        Write-UiDetail "Stopped and removed service $service."
    } else {
        Write-UiDetail "Service $service was not registered."
    }
    Get-NetFirewallRule -DisplayName $firewallRule -ErrorAction SilentlyContinue | Remove-NetFirewallRule
    Write-UiDetail 'Removed the local-network firewall rule.'
    if (Test-Path -LiteralPath $root) {
        $resolved = (Resolve-Path -LiteralPath $root).ProviderPath
        $expected = [IO.Path]::GetFullPath((Join-Path $env:ProgramData 'ArkManagerWeb'))
        if ($resolved -ne $expected) { Fail-Step 'Unexpected panel directory.' }
        [IO.Directory]::Move($resolved, "$expected.removed-$([Guid]::NewGuid().ToString('N'))")
        Write-UiDetail 'Moved panel binaries to a sibling recovery directory.'
    }
    Complete-Step
    Write-Output ''
    Write-Output "$($Style.Green)$($Style.Bold)Uninstallation completed successfully.$($Style.Reset)"
    Write-Output "Persistent data retained at $data."
    return
}

Begin-Step 'Connecting to GitHub Releases'
Write-UiDetail "Repository: $repo"
$endpoint = if ($Version) { "tags/v$Version" } else { 'latest' }
$headers = @{ 'User-Agent' = 'ArkManagerWeb-Installer'; Accept = 'application/vnd.github+json' }
if ($env:ARK_MANAGER_GITHUB_TOKEN) {
    $headers.Authorization = 'Bearer ' + $env:ARK_MANAGER_GITHUB_TOKEN
    Write-UiDetail 'Using an authenticated GitHub request.'
} else {
    Write-UiDetail 'Using public GitHub release discovery.'
}
Write-UiDetail $(if ($Version) { "Requested stable version: $Version" } else { 'Requested channel: latest stable release' })
$release = Invoke-RestMethod "https://api.github.com/repos/$repo/releases/$endpoint" -Headers $headers -TimeoutSec 30
if ($release.draft -or $release.prerelease -or $release.tag_name -notmatch '^v\d+\.\d+\.\d+$') { Fail-Step 'No eligible stable release.' }
$targetVersion = $release.tag_name.Substring(1)
$assetName = "ark-manager-web-$rid.zip"
$asset = @($release.assets | Where-Object name -eq $assetName)
$assetUrl = "https://github.com/$repo/releases/download/$($release.tag_name)/$assetName"
if ($asset.Count -ne 1 -or $asset[0].browser_download_url -cne $assetUrl -or $asset[0].digest -notmatch '^sha256:[a-fA-F0-9]{64}$') {
    Fail-Step 'GitHub did not supply a verified package for this platform.'
}
Write-UiDetail "Resolved release: v$targetVersion"
Write-UiDetail "Package: $assetName"
Complete-Step
$active = Join-Path $root 'releases/active'
$serviceAccount = "NT SERVICE\$service"
if (Test-Path -LiteralPath (Join-Path $active 'ArkManager.Web.dll')) {
    $installed = [Reflection.AssemblyName]::GetAssemblyName((Join-Path $active 'ArkManager.Web.dll')).Version
    if ($installed.ToString(3) -eq $targetVersion -and $registered.State -eq 'Running') {
        $healthy = try { (Invoke-RestMethod 'http://127.0.0.1:5080/health' -TimeoutSec 2).version -eq $targetVersion } catch { $false }
        if (!$healthy) { Fail-Step 'The installed service is running but the expected panel is unavailable. Check the Application event log.' }
        Ensure-PanelFirewallRule
        Complete-Step "Already installed and healthy: $targetVersion."
        Write-InstallSummary $targetVersion $registered.State
        return
    }
    if ($installed -gt ([version]"$targetVersion.0")) { Fail-Step 'Use the panel rollback action to return to an earlier release.' }
}

$tmp = Join-Path ([IO.Path]::GetTempPath()) ('ark-manager-install-' + [Guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $tmp | Out-Null
try {
    Begin-Step 'Downloading the application package'
    $zip = Join-Path $tmp $assetName
    Write-UiDetail "Downloading self-contained package for $rid..."
    $downloadStarted = [DateTime]::UtcNow
    $ProgressPreference = if ($script:Interactive) { 'Continue' } else { 'SilentlyContinue' }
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
    $downloadSeconds = [Math]::Max(0, [int]([DateTime]::UtcNow - $downloadStarted).TotalSeconds)
    $downloadSize = (Get-Item -LiteralPath $zip).Length
    Write-UiDetail ('Downloaded {0:N1} MiB in {1}s.' -f ($downloadSize / 1MB), $downloadSeconds)
    Complete-Step

    Begin-Step 'Verifying package integrity'
    Write-UiDetail 'Comparing SHA-256 with the GitHub release digest.'
    if ((Get-FileHash -LiteralPath $zip -Algorithm SHA256).Hash -ne $asset[0].digest.Substring(7)) { throw 'Release checksum mismatch.' }
    Write-UiDetail "SHA-256 verified: $($asset[0].digest.Substring(7))"
    Complete-Step

    Begin-Step 'Extracting and validating release files'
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
    Write-UiDetail 'Archive paths and expected executable files validated.'
    Complete-Step

    Begin-Step 'Creating directories and installing the Windows Service'
    Check-RealDirectory $root
    Check-RealDirectory $data
    foreach ($dir in $root,$data,(Join-Path $root 'releases'),(Join-Path $root 'supervisor')) { New-Item -ItemType Directory -Force -Path $dir | Out-Null }
    if (!(Test-Path -LiteralPath $supervisor)) {
        Copy-Item -Path (Join-Path $files 'supervisor/*') -Destination (Split-Path -Parent $supervisor) -Recurse
    }
    Write-UiDetail "Application directory: $root"
    Write-UiDetail "Persistent data directory: $data"
    if (!(Get-Service -Name $service -ErrorAction SilentlyContinue)) {
        New-Service -Name $service -BinaryPathName $binaryPath `
            -DisplayName 'ARK Server Manager Web' -StartupType Automatic | Out-Null
        Run-Sc @('config',$service,'obj=',$serviceAccount)
        Run-Sc @('failure',$service,'reset=','86400','actions=','restart/5000/restart/5000/none/0')
        Write-UiDetail "Created automatic-start service $service with restart recovery."
    } else {
        Write-UiDetail "Retained existing service $service."
    }
    Complete-Step

    Begin-Step 'Configuring permissions, credentials and staged application'
    foreach ($path in $data,(Join-Path $root 'releases')) {
        & icacls.exe $path /inheritance:r /grant:r '*S-1-5-18:(OI)(CI)F' '*S-1-5-32-544:(OI)(CI)F' "$($serviceAccount):(OI)(CI)M" | Out-Null
        if ($LASTEXITCODE) { throw 'Could not restrict panel directory permissions.' }
    }
    Write-UiDetail 'Restricted data and release permissions to the service, Administrators and SYSTEM.'
    $secret = Join-Path $data 'bootstrap-password'
    if ($env:ARK_MANAGER_GITHUB_TOKEN) { [IO.File]::WriteAllText((Join-Path $data 'github-release-token'), $env:ARK_MANAGER_GITHUB_TOKEN) }
    if (!(Test-Path -LiteralPath $secret)) {
        $bytes = New-Object byte[] 24
        $rng = [Security.Cryptography.RandomNumberGenerator]::Create()
        try { $rng.GetBytes($bytes) } finally { $rng.Dispose() }
        [IO.File]::WriteAllText($secret, [Convert]::ToBase64String($bytes))
        $script:GeneratedPassword = $true
        Write-UiDetail 'Generated new administrator credentials in the protected data directory.'
    } else {
        Write-UiDetail 'Retained the existing administrator credentials.'
    }
    if (Test-Path -LiteralPath $active) {
        $installationAction = 'upgrade'
        $candidate = "$active.staged"
        if (Test-Path -LiteralPath $candidate) { throw 'A panel update is already staged.' }
        [IO.File]::WriteAllText((Join-Path $files '.ark-update-version'), $targetVersion)
    } else {
        $installationAction = 'fresh install'
        $candidate = $active
    }
    [IO.Directory]::Move($files, $candidate)
    & icacls.exe $candidate /inheritance:e /grant:r "$($serviceAccount):(OI)(CI)M" /T /C | Out-Null
    if ($LASTEXITCODE) { throw 'Could not grant the service access to the release.' }
    if ($candidate -eq "$active.staged") {
        @{ phase='Upgrade'; version=$targetVersion; at=[DateTimeOffset]::UtcNow.ToString('o') } | ConvertTo-Json -Compress |
            Set-Content -LiteralPath (Join-Path $root 'releases/update-request.json') -Encoding utf8
    }
    Write-UiDetail "Prepared $installationAction at $candidate."
    Complete-Step

    Begin-Step 'Starting the application and configuring local-network access'
    if ((Get-Service $service).Status -eq 'Running') { Restart-Service $service } else { Start-Service $service }
    Ensure-PanelFirewallRule
    Write-UiDetail 'Panel configured for loopback and private/link-local network access.'
    Complete-Step

    Begin-Step 'Verifying service health and installed version'
    for ($index=0; $index -lt 55; $index++) {
        try {
            if ((Invoke-RestMethod 'http://127.0.0.1:5080/health' -TimeoutSec 2).version -eq $targetVersion) {
                Complete-Step "Healthy: version $targetVersion responds on /health."
                $serviceState = [string](Get-Service $service).Status
                Write-InstallSummary $targetVersion $serviceState
                return
            }
        } catch { }
        Start-Sleep -Seconds 1
    }
    Fail-Step 'The expected version did not become ready. Check the Windows Application event log and update history.'
} finally {
    $ProgressPreference = 'SilentlyContinue'
    if (Test-Path -LiteralPath $tmp) {
        $resolved = (Resolve-Path -LiteralPath $tmp).ProviderPath
        if ($resolved -eq [IO.Path]::GetFullPath($tmp) -and (Split-Path -Leaf $resolved) -match '^ark-manager-install-[a-f0-9]{32}$') {
            Remove-Item -LiteralPath $resolved -Recurse -Force
        }
    }
}
