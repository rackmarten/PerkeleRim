<#
.SYNOPSIS
    The Satsuma drawn in Skyrim as MSC has it built, on the test kit (hidden, never focused): makes sure a test session
    runs (scripts/skytest.ps1 session; one already up for this build is reused), then runs scenarios/satsuma.json (the
    Satsuma brought in front of Kumpo bare, as the starter save has it, then half built through MSC's own assembly) and
    copies MSC's own views of it (PerkeleRim_shot_bare.png, PerkeleRim_shot_half.png) and MSC's log next to Skyrim's
    pictures in out/<time>-satsuma/, as msc-bare.png and msc-half.png beside bare-kumpo.png and half-kumpo.png. A session
    this script started is stopped at the end (-Keep leaves it up). A session it starts plays a copy of the starter MSC
    save (launcher/saves/MSC, as %LOCALAPPDATA%\PerkeleRim\msc-saves\satsuma-fresh, scripts/satsuma-garage-test.ps1's;
    PERKELERIM_MSC_SAVE when set names another), so the player's own save is kept aside and put back at the stop
    whatever MSC writes meanwhile. Run it in a fresh session: a session's Satsuma stays half built.
    -Full runs scenarios/satsuma-full.json instead (the stock car built and bolted, its engine and wheels in, checked through MSC's database,
    then moved) into out/<time>-satsuma-full/, with MSC's view as msc-full.png.
    -HalfMounted runs scenarios/satsuma-half-mounted.json instead (the car built and readied, the battery and a headlight
    left half mounted as a handover left them, then full and ready again, the headlight back on and MSC's electrics on
    with the key) into out/<time>-satsuma-half-mounted/, and prints ready's lines and what full found half mounted.
    -ReadyDoorOpen runs scenarios/satsuma-ready-door-open.json instead (half built, the right door unbolted and swung
    open, then ready: the car must come out upright and whole) into out/<time>-satsuma-ready-door-open/, and prints the
    lids full shut, what it moved out of a part's place, the build hold's lines (satsuma: hold: ...), the wheels it
    couldn't fit and the tyres; it fails too when the hold let go of the car mid-build, a wheel stayed off, the oil
    filter didn't screw in, the lowest part ended under the ground under the wheels or a part's joint broke after ready
    started. A part moved out of its place is printed but expected (opening the loosened door breaks it and the right
    fender off).
    -ReadyFlipped runs scenarios/satsuma-ready-flipped.json instead (half built, the right door swung open still bolted,
    the car tipped onto its roof, then ready: it must come out upright and whole) into out/<time>-satsuma-ready-flipped/,
    printing and failing as -ReadyDoorOpen does.
    -StrippedFull runs scenarios/satsuma-stripped-full.json instead (stripped over its pit, no rims on it, then full: the
    car must come out upright on its wheels with nothing in the floor) into out/<time>-satsuma-stripped-full/, printing
    and failing as -ReadyDoorOpen does, with the joints watched from the build's start.
    Exit code: the scenario's (0 passed, 1 a check failed, 2 Skyrim crashed, exited or hung).
.EXAMPLE
    scripts/satsuma-test.ps1
    scripts/satsuma-test.ps1 -Build -Keep
    scripts/satsuma-test.ps1 -Full
    scripts/satsuma-test.ps1 -HalfMounted
    scripts/satsuma-test.ps1 -ReadyDoorOpen
    scripts/satsuma-test.ps1 -ReadyFlipped
    scripts/satsuma-test.ps1 -StrippedFull
#>
param(
    [switch] $Build,
    [switch] $Full,
    [switch] $HalfMounted,
    [switch] $ReadyDoorOpen,
    [switch] $ReadyFlipped,
    [switch] $StrippedFull,
    [int] $TimeoutSeconds = 300,
    [switch] $Keep,
    [int] $WaitForLock = 1800  # seconds to wait for another session's games lock
)

$ErrorActionPreference = 'Stop'
. "$PSScriptRoot/common.ps1"
$skytest = Join-Path $PSScriptRoot 'skytest.ps1'
if ($Full -and -not $PSBoundParameters.ContainsKey('TimeoutSeconds')) { $TimeoutSeconds = 1500 }  # pr.satsuma full takes minutes
if ($HalfMounted -and -not $PSBoundParameters.ContainsKey('TimeoutSeconds')) { $TimeoutSeconds = 2700 }  # ready, full and ready again
$readyRun = $ReadyDoorOpen -or $ReadyFlipped -or $StrippedFull
if ($readyRun -and -not $PSBoundParameters.ContainsKey('TimeoutSeconds')) { $TimeoutSeconds = 2700 }  # half, then ready
$scenario = if ($StrippedFull) { 'satsuma-stripped-full' } elseif ($ReadyFlipped) { 'satsuma-ready-flipped' } elseif ($ReadyDoorOpen) { 'satsuma-ready-door-open' } elseif ($HalfMounted) { 'satsuma-half-mounted' } elseif ($Full) { 'satsuma-full' } else { 'satsuma' }
$views = if ($HalfMounted -or $readyRun) { @() } elseif ($Full) { @('full') } else { @('bare', 'half') }  # half-mounted's MSC views are pr.mscshot's
$file = Join-Path $RepoRoot "scenarios/$scenario.json"
if ($Build) { & "$PSScriptRoot/build.ps1" }
$msc = Get-RequiredSetting (Get-LocalConfig) 'MscPath'  # before the session: a missing setting mustn't leave it holding the lock
$setSave = $false
if (-not $env:PERKELERIM_MSC_SAVE) {
    $fresh = Join-Path $env:LOCALAPPDATA 'PerkeleRim\msc-saves\satsuma-fresh'
    if (-not (Test-Path (Join-Path $fresh 'defaultES2File.txt'))) {
        New-Item -ItemType Directory -Force $fresh | Out-Null
        Copy-Item (Join-Path $RepoRoot 'launcher/saves/MSC/*') $fresh
        Write-Host "Made the fresh MSC save in $fresh."
    }
    $env:PERKELERIM_MSC_SAVE = 'satsuma-fresh'
    $setSave = $true  # taken off again at the end: in an interactive shell it would outlive the script
}

$json = & $skytest session -Json -WaitForLock $WaitForLock
if ($LASTEXITCODE) {
    $failed = $LASTEXITCODE
    if ($setSave) { Remove-Item Env:PERKELERIM_MSC_SAVE -ErrorAction SilentlyContinue }
    exit $failed
}
$session = $json | ConvertFrom-Json
$ours = -not $session.Reused
Write-Host "$(if ($ours) { 'Started' } else { 'Reusing' }) the test session (Skyrim pid $($session.Pid), $($session.Start))."
$code = 1
try {
    $ranAt = Get-Date
    $mscLog = Join-Path $msc 'output_log.txt'
    $logFrom = if (Test-Path $mscLog) { @(Get-Content $mscLog).Count } else { 0 }  # a reused session's MSC log has earlier runs in it
    & $skytest run $file -Timeout $TimeoutSeconds
    $code = $LASTEXITCODE
    $run = Get-ChildItem (Join-Path $RepoRoot 'out') -Directory -Filter "*-$scenario" -ErrorAction SilentlyContinue |
        Where-Object CreationTime -GE $ranAt.AddSeconds(-1) | Sort-Object CreationTime | Select-Object -Last 1
    if ($run) {
        foreach ($name in $views) {
            $shot = Join-Path $msc "PerkeleRim_shot_$name.png"
            if ((Test-Path $shot) -and (Get-Item $shot).LastWriteTime -ge $ranAt) { Copy-Item -Force $shot (Join-Path $run.FullName "msc-$name.png") }
            else { Write-Host "MSC saved no view for $name in this run." -ForegroundColor Yellow }
        }
        $log = Join-Path $msc 'output_log.txt'
        if (Test-Path $log) { Copy-Item -Force $log (Join-Path $run.FullName 'msc.log') }
        Get-Content (Join-Path $msc 'output_log.txt') -ErrorAction SilentlyContinue | Select-String 'PerkeleRim: satsuma: ' | Select-Object -Last 30 | ForEach-Object { $_.Line }
        # The joint watch: a fitted part whose joint broke, what hit it, and parts that came off (none in a good build).
        $joints = @(Get-Content $mscLog -ErrorAction SilentlyContinue | Select-Object -Skip $logFrom |
            Select-String 'PerkeleRim: satsuma: .*(joint broke|hit before its joint|came off the car|switched off on the car)' | ForEach-Object { $_.Line })
        Write-Host "Joint watch: $(if ($joints) { "$($joints.Count) lines" } else { 'no joint broke, nothing came off' })"
        $joints | Select-Object -First 30 | ForEach-Object { Write-Host "  $_" }
        if ($HalfMounted) {
            # What full found half mounted, and ready's battery lines and verdict ("satsuma ready: FAILED: ..." when MSC misses anything).
            Get-Content $mscLog -ErrorAction SilentlyContinue | Select-Object -Skip $logFrom |
                Select-String 'PerkeleRim: (satsuma: full: .*(half mounted|lies on the car loose|has no Remove part)|satsuma: .*takes its part only with|satsuma halfmount|satsuma ready: (battery|FAILED|MSC.s electrics|at the end|after the build))' |
                ForEach-Object { Write-Host "  $($_.Line)" }
        }
        if ($readyRun) {
            # What full shut, moved out of the way and held still, the build's last line, the wheels it couldn't fit, bolts
            # that didn't turn (the oil filter's among them before), the tyres and ready's verdict.
            $lines = @(Get-Content $mscLog -ErrorAction SilentlyContinue | Select-Object -Skip $logFrom |
                Select-String 'PerkeleRim: satsuma: full: .*(shut before the pass|out of its place before|without its wheel|didn.t turn all the way|parts put on in)|PerkeleRim: satsuma: hold: |PerkeleRim: satsuma ready: (FAILED|at the end|tyres)' |
                ForEach-Object { $_.Line })
            $lines | ForEach-Object { Write-Host "  $_" }
            # Held upright and lifted for the whole build: the hold letting go mid-build, a wheel left off, or a part ending
            # under the ground under the wheels (a fender let down into the floor) means the car wasn't. A part moved out
            # of its place is printed but expected: opening the loosened door breaks it and the right fender off before
            # ready, and ready clears their places.
            $bad = @($lines | Where-Object {
                ($_ -match 'satsuma: hold: at the end the lowest part, .*, ([-+]\d+[.,]\d+) m over' -and [double]($Matches[1] -replace ',', '.') -lt -0.1) -or
                ($_ -match 'satsuma: hold: at the end .* the car up (-?\d+[.,]\d+)' -and [double]($Matches[1] -replace ',', '.') -lt 0.95) -or
                $_ -match 'satsuma: hold: .*(the build stopped stepping|the build ended with the car held)|without its wheel|didn.t turn all the way in: .*oil'
            })
            if (-not ($lines -match 'satsuma: hold: at the end the lowest part')) { $bad += 'the build never said where it left the car (no "satsuma: hold: at the end" line)' }
            # A joint that broke once ready started (its first line, the parts from the shop): a part knocked off by the
            # build itself (the left fender against the ground under a car on its belly). Breaks before it are the
            # scenario's own (the loosened door opened, the car tipped).
            $after = @(Get-Content $mscLog -ErrorAction SilentlyContinue | Select-Object -Skip $logFrom)
            $readyAt = -1
            $start = if ($StrippedFull) { 'PerkeleRim: satsuma: hold: the car taken for the build' } else { 'PerkeleRim: satsuma ready: (from the shop|nothing needed from the shop)' }
            for ($i = 0; $i -lt $after.Count; $i++) { if ($after[$i] -match $start) { $readyAt = $i; break } }
            if ($readyAt -lt 0) { $bad += $(if ($StrippedFull) { 'the build never held the car (no "satsuma: hold: the car taken for the build" line)' } else { 'ready never started (no "satsuma ready: ... from the shop" line)' }) }
            else { $bad += @($after[$readyAt..($after.Count - 1)] | Where-Object { $_ -match 'PerkeleRim: satsuma: .*: its joint broke' }) }
            if ($bad) {
                Write-Host "The $scenario build isn't clean:" -ForegroundColor Red
                $bad | ForEach-Object { Write-Host "  $_" -ForegroundColor Red }
                if ($code -eq 0) { $code = 1 }
            }
        }
        Write-Host "Results and pictures: $($run.FullName)"
    }
} finally {
    if (($ours -and -not $Keep) -or $code -eq 2) { & $skytest stop }
    if ($setSave) { Remove-Item Env:PERKELERIM_MSC_SAVE -ErrorAction SilentlyContinue }
}
exit $code
