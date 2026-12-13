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
    -Stand runs scenarios/satsuma-stand.json instead (stripped over its pit, fully built, the four wheels taken off, then
    half built so the build ends with no wheel on and leaves the car up on its stand, saved and loaded, then the four
    wheels fitted outside a build) into out/<time>-satsuma-stand/, printing and failing as -StrippedFull does, with the
    joints watched from the half build's start, and failing too when the build didn't leave the car on its stand, the
    load didn't put it back up there or the fourth wheel didn't let it down.
    -StandRestart does the same across an MSC restart: scenarios/satsuma-stand-restart-save.json (the stand build, saved),
    then both games restarted (skytest session -Restart, a new MSC run), then scenarios/satsuma-stand-restart-load.json
    (the save loaded, the half build put back onto the car from the save, then the four wheels fitted) into
    out/<time>-satsuma-stand-restart/, with the first MSC run's log beside it as msc-save.log. Fails as -Stand does, and
    prints what the vehicle link and the hold did with the Satsuma from the new MSC run's start to the handover.
    -Slope runs scenarios/satsuma-slope.json instead (the car summoned onto the Satsuma's ramp by the garage, stripped,
    then full) into out/<time>-satsuma-slope/, printing and failing as -StrippedFull does, and failing too when the hold
    didn't tilt the car with the ramp.
    -HalfFit runs scenarios/satsuma-half-fit.json instead (stripped over its pit, half built from bare so the build ends
    with no wheel on and leaves the car up on its stand, then the four wheels fitted outside a build onto its bare hubs)
    into out/<time>-satsuma-half-fit/, printing and failing as -StrippedFull does, with the joints watched from the half
    build's start, and failing too when the build didn't leave the car on its stand or the fourth wheel let it down onto
    hubs with no brake (no "on hubs not ready" line).
    -Seated runs scenarios/load-refits-seated.json instead (stripped and built whole, saved; Kumpo into the
    driver's seat, the bumper off, the save loaded) into out/<time>-load-refits-seated/, and fails when the load's refit
    held the car with him in it or didn't say it left the hold out.
    -Repair runs scenarios/satsuma-repair.json instead (built ready, every body panel dented, the front left corner bent
    and the head gasket damaged and worn, then `satsuma repair`; then the left door dented again, MSC's own save and a
    load of it, and a second repair) into out/<time>-satsuma-repair/. It fails without the repair's lines for each,
    when the first repair doesn't straighten exactly one corner, when a panel is more than 1 mm off the game's undamaged
    mesh after the first repair, when after the load the left door isn't dented or another panel is more than 1 mm
    off, when the second repair doesn't put back the door alone with no corner to straighten, or when a panel is more
    than 1 mm off after it. Last, the right door is dented and the Workshop menu's Repair the Satsuma picked: the run
    fails when that isn't answered ok with its line on Skyrim's HUD, or doesn't put back the right door alone.
    Every hold run fails as well on a "held again" line with the car moving (something let go of the car and it was
    already falling or turning when the hold caught it), when the car spun faster than 0.75 rad/s in the 3 s after a
    let-down onto its wheels (it tipped onto them: it may still end upright), and on a let-down that ran out of steps.
    On flat ground (every run but -Slope, where the car rolls off the ramp once let down) it fails too on a let-down
    that let go by any rule but its tyres' raycasts (three down), and when the car tipped more than 2 degrees from how
    it was let go in those 3 s (a tip's spin is damped as it lands, so the spin check alone missed one at 0.56 rad/s).
    Exit code: the scenario's (0 passed, 1 a check failed, 2 Skyrim crashed, exited or hung).
.EXAMPLE
    scripts/satsuma-test.ps1
    scripts/satsuma-test.ps1 -Build -Keep
    scripts/satsuma-test.ps1 -Full
    scripts/satsuma-test.ps1 -HalfMounted
    scripts/satsuma-test.ps1 -ReadyDoorOpen
    scripts/satsuma-test.ps1 -ReadyFlipped
    scripts/satsuma-test.ps1 -StrippedFull
    scripts/satsuma-test.ps1 -Stand
    scripts/satsuma-test.ps1 -StandRestart
    scripts/satsuma-test.ps1 -HalfFit
    scripts/satsuma-test.ps1 -Seated
    scripts/satsuma-test.ps1 -Slope
    scripts/satsuma-test.ps1 -Repair
#>
param(
    [switch] $Build,
    [switch] $Full,
    [switch] $HalfMounted,
    [switch] $ReadyDoorOpen,
    [switch] $ReadyFlipped,
    [switch] $StrippedFull,
    [switch] $Stand,
    [switch] $StandRestart,
    [switch] $HalfFit,
    [switch] $Seated,
    [switch] $Slope,
    [switch] $Repair,
    [int] $TimeoutSeconds = 300,
    [switch] $Keep,
    [int] $WaitForLock = 1800  # seconds to wait for another session's games lock
)

$ErrorActionPreference = 'Stop'
. "$PSScriptRoot/common.ps1"
$skytest = Join-Path $PSScriptRoot 'skytest.ps1'
if ($Full -and -not $PSBoundParameters.ContainsKey('TimeoutSeconds')) { $TimeoutSeconds = 1500 }  # pr.satsuma full takes minutes
if ($HalfMounted -and -not $PSBoundParameters.ContainsKey('TimeoutSeconds')) { $TimeoutSeconds = 2700 }  # ready, full and ready again
$holdRun = $StrippedFull -or $Stand -or $StandRestart -or $HalfFit -or $Slope  # runs whose start is the build's hold, not ready's
$readyRun = $ReadyDoorOpen -or $ReadyFlipped -or $holdRun
if (($readyRun -or $Seated -or $Repair) -and -not $PSBoundParameters.ContainsKey('TimeoutSeconds')) { $TimeoutSeconds = 2700 }  # a whole build, then a load
$scenario = if ($Repair) { 'satsuma-repair' } elseif ($Seated) { 'load-refits-seated' } elseif ($StandRestart) { 'satsuma-stand-restart' } elseif ($Stand) { 'satsuma-stand' } elseif ($HalfFit) { 'satsuma-half-fit' } elseif ($Slope) { 'satsuma-slope' } elseif ($StrippedFull) { 'satsuma-stripped-full' } elseif ($ReadyFlipped) { 'satsuma-ready-flipped' } elseif ($ReadyDoorOpen) { 'satsuma-ready-door-open' } elseif ($HalfMounted) { 'satsuma-half-mounted' } elseif ($Full) { 'satsuma-full' } else { 'satsuma' }
$views = if ($HalfMounted -or $readyRun -or $Seated -or $Repair) { @() } elseif ($Full) { @('full') } else { @('bare', 'half') }  # half-mounted's MSC views are pr.mscshot's
$file = Join-Path $RepoRoot "scenarios/$(if ($StandRestart) { 'satsuma-stand-restart-load' } else { $scenario }).json"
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
    $saveLines = @()
    if ($StandRestart) {
        # The stand build saved, then a new MSC run (both games restarted: skytest restarts them together) for the load.
        & $skytest run (Join-Path $RepoRoot 'scenarios/satsuma-stand-restart-save.json') -Timeout $TimeoutSeconds
        $code = $LASTEXITCODE
        $saveRun = Get-ChildItem (Join-Path $RepoRoot 'out') -Directory -Filter '*-satsuma-stand-restart-save' -ErrorAction SilentlyContinue |
            Where-Object CreationTime -GE $ranAt.AddSeconds(-1) | Sort-Object CreationTime | Select-Object -Last 1
        $saveLines = @(Get-Content $mscLog -ErrorAction SilentlyContinue | Select-Object -Skip $logFrom)
        if ($saveRun -and (Test-Path $mscLog)) { Copy-Item -Force $mscLog (Join-Path $saveRun.FullName 'msc.log') }
        if ($code -ne 0) { throw "the stand save run failed (exit $code): $(if ($saveRun) { $saveRun.FullName })" }
        Write-Host 'Restarting both games for a new MSC run.'
        $json = & $skytest session -Restart -Json -WaitForLock $WaitForLock
        if ($LASTEXITCODE) { $code = $LASTEXITCODE; throw 'the session did not start again' }
        $session = $json | ConvertFrom-Json
        $ranAt = Get-Date
        $logFrom = 0  # a new MSC run: a new log
    }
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
        if ($saveLines) { $saveLines | Set-Content -Encoding utf8 (Join-Path $run.FullName 'msc-save.log') }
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
                # Tipped onto its wheels as it was let down (upright again by the end, maybe, the "car up" check above passing).
                ($_ -match 'satsuma: hold: at the end .*, at most (\d+[.,]\d+) m/s and (\d+[.,]\d+) rad/s in the \d+ s after it was let down' -and
                    [double]($Matches[2] -replace ',', '.') -gt 0.75) -or
                # On flat ground: let go by its tyres' raycasts only (the other rules are for a pit's edge, a twisted
                # ramp, lagging flags), and not tipped from how it was let go.
                (-not $Slope -and $_ -match 'satsuma: hold: .*the car let down onto its \d wheels.* let go on (?!\d tyres down by their raycasts)') -or
                (-not $Slope -and $_ -match 'satsuma: hold: at the end .*, tipped at most (\d+[.,]\d+) degrees from how it was let go' -and
                    [double]($Matches[1] -replace ',', '.') -gt 2) -or
                $_ -match 'satsuma: hold: .*the car not let down: out of steps' -or
                $_ -match 'satsuma: hold: .*(the build stopped stepping|the build ended with the car held)|without its wheel|didn.t turn all the way in: .*oil' -or
                # Caught again while already falling or turning: the hold had let it go for a moment.
                ($_ -match 'satsuma: hold: .* at (\d+[.,]\d+) m/s, (\d+[.,]\d+) rad/s: held again' -and
                    ([double]($Matches[1] -replace ',', '.') -gt 0 -or [double]($Matches[2] -replace ',', '.') -gt 0))
            })
            if (-not ($lines -match 'satsuma: hold: at the end the lowest part')) { $bad += 'the build never said where it left the car (no "satsuma: hold: at the end" line)' }
            if ($Stand -or $StandRestart -or $HalfFit) {
                if (-not (@($lines) + @($saveLines) -match 'satsuma: hold: the build done with [0-3] of 4 wheels on: the car left up on its stand')) { $bad += 'the build didn''t leave the car on its stand (no "left up on its stand" line)' }
                if (-not $HalfFit -and -not ($lines -match 'satsuma: hold: the car put back up on the stand it was saved on')) { $bad += 'the load didn''t put the car back up on its stand (no "put back up on the stand it was saved on" line)' }
                if ($HalfFit) {
                    if (-not ($lines -match 'satsuma: hold: all four wheels on, but on hubs not ready for them')) { $bad += 'the wheels on bare hubs didn''t keep the car on its stand (no "on hubs not ready" line)' }
                    if ($lines -match 'satsuma: hold: all four wheels on, off its stand') { $bad += 'the car was let down onto wheels on bare hubs' }
                }
                elseif (-not ($lines -match 'satsuma: hold: all four wheels on, off its stand: the car let down onto its 4 wheels')) { $bad += 'the fourth wheel didn''t let the car down off its stand' }
            }
            if ($StandRestart) {
                $newRun = @(Get-Content $mscLog -ErrorAction SilentlyContinue | Select-Object -Skip $logFrom)
                if (-not ($newRun -match 'PerkeleRim: load: the Satsuma at the save, from another MSC run')) { $bad += 'the load didn''t rebuild the Satsuma from another MSC run (no "from another MSC run" line)' }
                # From the new MSC run's start to the handover's stand: did the car drop onto its belly meanwhile?
                $handover = -1
                for ($i = 0; $i -lt $newRun.Count; $i++) { if ($newRun[$i] -match 'satsuma: hold: the car put back up on the stand it was saved on') { $handover = $i; break } }
                Write-Host 'The Satsuma from the new MSC run''s start to its stand at the handover:'
                @($newRun[0..([math]::Max(0, $(if ($handover -ge 0) { $handover } else { $newRun.Count - 1 })))] |
                    Where-Object { $_ -match 'PerkeleRim: (vehicle: .*(Satsuma|satsuma)|load: |satsuma: hold: )' }) | Select-Object -Last 40 | ForEach-Object { Write-Host "  $_" }
            }
            if ($Slope) {
                $tilt = @($lines | ForEach-Object {
                    if ($_ -match 'satsuma: hold: .*, tilted (\d+[.,]\d+) degrees as the ground under its wheels slopes') { [double]($Matches[1] -replace ',', '.') } })
                if (-not ($tilt | Where-Object { $_ -ge 4 -and $_ -le 11 })) { $bad += "the hold didn't tilt the car with the ramp (tilted: $(if ($tilt) { $tilt -join ', ' } else { 'no line' }); the ramp is about 7 degrees)" }
            }
            # A joint that broke once ready started (its first line, the parts from the shop): a part knocked off by the
            # build itself (the left fender against the ground under a car on its belly). Breaks before it are the
            # scenario's own (the loosened door opened, the car tipped).
            $after = @(Get-Content $mscLog -ErrorAction SilentlyContinue | Select-Object -Skip $logFrom)
            $readyAt = -1
            $start = if ($holdRun) { 'PerkeleRim: satsuma: hold: the car taken for the build' } else { 'PerkeleRim: satsuma ready: (from the shop|nothing needed from the shop)' }
            # -Stand: the wheels taken off drop the car onto its brakes after the full build; the build that counts is
            # the half one after that.
            $from = 0
            if ($Stand) { for ($i = 0; $i -lt $after.Count; $i++) { if ($after[$i] -match 'PerkeleRim: satsuma remove: took off') { $from = $i; break } } }
            for ($i = $from; $i -lt $after.Count; $i++) { if ($after[$i] -match $start) { $readyAt = $i; break } }
            if ($readyAt -lt 0) { $bad += $(if ($holdRun) { 'the build never held the car (no "satsuma: hold: the car taken for the build" line)' } else { 'ready never started (no "satsuma ready: ... from the shop" line)' }) }
            else { $bad += @($after[$readyAt..($after.Count - 1)] | Where-Object { $_ -match 'PerkeleRim: satsuma: .*: its joint broke' }) }
            if ($bad) {
                Write-Host "The $scenario build isn't clean:" -ForegroundColor Red
                $bad | ForEach-Object { Write-Host "  $_" -ForegroundColor Red }
                if ($code -eq 0) { $code = 1 }
            }
        }
        if ($Seated) {
            # From the bumper coming off (Kumpo in the seat by then) on: the refit leaves the hold out, never takes the car.
            $after = @(Get-Content $mscLog -ErrorAction SilentlyContinue | Select-Object -Skip $logFrom)
            $off = -1
            for ($i = 0; $i -lt $after.Count; $i++) { if ($after[$i] -match 'PerkeleRim: satsuma remove: took off') { $off = $i; break } }
            $bad = @()
            if ($off -lt 0) { $bad += 'the bumper never came off (no "satsuma remove: took off" line)' }
            else {
                $lines = @($after[$off..($after.Count - 1)] | Where-Object { $_ -match 'PerkeleRim: (satsuma: hold: |satsuma: refit|load: )' })
                $lines | Select-Object -First 30 | ForEach-Object { Write-Host "  $_" }
                if (-not ($lines -match 'satsuma: hold: Kumpo sits in the car: the build goes on without holding it')) { $bad += 'the refit didn''t say it left the hold out for Kumpo in the car' }
                $bad += @($lines | Where-Object { $_ -match 'satsuma: hold: the car taken for the build' })
            }
            if ($bad) {
                Write-Host "The seated refit isn't clean:" -ForegroundColor Red
                $bad | ForEach-Object { Write-Host "  $_" -ForegroundColor Red }
                if ($code -eq 0) { $code = 1 }
            }
        }
        if ($Repair) {
            # The repair's lines, then every panel within the tolerance of its undamaged mesh after the repair and after
            # MSC's save and its load ("satsuma repair check: <panel> ... nearest '<mesh>' mean <m> max <m> moved <n>").
            $after = @(Get-Content $mscLog -ErrorAction SilentlyContinue | Select-Object -Skip $logFrom)
            $after | Where-Object { $_ -match 'PerkeleRim: (satsuma (dent|break|repair): |model: Satsuma |save: |workshop: )' } | ForEach-Object { Write-Host "  $_" }
            $bad = @()
            $need = [ordered]@{
                'satsuma dent: [1-9]\d* panels dented' = 'the spike dented no panel'
                'satsuma repair: car body\S* back to datsun_body ' = 'the car body wasn''t put back to its undamaged mesh'
                'satsuma repair: FL suspension straightened' = 'the front left corner wasn''t straightened'
                'satsuma repair: Headgasket repaired, damage cleared, wear 15 -> 100' = 'the head gasket wasn''t repaired to full'
                'model: Satsuma read again' = 'the body wasn''t sent to Skyrim again'
            }
            foreach ($k in $need.Keys) { if (-not ($after -match $k)) { $bad += "$($need[$k]) (no `"$k`" line)" } }
            function Find-Line($pattern, $from) { for ($i = $from; $i -lt $after.Count; $i++) { if ($after[$i] -match $pattern) { return $i } }; -1 }
            $repaired = Find-Line 'PerkeleRim: satsuma repair: done' 0
            $saved = Find-Line 'PerkeleRim: save: MSC''s own save written' ([math]::Max(0, $repaired))
            $loaded = Find-Line 'PerkeleRim: save: (Skyrim is loading, )?MSC continues its game' ([math]::Max(0, $saved))
            $again = Find-Line 'PerkeleRim: satsuma repair: done' ([math]::Max(0, $loaded))
            $menu = if ($again -ge 0) { Find-Line 'PerkeleRim: satsuma repair: done' ($again + 1) } else { -1 }
            if ($repaired -lt 0) { $bad += 'the repair never finished (no "satsuma repair: done" line)' }
            elseif ($after[$repaired] -notmatch 'done, \d+ panels, 1 suspension corners, ') { $bad += "the first repair didn't straighten exactly the one bent corner: $($after[$repaired])" }
            if ($saved -lt 0) { $bad += 'MSC''s own save wasn''t written (no "save: MSC''s own save written" line)' }
            if ($loaded -lt 0) { $bad += 'MSC didn''t continue its game from the load (no "MSC continues its game" line)' }
            # After the load the left door, dented again before the save, has to be dented: the load read what the save wrote.
            $door = 'satsuma repair check: Body/pivot_door_left/'
            foreach ($span in @(@('after the repair', $repaired, $saved, ''), @('after the load', $loaded, $again, $door), @('after the second repair', $again, ($after.Count - 1), ''))) {
                if ($span[1] -lt 0 -or $span[2] -lt 0) { continue }
                $panels = @($after[$span[1]..$span[2]] | Where-Object { $_ -match 'satsuma repair check: \S' })
                if (-not ($panels -match 'satsuma repair check: Body/car body\(')) { $bad += "no check of the car body $($span[0])" }
                if ($span[3] -and -not ($panels | Where-Object { $_.Contains($span[3]) })) { $bad += "no check of the left door $($span[0])" }
                foreach ($l in $panels) {
                    $dented = $span[3] -and $l.Contains($span[3])
                    if ($l -match "nearest '[^']*' mean [\d.,]+ max ([\d.,]+)") {
                        $off = [double]($Matches[1] -replace ',', '.') -gt 0.001
                        if ($off -and -not $dented) { $bad += "$($span[0]), more than 1 mm off: $l" }
                        if ($dented -and -not $off) { $bad += "$($span[0]), the left door isn't dented, so the load didn't read what the save wrote: $l" }
                    }
                    else { $bad += "$($span[0]), no undamaged mesh near: $l" }
                }
            }
            if ($again -lt 0) { $bad += 'no second repair after the load (no "satsuma repair: done" line after it)' }
            else {
                if ($after[$again] -notmatch 'done, 1 panels, 0 suspension corners, ') { $bad += "the second repair after the load didn't put back the one panel alone (or found a bent corner): $($after[$again])" }
                if ($loaded -lt 0 -or -not ($after[$loaded..$again] -match 'satsuma repair: door left\S* back to door_left ')) { $bad += 'the second repair didn''t put the left door back' }
            }
            # The Workshop menu's Repair the Satsuma, after the right door was dented.
            if ($menu -lt 0) { $bad += 'no repair from the Workshop menu (no third "satsuma repair: done" line)' }
            else {
                if ($after[$menu] -notmatch 'done, 1 panels, 0 suspension corners, ') { $bad += "the menu's repair didn't put back the one panel alone (or found a bent corner): $($after[$menu])" }
                if (-not ($after[$again..$menu] -match 'satsuma repair: door right\S* back to door_right ')) { $bad += 'the menu''s repair didn''t put the right door back' }
                if (-not ($after[$menu..($after.Count - 1)] -match 'workshop: repair the Satsuma: done')) { $bad += 'the menu''s repair wasn''t answered done (no "workshop: repair the Satsuma: done" line)' }
            }
            if ($bad) {
                Write-Host "The repair isn't clean:" -ForegroundColor Red
                $bad | ForEach-Object { Write-Host "  $_" -ForegroundColor Red }
                if ($code -eq 0) { $code = 1 }
            }
        }
        Write-Host "Results and pictures: $($run.FullName)"
    }
} catch {
    Write-Host "FAILED: $_" -ForegroundColor Red  # exit with the run's own code (2: a game crashed)
    if ($code -eq 0) { $code = 1 }
} finally {
    if (($ours -and -not $Keep) -or $code -eq 2) { & $skytest stop }
    if ($setSave) { Remove-Item Env:PERKELERIM_MSC_SAVE -ErrorAction SilentlyContinue }
}
exit $code
