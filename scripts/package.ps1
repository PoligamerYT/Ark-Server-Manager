[CmdletBinding()]
param(
    [Parameter(Mandatory)][ValidatePattern('^(win|linux)-(x64|arm64)$')][string]$Runtime,
    [Parameter(Mandatory)][ValidatePattern('^(0|[1-9][0-9]*)\.(0|[1-9][0-9]*)\.(0|[1-9][0-9]*)$')][string]$Version,
    [Parameter(Mandatory)][string]$Output
)
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$directory = [IO.Path]::GetFullPath($Output)
New-Item -ItemType Directory -Force -Path $directory | Out-Null
$publish = Join-Path $directory ('build-' + [Guid]::NewGuid().ToString('N'))
dotnet publish (Join-Path $root 'src/ArkManager.Web') -c Release -r $Runtime --self-contained true -p:Version=$Version -o $publish
if ($LASTEXITCODE) { exit $LASTEXITCODE }
dotnet publish (Join-Path $root 'src/ArkManager.Supervisor') -c Release -r $Runtime --self-contained true -p:Version=$Version -o (Join-Path $publish 'supervisor')
if ($LASTEXITCODE) { exit $LASTEXITCODE }
foreach ($item in 'README.md','docs','deploy') { Copy-Item -LiteralPath (Join-Path $root $item) -Destination (Join-Path $publish $item) -Recurse }
if ($Runtime.StartsWith('win-')) {
    $asset = Join-Path $directory "ark-manager-web-$Runtime.zip"
    [IO.Compression.ZipFile]::CreateFromDirectory($publish, $asset)
} else {
    $asset = Join-Path $directory "ark-manager-web-$Runtime.tar.gz"
    tar -czf $asset -C $publish .
    if ($LASTEXITCODE) { exit $LASTEXITCODE }
}
Write-Output $asset
