# Run under Windows PowerShell 5.1 in a separate process. Only load administrator-trusted plug-ins.
[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$LegacyDirectory,
    [Parameter(Mandatory)][string]$PluginDll,
    [Parameter(Mandatory)][string]$DataDirectory,
    [Parameter(Mandatory)][ValidatePattern('^[A-Za-z0-9_-]{1,40}$')][string]$Code,
    [ValidateSet('en-US','en-AU','de-DE','es-ES','fr-FR','pt-BR','ru-RU','tr-TR','zh-CN')][string]$Language = 'en-US',
    [switch]$Beta,
    [switch]$Configure
)

$ErrorActionPreference = 'Stop'
if ($PSVersionTable.PSEdition -ne 'Desktop' -or [Threading.Thread]::CurrentThread.ApartmentState -ne 'STA') {
    throw 'Run through powershell.exe -NoProfile -STA on Windows.'
}
$legacyRoot = (Resolve-Path -LiteralPath $LegacyDirectory).ProviderPath
$dll = (Resolve-Path -LiteralPath $PluginDll).ProviderPath
$data = (Resolve-Path -LiteralPath $DataDirectory).ProviderPath
$spool = Join-Path (Join-Path $data 'legacy-plugin-events') $Code
$searchPaths = @((Split-Path -Parent $dll), $legacyRoot)
Add-Type -AssemblyName PresentationFramework
$resolver = [ResolveEventHandler] {
    param($sender, $event)
    $assemblyName = [Reflection.AssemblyName]::new($event.Name).Name
    if ($assemblyName -notmatch '^[A-Za-z0-9_.-]+$') { return $null }
    foreach ($directory in $searchPaths) {
        $dependency = Join-Path $directory ($assemblyName + '.dll')
        if (Test-Path -LiteralPath $dependency -PathType Leaf) { return [Reflection.Assembly]::LoadFrom($dependency) }
    }
    return $null
}
[AppDomain]::CurrentDomain.add_AssemblyResolve($resolver)
$plugin = $null
$dispatchTimer = $null
$mutex = [Threading.Mutex]::new($false, "Local\ArkManagerLegacyPlugin-$Code")
$owned = $false
try {
    try { $owned = $mutex.WaitOne(0) }
    catch [Threading.AbandonedMutexException] { $owned = $true }
    if (!$owned) { throw 'This legacy plug-in adapter is already running.' }
    $contract = [Reflection.Assembly]::LoadFrom((Join-Path $legacyRoot 'ServerManager.Plugin.Common.dll'))
    $baseInterface = $contract.GetType('ServerManagerTool.Plugin.Common.IPlugin', $true)
    $alertInterface = $contract.GetType('ServerManagerTool.Plugin.Common.IAlertPlugin', $true)
    $betaInterface = $contract.GetType('ServerManagerTool.Plugin.Common.IBeta', $true)
    $alertType = $contract.GetType('ServerManagerTool.Plugin.Common.AlertType', $true)
    $profilesPath = Join-Path $data 'profiles.json'
    Add-Type -ReferencedAssemblies @($contract.Location, 'System.Web.Extensions.dll') -TypeDefinition @"
using System;
using System.Collections.Generic;
using System.IO;
using System.Web.Script.Serialization;
using ServerManagerTool.Plugin.Common.Delegates;
using ServerManagerTool.Plugin.Common.Lib;
public static class ArkLegacyProfileFeed
{
    public static string FilePath;
    public static FetchProfilesDelegate Callback = Read;
    private static IList<Profile> Read()
    {
        var profiles = new List<Profile>();
        try
        {
            if (!File.Exists(FilePath) || new FileInfo(FilePath).Length > 2000000) return profiles;
            var rows = new JavaScriptSerializer().DeserializeObject(File.ReadAllText(FilePath)) as object[];
            if (rows == null) return profiles;
            foreach (var item in rows)
            {
                var row = item as Dictionary<string, object>;
                object name, folder;
                if (row != null && row.TryGetValue("name", out name) && row.TryGetValue("directory", out folder))
                    profiles.Add(new Profile { ProfileName = name as string, InstallationFolder = folder as string });
            }
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
        catch (ArgumentException) { }
        catch (InvalidOperationException) { }
        return profiles;
    }
}
"@
    [ArkLegacyProfileFeed]::FilePath = $profilesPath
    $helper = $contract.GetType('ServerManagerTool.Plugin.Common.PluginHelper', $true)
    $instance = $helper.GetProperty('Instance').GetValue($null, $null)
    $helper.GetProperty('LanguageCode').SetValue($instance, $Language, $null)
    $setCallback = $helper.GetMethod('SetFetchProfileCallback', [Reflection.BindingFlags]'Instance,NonPublic')
    $setCallback.Invoke($instance, @([ArkLegacyProfileFeed]::Callback)) | Out-Null
    $assembly = [Reflection.Assembly]::LoadFrom($dll)
    foreach ($type in $assembly.GetTypes()) {
        if ($type.IsAbstract -or !$baseInterface.IsAssignableFrom($type) -or !$type.GetConstructor([Type[]]@())) { continue }
        $candidate = [Activator]::CreateInstance($type)
        if ($baseInterface.GetProperty('PluginCode').GetValue($candidate, $null) -eq $Code) { $plugin = $candidate; break }
        if ($candidate -is [IDisposable]) { $candidate.Dispose() }
    }
    if ($null -eq $plugin) { throw 'The assembly contains no compatible ASM plug-in with this code.' }
    if (!$Configure -and !$baseInterface.GetProperty('Enabled').GetValue($plugin, $null)) {
        throw 'Enable this plug-in in its configuration before starting the adapter.'
    }
    if ($betaInterface.IsInstanceOfType($plugin)) {
        $betaInterface.GetProperty('BetaEnabled').SetValue($plugin, [bool]$Beta, $null)
    }
    $baseInterface.GetMethod('Initialize').Invoke($plugin, $null)
    if ($Configure) {
        if (!$baseInterface.GetProperty('HasConfigForm').GetValue($plugin, $null)) { throw 'This plug-in does not provide a configuration window.' }
        $owner = New-Object Windows.Window
        $owner.ShowInTaskbar = $false
        $owner.Opacity = 0
        $owner.Show()
        try { $baseInterface.GetMethod('OpenConfigForm').Invoke($plugin, @($owner)) }
        finally { $owner.Close() }
        return
    }
    if (!$alertInterface.IsInstanceOfType($plugin)) {
        [Windows.Threading.Dispatcher]::Run()
        return
    }

    $handleAlert = $alertInterface.GetMethod('HandleAlert')
    $alerts = @{
        startup = 'Startup'; shutdown = 'Shutdown'; restart = 'Startup'; backup = 'Backup'
        updateResults = 'UpdateResults'; modUpdateDetected = 'ModUpdateDetected'; announcement = 'ShutdownMessage'
        error = 'Error'; serverStatusChange = 'ServerStatusChange'; onlinePlayerCountChanged = 'OnlinePlayerCountChanged'
    }
    $dispatchTimer = [Windows.Threading.DispatcherTimer]::new()
    $dispatchTimer.Interval = [TimeSpan]::FromMilliseconds(700)
    $dispatchTimer.add_Tick({
        if (!$baseInterface.GetProperty('Enabled').GetValue($plugin, $null)) { return }
        if (Test-Path -LiteralPath $spool -PathType Container) {
            $files = Get-ChildItem -LiteralPath $spool -Filter '*.json' -File | Sort-Object Name
            foreach ($file in $files) {
                if ($file.Attributes.HasFlag([IO.FileAttributes]::ReparsePoint) -or
                    $file.Name -notmatch '^\d{19}-[a-f0-9]{32}\.json$' -or $file.Length -gt 1MB) { continue }
                try {
                    $event = Get-Content -LiteralPath $file.FullName -Raw | ConvertFrom-Json
                    if ($event.schema -eq 1 -and $event.plugin -eq $Code -and $event.profile -and $alerts.ContainsKey([string]$event.type)) {
                        $kind = [Enum]::Parse($alertType, $alerts[[string]$event.type])
                        $message = if ($null -ne $event.value) { [string]$event.value }
                            elseif ($event.operation) { [string]$event.operation } else { [string]$event.type }
                        $handleAlert.Invoke($plugin, @($kind, [string]$event.profile, $message))
                    }
                    Remove-Item -LiteralPath $file.FullName
                }
                catch {
                    Write-Warning "Unable to deliver legacy alert $($file.Name)."
                    break
                }
            }
        }
    })
    $dispatchTimer.Start()
    [Windows.Threading.Dispatcher]::Run()
}
finally {
    if ($null -ne $dispatchTimer) { $dispatchTimer.Stop() }
    if ($plugin -is [IDisposable]) { $plugin.Dispose() }
    if ($owned) { $mutex.ReleaseMutex() }
    $mutex.Dispose()
    [AppDomain]::CurrentDomain.remove_AssemblyResolve($resolver)
}
