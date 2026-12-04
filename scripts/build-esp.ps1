<#
.SYNOPSIS
    Generates PerkeleRim.esp (the garage near Whiterun) from your own Skyrim.esm with tools/esp-gen,
    into tools/out/esp/. With -Deploy, also copies it to Skyrim's Data folder and enables it in
    plugins.txt (deploy-local.ps1 and restart-games.ps1 do that too). Close Skyrim before deploying.
    -Force passes deploy-local.ps1's: copy although the games lock says otherwise (scripts/games-lock.ps1).
    The garage site's placements come from tools/esp-gen/layout/garage.json; -WriteLayout writes esp-gen's
    own computed layout there first (tools/esp-gen/layout/README.md).
.EXAMPLE
    powershell -ExecutionPolicy Bypass -File scripts/build-esp.ps1 -Deploy
#>
param([switch] $Deploy, [switch] $WriteLayout, [switch] $Force)

. "$PSScriptRoot/common.ps1"
$config = Get-LocalConfig
$data = Join-Path (Get-RequiredSetting $config 'SkyrimPath') 'Data'
$esp = Join-Path $RepoRoot 'tools/out/esp/PerkeleRim.esp'

$layout = Join-Path $RepoRoot 'tools/esp-gen/layout/garage.json'
$layoutArgs = if ($WriteLayout) { @('--write-layout', $layout, '--layout', $layout) } else { @('--layout', $layout) }
$priority = Enter-BuildPriority  # common.ps1: so a build here can't stall a test session's game
try { dotnet run --project (Join-Path $RepoRoot 'tools/esp-gen') -c Release -- --data $data --out $esp @layoutArgs }
finally { Exit-BuildPriority $priority }
if ($LASTEXITCODE -ne 0) { throw "esp-gen failed ($LASTEXITCODE)" }

if ($Deploy) { & "$PSScriptRoot/deploy-local.ps1" -Target esp -Force:$Force }
