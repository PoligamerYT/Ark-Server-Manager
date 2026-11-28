#requires -Version 7.0
[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$Installation,
    [Parameter(Mandatory)][string]$DataDirectory,
    [Parameter(Mandatory)][uri]$Manifest,
    [string]$ServiceName = $(if ($IsWindows) { 'ArkManagerWeb' } else { 'arkmanager.service' }),
    [uri]$Health = 'http://127.0.0.1:5080/health'
)

$ErrorActionPreference = 'Stop'
if (!$Manifest.IsAbsoluteUri -or $Manifest.Scheme -ne 'https' -or
    !$Health.IsAbsoluteUri -or !$Health.IsLoopback -or $Health.AbsolutePath -ne '/health' -or
    $ServiceName -notmatch '^[A-Za-z0-9_.-]+$') {
    throw 'Use an HTTPS manifest, a loopback health endpoint, and a valid service name.'
}

function Resolve-Directory([string]$path) {
    $full = [IO.Path]::TrimEndingDirectorySeparator((Resolve-Path -LiteralPath $path).ProviderPath)
    for ($item = Get-Item -LiteralPath $full -Force; $item; $item = $item.Parent) {
        if ($item -isnot [IO.DirectoryInfo] -or $item.Attributes.HasFlag([IO.FileAttributes]::ReparsePoint)) {
            throw "The update requires a real directory without linked parents: $full"
        }
    }
    return $full
}

function Set-ManagerService([bool]$running) {
    if ($IsWindows) {
        if ($running) { Start-Service -Name $ServiceName }
        else { Stop-Service -Name $ServiceName }
        $state = if ($running) { 'Running' } else { 'Stopped' }
        (Get-Service -Name $ServiceName).WaitForStatus($state, [TimeSpan]::FromSeconds(30))
    }
    else {
        $action = if ($running) { 'start' } else { 'stop' }
        & systemctl $action -- $ServiceName
        if ($LASTEXITCODE -ne 0) { throw "systemctl $action failed." }
    }
}

$requested = [IO.Path]::TrimEndingDirectorySeparator([IO.Path]::GetFullPath($Installation))
$parent = Resolve-Directory ([IO.Path]::GetDirectoryName($requested))
$active = Join-Path $parent ([IO.Path]::GetFileName($requested))
if ((Test-Path -LiteralPath $active) -and (Resolve-Directory $active) -cne $active) {
    throw 'The installation path resolved to an unexpected directory.'
}
$data = Resolve-Directory $DataDirectory
$relative = [IO.Path]::GetRelativePath($active, $data)
if (!$relative.StartsWith('..' + [IO.Path]::DirectorySeparatorChar) -and $relative -ne '..' -and
    ![IO.Path]::IsPathRooted($relative)) {
    throw 'Keep persistent manager data outside the release directory before enabling upgrades.'
}
if (Test-Path -LiteralPath (Join-Path $active 'data')) {
    throw 'Move the release-local data directory outside the release before enabling upgrades.'
}

Set-Location -LiteralPath $parent
[Environment]::CurrentDirectory = $parent
$exe = Join-Path $active $(if ($IsWindows) { 'ArkManager.Web.exe' } else { 'ArkManager.Web' })
$staged = "$active.staged"
$journal = "$active.update-state.json"
$lock = [IO.File]::Open("$active.update.lock", [IO.FileMode]::OpenOrCreate, [IO.FileAccess]::ReadWrite, [IO.FileShare]::None)
try {
    if (Test-Path -LiteralPath $journal -PathType Leaf) {
        $state = Get-Content -LiteralPath $journal -Raw | ConvertFrom-Json
        if ($state.suffix -notmatch '^\d{17}-[a-f0-9]{32}$' -or $state.version -notmatch '^\d+\.\d+\.\d+$') {
            throw 'The interrupted update has an invalid state file.'
        }
        $previous = "$active.previous-$($state.suffix)"
        if (Test-Path -LiteralPath $previous -PathType Container) {
            if ((Resolve-Directory $previous) -cne $previous) { throw 'The prior release path resolved to an unexpected directory.' }
            $healthy = $false
            try {
                $reply = Invoke-RestMethod -Uri $Health -TimeoutSec 3 -MaximumRedirection 0
                $healthy = $reply.version -eq $state.version
            } catch { }
            if (!$healthy) {
                if (Test-Path -LiteralPath $active) {
                    if ((Resolve-Directory $active) -cne $active) { throw 'The installed release path resolved to an unexpected directory.' }
                    Set-ManagerService $false
                    $interrupted = "$active.failed-$($state.suffix)-recovered"
                    [IO.Directory]::Move($active, $interrupted)
                }
                [IO.Directory]::Move($previous, $active)
                Set-ManagerService $true
            }
        }
        elseif (!(Test-Path -LiteralPath $active -PathType Container)) {
            throw 'The interrupted update has no recoverable installed release.'
        }
        else {
            Set-ManagerService $true
        }
        Remove-Item -LiteralPath $journal
    }

    if (!(Test-Path -LiteralPath $staged)) {
        & $exe stage-manager-update $Manifest.AbsoluteUri $active
        if ($LASTEXITCODE -eq 3) { return }
        if ($LASTEXITCODE -ne 0) { throw 'The update could not be staged.' }
    }

    $ready = Resolve-Directory $staged
    if ($ready -cne $staged) { throw 'The staged directory resolved to an unexpected path.' }
    $version = [version](Get-Content -LiteralPath (Join-Path $ready '.ark-update-version') -Raw)
    foreach ($file in Get-ChildItem -LiteralPath $active -Filter 'appsettings*.json' -File) {
        if ($file.Attributes.HasFlag([IO.FileAttributes]::ReparsePoint)) { throw "The release contains a linked configuration file." }
        Copy-Item -LiteralPath $file.FullName -Destination $ready -Force
    }

    $suffix = [DateTimeOffset]::UtcNow.ToString('yyyyMMddHHmmssfff') + '-' + [Guid]::NewGuid().ToString('N')
    $old = "$active.previous-$suffix"
    $failed = "$active.failed-$suffix"
    $journalDraft = "$journal.$suffix"
    @{ suffix = $suffix; version = $version.ToString() } | ConvertTo-Json -Compress |
        Set-Content -LiteralPath $journalDraft -Encoding utf8NoBOM
    [IO.File]::Move($journalDraft, $journal)
    Set-ManagerService $false
    try {
        [IO.Directory]::Move($active, $old)
        [IO.Directory]::Move($ready, $active)
        Set-ManagerService $true
        $expires = [DateTimeOffset]::UtcNow.AddSeconds(30)
        $healthy = $false
        do {
            try {
                $response = Invoke-RestMethod -Uri $Health -TimeoutSec 3 -MaximumRedirection 0
                $healthy = [version]$response.version -eq $version
            }
            catch { }
            if (!$healthy) { Start-Sleep -Milliseconds 600 }
        } while (!$healthy -and [DateTimeOffset]::UtcNow -lt $expires)
        if (!$healthy) { throw 'The new manager did not report the expected version.' }
        Remove-Item -LiteralPath $journal
        "Manager $version is running. The previous release is retained at $old."
    }
    catch {
        $upgradeError = $_
        if (Test-Path -LiteralPath $old) {
            if (Test-Path -LiteralPath $active) {
                Set-ManagerService $false
                [IO.Directory]::Move($active, $failed)
            }
            [IO.Directory]::Move($old, $active)
        }
        Set-ManagerService $true
        Remove-Item -LiteralPath $journal
        throw $upgradeError
    }
}
finally { $lock.Dispose() }
