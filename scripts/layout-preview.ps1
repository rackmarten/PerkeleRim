<#
.SYNOPSIS
    Pictures of the garage as the layout has it, on the test kit (hidden, never focused): builds PerkeleRim.esp from the
    layout (scripts/build-esp.ps1, not deployed to your game), makes sure a test session runs with it (scripts/skytest.ps1
    session; a new ESP starts a new one, one already up for the same build is reused), then runs
    scenarios/layout-preview.json: the garage from the front and side, inside, from above with the roof on and cut away,
    and from the pit under the van, into out/<time>-layout-preview/. A session this script started is stopped at the end
    (-Keep leaves it up). docs/DEV_SETUP.md, "Authoring buildings".
    Exit code: the scenario's (0 passed, 1 a check failed, 2 Skyrim crashed, exited or hung).
.EXAMPLE
    scripts/layout-preview.ps1
    scripts/layout-preview.ps1 -Keep        # leave the session up to look again with skytest.ps1 shot
    scripts/layout-preview.ps1 -NoEsp       # the ESP as last built
#>
param(
    [switch] $Build,
    [switch] $NoEsp,
    [int] $TimeoutSeconds = 120,
    [switch] $Keep,
    [int] $WaitForLock = 1800  # seconds to wait for another session's games lock
)

$ErrorActionPreference = 'Stop'
. "$PSScriptRoot/common.ps1"
$skytest = Join-Path $PSScriptRoot 'skytest.ps1'
$file = Join-Path $RepoRoot 'scenarios/layout-preview.json'
if ($Build) { & "$PSScriptRoot/build.ps1" }
if (-not $NoEsp) { & "$PSScriptRoot/build-esp.ps1" }

$json = & $skytest session -Json -WaitForLock $WaitForLock
if ($LASTEXITCODE) { exit $LASTEXITCODE }
$session = $json | ConvertFrom-Json
$ours = -not $session.Reused
Write-Host "$(if ($ours) { 'Started' } else { 'Reusing' }) the test session (Skyrim pid $($session.Pid), $($session.Start))."
$code = 1
try {
    $ranAt = Get-Date
    & $skytest run $file -Timeout $TimeoutSeconds
    $code = $LASTEXITCODE
    $run = Get-ChildItem (Join-Path $RepoRoot 'out') -Directory -Filter '*-layout-preview' -ErrorAction SilentlyContinue |
        Where-Object CreationTime -GE $ranAt.AddSeconds(-1) | Sort-Object CreationTime | Select-Object -Last 1
    if ($run) { Write-Host "Pictures: $($run.FullName)" }
} finally {
    if (($ours -and -not $Keep) -or $code -eq 2) { & $skytest stop }
}
exit $code
