# Start from Windows PowerShell using powershell.exe -STA -File deploy\ArkManagerTray.ps1.
[CmdletBinding()]
param(
    [ValidateRange(1, 65535)]
    [int]$Port = 5080
)

$ErrorActionPreference = 'Stop'
if ($env:OS -ne 'Windows_NT') {
    throw 'The tray launcher requires Windows.'
}
if ([Threading.Thread]::CurrentThread.ApartmentState -ne 'STA') {
    throw 'Open the tray launcher using powershell.exe -STA.'
}

Add-Type -AssemblyName System.Windows.Forms
Add-Type -AssemblyName System.Drawing

$panelUrl = "http://127.0.0.1:$Port"
$releasePath = Split-Path -Parent $PSScriptRoot
$iconFile = Join-Path $releasePath 'wwwroot\asm.ico'
if (!(Test-Path -LiteralPath $iconFile -PathType Leaf)) {
    throw 'Run this launcher from an extracted Windows release.'
}

$instance = New-Object Threading.Mutex($false, "Local\ArkManagerWebTray-$Port")
$ownsInstance = $false
try {
    try { $ownsInstance = $instance.WaitOne(0) }
    catch [Threading.AbandonedMutexException] { $ownsInstance = $true }
    if (!$ownsInstance) {
        return
    }

    $icon = New-Object Drawing.Icon($iconFile)
    $context = New-Object Windows.Forms.ApplicationContext
    $tray = New-Object Windows.Forms.NotifyIcon
    $menu = New-Object Windows.Forms.ContextMenuStrip
    try {
        $open = $menu.Items.Add('Open ARK Server Manager')
        $open.add_Click({
            try { Start-Process $panelUrl }
            catch {
                [Windows.Forms.MessageBox]::Show('Open the local manager in your browser.', 'ARK Server Manager') | Out-Null
            }
        })
        $quit = $menu.Items.Add('Exit tray')
        $quit.add_Click({ $context.ExitThread() })
        $tray.add_DoubleClick({ $open.PerformClick() })
        $tray.Icon = $icon
        $tray.Text = 'ARK Server Manager Web'
        $tray.ContextMenuStrip = $menu
        $tray.Visible = $true
        [Windows.Forms.Application]::Run($context)
    } finally {
        $tray.Visible = $false
        $tray.Dispose()
        $menu.Dispose()
        $context.Dispose()
        $icon.Dispose()
    }
} finally {
    if ($ownsInstance) { $instance.ReleaseMutex() }
    $instance.Dispose()
}
