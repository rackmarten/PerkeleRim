<#
.SYNOPSIS
    Drives the built Satsuma out of the garage and along the road (scenarios/satsuma-drive.json) on the test kit (hidden,
    never focused), and checks the creep out: first gear at about 8 km/h from the pit, across the lane, out of the hall and down
    the ramp onto the road. Makes sure a test session runs (scripts/skytest.ps1 session; one already up for this build is
    reused, but the scenario wants a fresh one: the Satsuma stays built), runs the scenario, then reads MSC's log for the
    creep's wheels ("autodrive: wheels creeping: ...": for each, the frames it was off the ground, MSC's Wheel.onGroundDown,
    and its peak roadTorqueImpulse) and prints them. On a flat floor and ramp no wheel leaves the ground at a creep; one
    dropping into a crack between floor tiles (MSC's collision island had one about 1 wide at every seam) or off a lip
    does. The torque peaks are for reading only: at full throttle they are mostly the wheel's own drive (12 and more
    setting off in first on a flat floor). On the road it fails a stop with the throttle on ("autodrive: stopped on the
    way"), and at the end it wants the tune undone when Skyrim takes Kumpo back ("Skyrim has the player: suspension, grip
    and brakes back as MSC has them"). Its settle probes ("settle: Satsuma ...", SettleProbe) want the body still standing
    with Kumpo in it and settled within a second, one overshoot at most, after a push down at its front and after the
    stop at the far end. -Scenario satsuma-riverwood drives on to Riverwood and back instead
    (scenarios/satsuma-riverwood.json), which doesn't pass every time yet. Results in out/<time>-<scenario>/, with MSC's
    log of the run (msc.log).
    The session plays a copy of the starter My Summer Car save (launcher/saves/MSC, PERKELERIM_MSC_SAVE unless already
    set), never your own: a test session of yours already up is stopped first, since a running one is reused whatever
    save it plays. The session is stopped at the end (-Keep leaves it up).
    Exit code: 0 passed, the scenario and no wheel off the ground creeping out (-MaxOffFrames); 1 a step failed, the
    creep's wheels are missing or one left the ground, it stopped on the road with the throttle on, or the hand-back
    didn't put the axles, the low colliders and the body collider back as MSC had them or the car moved after it, or
    the body hopped at rest or kept swinging after a bump or a stop; 2 Skyrim crashed, exited or hung.
.EXAMPLE
    scripts/satsuma-drive-test.ps1
    scripts/satsuma-drive-test.ps1 -Build -Keep
    scripts/satsuma-drive-test.ps1 -Scenario satsuma-riverwood -TimeoutSeconds 2700
#>
param(
    [ValidateSet('satsuma-drive', 'satsuma-riverwood')] [string] $Scenario = 'satsuma-drive',
    [switch] $Build,
    [int] $MaxOffFrames = 0,  # frames a wheel may be off the ground creeping out
    [double] $SettleSeconds = 1.0,  # after a bump or a stop, pitch, roll and heave settle within this
    [int] $MaxOvershoots = 1,
    [double] $RestDegrees = 0.3,  # pitch and roll may swing this much standing with Kumpo in it
    [double] $RestCm = 0.5,  # and the wheels' mean compression this much
    [int] $TimeoutSeconds = 1800,  # building the Satsuma whole takes most of it
    [switch] $Keep,
    [int] $WaitForLock = 1800  # seconds to wait for another session's games lock
)

$ErrorActionPreference = 'Stop'
. "$PSScriptRoot/common.ps1"
$skytest = Join-Path $PSScriptRoot 'skytest.ps1'
$file = Join-Path $RepoRoot "scenarios/$Scenario.json"
if ($Build) { & "$PSScriptRoot/build.ps1" }

$ownSave = -not $env:PERKELERIM_MSC_SAVE
$code = 1
$ours = $false
try {
    try { & $skytest stop | Out-Null } catch { }  # yours, up on another save, would be reused; another's is left alone
    if ($ownSave) { $env:PERKELERIM_MSC_SAVE = Join-Path $RepoRoot 'launcher/saves/MSC' }  # a copy of the starter save, not yours
    $global:LASTEXITCODE = 0  # the kit's session sets no exit code of its own: the last command's would read as a failed start
    $json = & $skytest session -Json -WaitForLock $WaitForLock
    if ($LASTEXITCODE) { $code = $LASTEXITCODE; exit $code }  # the finally below still runs
    $session = $json | ConvertFrom-Json
    $ours = -not $session.Reused
    Write-Host "$(if ($ours) { 'Started' } else { 'Reusing' }) the test session (Skyrim pid $($session.Pid), $($session.Start))."
    $mscLog = Join-Path (Get-RequiredSetting (Get-LocalConfig) 'MscPath') 'output_log.txt'
    $from = @(Get-Content $mscLog -ErrorAction SilentlyContinue).Count  # this run's lines only
    $ranAt = Get-Date
    & $skytest run $file -Timeout $TimeoutSeconds
    $code = $LASTEXITCODE
    $ran = @(Get-Content $mscLog -ErrorAction SilentlyContinue | Select-Object -Skip $from)
    $failed = @()
    $wheels = @($ran | Select-String -Pattern 'autodrive: wheels creeping: (.*)')
    if ($wheels.Count -eq 0) {
        # A creep that never got there logs its wheels so far when it crawls.
        $ran | Select-String -Pattern 'autodrive: wheels creeping so far: .*' | Select-Object -First 1 | ForEach-Object { Write-Host $_.Line }
        $failed += 'MSC logged no wheels for the whole creep out: it never got there, or an MSC mod older than this script (build it, -Build).'
    }
    else {
        Write-Host 'The creep out, each wheel:'
        foreach ($wheel in $wheels[0].Matches[0].Groups[1].Value -split '; ') {
            Write-Host "  $wheel"
            $m = [regex]::Match($wheel, '^(\S+) off the ground (\d+) frames')
            if (-not $m.Success) { $failed += "Couldn't read a wheel's line in MSC's log: $wheel" }
            elseif ([int]$m.Groups[2].Value -gt $MaxOffFrames) { $failed += "Creeping out, the $($m.Groups[1].Value) left the ground: a crack or a step in its way." }
        }
    }
    # On the road (after the creep out): stops with the throttle on (a hump or a rut it couldn't climb), and what of
    # the car touched the ground or a static each second it did (VehicleTune's touch log), with its tune.
    $creepEnd = $ran | Select-String -Pattern 'autodrive: wheels creeping: ' | Select-Object -First 1
    $road = if ($creepEnd) { @($ran | Select-Object -Skip $creepEnd.LineNumber) } else { @() }
    $ran | Select-String -Pattern 'vehicle tune: Satsuma (tuned while handed over|\d+ colliders under its lifted bottom)' | Select-Object -First 2 | ForEach-Object { Write-Host $_.Line }
    $touches = @($road | Select-String -Pattern 'vehicle tune: Satsuma touching')
    Write-Host "On the road, $($touches.Count) seconds with some of the Satsuma touching something (MSC's log, 'vehicle tune: Satsuma touching')."
    $touches | Select-Object -First 10 | ForEach-Object { Write-Host "  $($_.Line)" }
    $stops = @($road | Select-String -Pattern 'autodrive: stopped on the way')
    foreach ($s in $stops) { $failed += "On the road it stopped with the throttle on: $($s.Line)" }
    # The hand-back (Skyrim takes Kumpo): every axle back as MSC had it before the tune (the tune's "was" values), each
    # wheel back as MSC's own Suspension FSM last wrote it (KeepWheels: the tune's "MSC's wheelFL ..." values), the
    # low colliders meeting the island again, the body collider's bottom back, and the depenetration cap held 2 s with
    # the car standing still before MSC's comes back.
    $back = $ran | Select-String -Pattern 'vehicle tune: Satsuma Skyrim has the player: suspension, grip and brakes back as MSC has them[^:]*:( axle .*)$' | Select-Object -First 1
    # The tune before it, in the whole log: the first comes a second after the session's own handover, before this run's
    # lines (and MSC tunes it again once it has Kumpo back). Its "was" lists the front and rear axles, as the Satsuma
    # has; a value MSC changed while handed over (the back line then says so) would differ, and the scenario changes none.
    $was = @(Get-Content $mscLog -ErrorAction SilentlyContinue) | Select-String -Pattern 'vehicle tune: Satsuma mass .* was( axle .*)$' |
        Where-Object { $back -and $_.LineNumber -lt $from + $back.LineNumber } | Select-Object -Last 1
    if (-not $back) { $failed += "MSC logged no Satsuma put back as it has it when Skyrim took Kumpo (vehicle tune: Satsuma Skyrim has the player: suspension, ...)." }
    elseif (-not $was) { $failed += "MSC logged no Satsuma axles from before its tune (vehicle tune: Satsuma mass ... was axle ...)." }
    else {
        Write-Host $back.Line
        $before = $was.Matches[0].Groups[1].Value.Trim(); $after = ($back.Matches[0].Groups[1].Value -split ';')[0].Trim()
        if ($before -ne $after) { $failed += "The hand-back left the axles otherwise than MSC had them: before the tune '$before', back '$after'." }
        $wheel = 'wheel\w+ travel [\d.]+ rate \d+ bump \d+ rebound \d+'
        $kept = @(Get-Content $mscLog -ErrorAction SilentlyContinue) | Select-String -Pattern 'vehicle tune: Satsuma tuned while handed over: ' |
            Where-Object { $_.LineNumber -lt $from + $back.LineNumber } | Select-Object -Last 1
        $mscWheels = if ($kept) { ([regex]::Matches($kept.Line, "MSC's ($wheel)") | ForEach-Object { $_.Groups[1].Value }) -join '; ' } else { '' }
        $backWheels = ([regex]::Matches($back.Line, "; ($wheel)") | ForEach-Object { $_.Groups[1].Value }) -join '; '
        if (-not $mscWheels) { $failed += "MSC logged no Satsuma wheels as MSC had them at the tune (vehicle tune: Satsuma tuned while handed over: ... MSC's wheelFL ...)." }
        elseif ($mscWheels -ne $backWheels) { $failed += "The hand-back left the wheels otherwise than MSC had them: at the tune '$mscWheels', back '$backWheels'." }
    }
    foreach ($want in @('Skyrim has the player: its \d+ low colliders meet the island again', 'Skyrim has the player: \d+ collider bottoms back as MSC has them')) {
        $line = $ran | Select-String -Pattern "vehicle tune: Satsuma $want" | Select-Object -First 1
        if ($line) { Write-Host $line.Line } else { $failed += "MSC logged no 'vehicle tune: Satsuma $want' at the hand-back." }
    }
    $held = $ran | Select-String -Pattern 'vehicle tune: Satsuma depenetration back as MSC has it .* went ([\d.]+) m/s at most .* and ([\d.]+) m/s in the' | Select-Object -First 1
    if (-not $held) { $failed += "MSC logged no Satsuma depenetration back after the hand-back's hold (vehicle tune: Satsuma depenetration back as MSC has it ...)." }
    else {
        Write-Host $held.Line
        $speeds = $held.Matches[0].Groups[1..2] | ForEach-Object { [double]::Parse($_.Value, [cultureinfo]::InvariantCulture) }
        if (($speeds | Measure-Object -Maximum).Maximum -gt 2) { $failed += "After the hand-back the Satsuma moved: $($held.Line)" }
    }
    # How the body settles on its springs (SettleProbe, the scenario's "settle satsuma rest|kick|stop"): standing with
    # Kumpo in it, pitch and roll may not swing more than -RestDegrees nor the wheels -RestCm (it hopped on the spot
    # with MSC's dampers under the tune's stiffer springs); after the push down at its front and after the stop at the
    # far end, pitch, roll and heave settle within -SettleSeconds with -MaxOvershoots at most.
    $settles = @($ran | Select-String -Pattern 'settle: Satsuma (rest|kick|stop) over [\d.]+ s: (.*)$')
    if ($Scenario -eq 'satsuma-drive' -and $settles.Count -lt 5) {
        $logged = ($settles | ForEach-Object { $_.Matches[0].Groups[1].Value }) -join ', '
        $busy = @($ran | Select-String -Pattern 'settle: Satsuma still on its .*' | ForEach-Object { $_.Matches[0].Value }) -join '; '
        $failed += "MSC logged $($settles.Count) of the scenario's 5 settle probes (rest, kick, rest, stop, kick; logged: $logged)$(if ($busy) { ": $busy" } else { ": an MSC mod older than this script, or no stop at the far end" })."
    }
    foreach ($s in $settles) {
        Write-Host $s.Line
        $mode = $s.Matches[0].Groups[1].Value
        foreach ($part in $s.Matches[0].Groups[2].Value -split '; ') {
            $m = [regex]::Match($part, '^(pitch|roll|heave) settled after ([\d.]+) s, (\d+) overshoots?, span ([\d.]+)')
            if (-not $m.Success) { continue }
            $what = $m.Groups[1].Value
            $after, $span = $m.Groups[2], $m.Groups[4] | ForEach-Object { [double]::Parse($_.Value, [cultureinfo]::InvariantCulture) }
            $overshoots = [int]$m.Groups[3].Value
            if ($mode -eq 'rest') {
                $most = if ($what -eq 'heave') { $RestCm } else { $RestDegrees }
                if ($span -gt $most) { $failed += "Standing with Kumpo in it, the Satsuma's $what swung $span (at most $most): it hops at rest." }
            }
            elseif ($after -gt $SettleSeconds -or $overshoots -gt $MaxOvershoots) {
                $failed += "After the $mode the Satsuma's $what settled after $after s with $overshoots overshoots (at most $SettleSeconds s, $MaxOvershoots): too springy."
            }
        }
    }
    foreach ($f in $failed) { Write-Host $f -ForegroundColor Yellow }
    if ($failed -and $code -eq 0) { $code = 1 }
    $run = Get-ChildItem (Join-Path $RepoRoot 'out') -Directory -Filter "*-$Scenario" -ErrorAction SilentlyContinue |
        Where-Object CreationTime -GE $ranAt.AddSeconds(-1) | Sort-Object CreationTime | Select-Object -Last 1
    if ($run -and (Test-Path $mscLog)) { Copy-Item -Force $mscLog (Join-Path $run.FullName 'msc.log') }  # MSC rewrites it at its next start
    if ($run) { Write-Host "Results and pictures: $($run.FullName)" }
} finally {
    if (($ours -and -not $Keep) -or $code -eq 2) { & $skytest stop }
    if ($ownSave) { Remove-Item Env:PERKELERIM_MSC_SAVE -ErrorAction SilentlyContinue }
}
exit $code
