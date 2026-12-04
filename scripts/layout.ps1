<#
.SYNOPSIS
    Buildings authored in the Creation Kit (optional; docs/DEV_SETUP.md, "Changing the garage layout"), through tools/esp-gen:
    seed   writes the layout's pieces into the CK's scratch plugin, <SkyrimPath>\Data\PerkeleRimLayout.esp (refuses to
           overwrite one with changes not exported yet unless -Force; and to write while someone else holds the games
           lock, scripts/games-lock.ps1, unless -ForceGamesLock)
    read   lists what the scratch plugin has: every piece with its base, position and rotation, and warnings
    export writes the scratch plugin's pieces back into the layout file (tools/esp-gen/layout/garage.json, its README
           has the format), keeping every untouched line as it was; exits 3 with warnings: something the CK changed that
           isn't exported, or Satsuma shelves its slot map (msc/src/Link/SatsumaBay.cs) no longer finds
.EXAMPLE
    scripts/layout.ps1 seed
    scripts/layout.ps1 read
    scripts/layout.ps1 export
#>
param(
    [Parameter(Mandatory)] [ValidateSet('seed', 'read', 'export')] [string] $Action,
    [switch] $Force,
    [switch] $ForceGamesLock
)

$ErrorActionPreference = 'Stop'
. "$PSScriptRoot/common.ps1"
$data = Join-Path (Get-RequiredSetting (Get-LocalConfig) 'SkyrimPath') 'Data'
$plugin = Join-Path $data 'PerkeleRimLayout.esp'
. "$PSScriptRoot/games-lock.ps1"
if ($Action -eq 'seed') { Assert-GamesLock 'scripts/layout.ps1 seed' -Force:$ForceGamesLock -ForceName '-ForceGamesLock' }
if ($Action -ne 'seed' -and -not (Test-Path $plugin)) { throw "$plugin isn't there: scripts/layout.ps1 seed first, then save it in the Creation Kit." }

$layout = Join-Path $RepoRoot 'tools/esp-gen/layout/garage.json'
$arguments = @($Action, '--data', $data, '--layout', $layout, '--plugin', $plugin)
if ($Force) { $arguments += '--force' }
dotnet run --project (Join-Path $RepoRoot 'tools/esp-gen') -c Release -- @arguments
if ($LASTEXITCODE -eq 3) { Write-Warning 'Exported, with warnings above: something the CK changed was not exported, or the Satsuma shelves no longer match their slot map.'; exit 3 }
if ($LASTEXITCODE -ne 0) { throw "esp-gen $Action failed ($LASTEXITCODE)" }
