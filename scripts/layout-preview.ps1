<#
.SYNOPSIS
    Pictures of the garage site as the layout has it, for reviewing a layout change without walking there, on the
    test kit (hidden, never focused). Builds PerkeleRim.esp from tools/esp-gen/layout/garage.json
    (scripts/build-esp.ps1, not deployed to your game), fills scenarios/layout-preview.json's cameras in from the
    layout's pieces (so they follow them), makes sure a test session runs with that ESP (a new ESP starts a new one),
    runs it and prints the folder: out/<time>-layout-preview/, one PNG per view, numbered (outside front and side,
    both ramps from the road and the Satsuma's from its top, inside from the door, each lane and from the back,
    top-down with the roof on and cut away, the parts area from above, down in each pit, the shelves along both
    walls, the bed corner). A session this script started is stopped at the end (-Keep leaves it up).
    Exit code: the scenario's (0 passed, 1 a step failed, 2 Skyrim crashed, exited or hung).
.EXAMPLE
    scripts/layout-preview.ps1
    scripts/layout-preview.ps1 -Keep        # leave the session up for more pictures with skytest.ps1 shot
    scripts/layout-preview.ps1 -NoEsp       # the ESP as last built
    scripts/layout-preview.ps1 -PrepareOnly # only write the filled-in cameras, to check them
#>
param(
    [switch] $Build,
    [switch] $NoEsp,
    [int] $TimeoutSeconds = 180,
    [switch] $Keep,
    [switch] $PrepareOnly,  # only fill the cameras in (out/layout-preview.scenario.json), no ESP, no game
    [int] $WaitForLock = 1800  # seconds to wait for another session's games lock
)

$ErrorActionPreference = 'Stop'
. "$PSScriptRoot/common.ps1"
$skytest = Join-Path $PSScriptRoot 'skytest.ps1'

# The cameras from the layout: {Name} is a piece's position, {@x,y,z} a point in the hall's frame (from the bay
# marker: x toward the open front, y toward the Satsuma's lane), {H} / {H+N} the garage's heading (the marker's).
$layout = Get-Content -Raw (Join-Path $RepoRoot 'tools/esp-gen/layout/garage.json') | ConvertFrom-Json
$pieces = @{}
foreach ($p in $layout.pieces) { $pieces[$p.name] = $p }
$bay = $pieces['PerkeleRimSatsumaBayMarker']
if (-not $bay) { throw "garage.json has no PerkeleRimSatsumaBayMarker: the cameras' {H} and {@x,y,z} are measured from it" }
$heading = [double] $bay.rot[2]
$sin = [Math]::Sin($heading * [Math]::PI / 180); $cos = [Math]::Cos($heading * [Math]::PI / 180)
$inv = [Globalization.CultureInfo]::InvariantCulture
$num = '-?\d+(?:\.\d+)?'
$template = (Get-Content (Join-Path $RepoRoot 'scenarios/layout-preview.json') | Where-Object { $_ -notmatch '^\s*//' }) -join "`n"  # its comments name the tokens
$scenario = [regex]::Replace($template, "\{(H(?:[+-]\d+(?:\.\d+)?)?|@$num,$num,$num|[A-Za-z0-9_]+)\}", {
    param($m)
    $token = $m.Groups[1].Value
    if ($token.StartsWith('@')) {
        $x, $y, $z = $token.Substring(1).Split(',') | ForEach-Object { [double]::Parse($_, $inv) }
        $world = ([double] $bay.pos[0] + $x * $sin - $y * $cos), ([double] $bay.pos[1] + $x * $cos + $y * $sin), ([double] $bay.pos[2] + $z)
        return ($world | ForEach-Object { $_.ToString('0.##', $inv) }) -join ','
    }
    if ($token -match '^H([+-]\d+(?:\.\d+)?)?$') {
        $yaw = $heading + $(if ($Matches[1]) { [double]::Parse($Matches[1], $inv) } else { 0 })
        return (($yaw % 360 + 360) % 360).ToString('0.##', $inv)
    }
    $piece = $pieces[$token]
    if (-not $piece) { throw "scenarios/layout-preview.json names $token, which garage.json doesn't have (renamed? update the camera)" }
    return ($piece.pos | ForEach-Object { ([double] $_).ToString('0.##', $inv) }) -join ','
})
$file = Join-Path $RepoRoot 'out/layout-preview.scenario.json'
New-Item -ItemType Directory -Force (Split-Path $file) | Out-Null
if ($scenario -match '\{[@A-Za-z][^{}"]*\}') { throw "scenarios/layout-preview.json: $($Matches[0]) isn't a token the script fills in ({Name}, {@x,y,z}, {H}, {H+N})" }
[IO.File]::WriteAllText($file, $scenario)
if ($PrepareOnly) { Write-Host "Cameras: $file"; exit 0 }

# The ESP first: build.ps1 would build a stale one again itself.
if (-not $NoEsp) { & "$PSScriptRoot/build-esp.ps1" }
if ($Build) { & "$PSScriptRoot/build.ps1" }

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
