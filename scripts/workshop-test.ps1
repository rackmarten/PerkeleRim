<#
.SYNOPSIS
    The Workshop's Spawn car stuff, Bring the spanner set and Fix the tyres on the test kit (hidden, never focused):
    makes sure a test session runs (scripts/skytest.ps1 session; one already up for this build is reused), runs
    scenarios/workshop-stuff.json and checks MSC's logs for what came of each step: the spark plugs and the coolant made
    in front of Kumpo, the floor jack brought to him, a new spanner set for the destroyed one (beside him, with the floor jack in front of him), and the right front tyre flat before the fix and at 100
    holding air after it. MSC's log goes to out/<time>-workshop-stuff/ as msc.log and msc-spike.log. A session this
    script started is stopped at the end (-Keep leaves it up). Run it in a fresh session (the wheels stay on).
.EXAMPLE
    scripts/workshop-test.ps1
    scripts/workshop-test.ps1 -Build -Keep
#>
[CmdletBinding()]
param(
    [switch] $Build,
    [switch] $Keep,
    [int] $WaitForLock = 0,
    [int] $TimeoutSeconds = 900
)

$ErrorActionPreference = 'Stop'
. "$PSScriptRoot/common.ps1"
$skytest = Join-Path $PSScriptRoot 'skytest.ps1'
if ($Build) { & "$PSScriptRoot/build.ps1" }
$msc = Get-RequiredSetting (Get-LocalConfig) 'MscPath'  # before the session: a missing setting mustn't leave it holding the lock

$json = & $skytest session -Json -WaitForLock $WaitForLock
if ($LASTEXITCODE) { exit $LASTEXITCODE }
$session = $json | ConvertFrom-Json
$ours = -not $session.Reused
$code = 1
try {
    $mscLog = Join-Path $msc 'output_log.txt'
    $spikeLog = Join-Path $msc 'PerkeleRim_spike.log'
    $logFrom = if (Test-Path $mscLog) { @(Get-Content $mscLog).Count } else { 0 }  # a reused session's logs have earlier runs in them
    $spikeFrom = if (Test-Path $spikeLog) { @(Get-Content $spikeLog).Count } else { 0 }
    $ranAt = Get-Date
    & $skytest run (Join-Path $RepoRoot 'scenarios/workshop-stuff.json') -Timeout $TimeoutSeconds
    $code = $LASTEXITCODE
    $lines = @(Get-Content $mscLog -ErrorAction SilentlyContinue | Select-Object -Skip $logFrom)
    $spike = @(Get-Content $spikeLog -ErrorAction SilentlyContinue | Select-Object -Skip $spikeFrom)
    $run = Get-ChildItem (Join-Path $RepoRoot 'out') -Directory -Filter '*-workshop-stuff' -ErrorAction SilentlyContinue |
        Where-Object CreationTime -GE $ranAt.AddSeconds(-1) | Sort-Object CreationTime | Select-Object -Last 1
    if ($run) {
        $lines | Set-Content -Encoding utf8 (Join-Path $run.FullName 'msc.log')
        $spike | Set-Content -Encoding utf8 (Join-Path $run.FullName 'msc-spike.log')
    }

    $lines | Select-String 'PerkeleRim: (workshop: |garage: .*(spanner set|floor jack|motor hoist|spare))' | ForEach-Object { $_.Line }
    $spike | Select-String 'cmd: (tyre|destroy)' | ForEach-Object { $_.Line }

    # What MSC's logs must show, in the scenario's order.
    $checks = @(
        @{ Log = $lines; Want = 4; What = 'four spark plugs made near Kumpo'; Match = 'workshop: made spark plug.*, [0-2][.,]\d m from Kumpo' }
        @{ Log = $lines; Want = 1; What = 'coolant made near Kumpo'; Match = 'workshop: made coolant.*, [0-2][.,]\d m from Kumpo' }
        @{ Log = $lines; Want = 1; What = 'the floor jack brought to Kumpo'; Match = 'workshop: spawn floor jack: done' }
        @{ Log = $lines; Want = 1; What = 'a new spanner set for the destroyed one'; Match = 'garage: the spanner set\(itemx\) was gone: a new one made' }
        @{ Log = $lines; Want = 2; What = 'the spanner set brought to Kumpo twice'; Match = 'workshop: brought the spanner set, [0-3][.,]\d m from Kumpo' }
        @{ Log = $lines; Want = 1; What = 'the spanner set beside or behind Kumpo with the floor jack in front of him'
           Match = 'workshop: brought the spanner set, [0-3][.,]\d m from Kumpo, (nearer|to his right|to his left|behind him)' }
        @{ Log = $spike; Want = 1; What = 'the right front tyre flat before the fix, at 100 holding air after it'
           Match = "cmd: tyre: .* corner 'FR' type [1-9] health (0, wheel Flat friction|100, wheel State 1)"
           Then = @('health 0, wheel Flat friction', 'health 100, wheel State 1') }
    )
    foreach ($check in $checks) {
        $matched = @($check.Log | Select-String $check.Match | ForEach-Object { $_.Line })
        $found = $matched.Count
        if ($check.Then) {  # one of each, in this order
            $flat = @($matched | Where-Object { $_.EndsWith($check.Then[0]) }).Count
            $found = if ($flat -ge 1 -and $matched[-1].EndsWith($check.Then[1])) { 1 } else { 0 }
        }
        if ($found -ge $check.Want) { Write-Host "ok: $($check.What)" -ForegroundColor Green }
        else {
            Write-Host "FAILED: $($check.What) ($found of $($check.Want))" -ForegroundColor Red
            if ($code -eq 0) { $code = 1 }
        }
    }
    # The remade spanner set a few seconds later, against where it was made: nothing of its own moved it since.
    $at = '\((-?\d+[.,]\d+), ?(-?\d+[.,]\d+), ?(-?\d+[.,]\d+)\)'  # either decimal mark: the logs follow the locale
    $made = @($lines | Select-String "spanner set\(itemx\) was gone: a new one made at $at") | Select-Object -Last 1
    $seen = @($spike | Select-String "cmd: inspect ITEMS/spanner set\(itemx\) .* at $at") | Select-Object -Last 1
    $off = if ($made -and $seen) {
        (1..3 | ForEach-Object {
            $d = [double]::Parse($made.Matches[0].Groups[$_].Value.Replace(',', '.'), [cultureinfo]::InvariantCulture) -
                 [double]::Parse($seen.Matches[0].Groups[$_].Value.Replace(',', '.'), [cultureinfo]::InvariantCulture)
            [math]::Abs($d)
        } | Measure-Object -Maximum).Maximum
    }
    if ($null -ne $off -and $off -le 0.35) { Write-Host 'ok: the new spanner set still on its spot' -ForegroundColor Green }
    else {
        Write-Host "FAILED: the new spanner set still on its spot (off by $off m)" -ForegroundColor Red
        if ($code -eq 0) { $code = 1 }
    }
    if ($run) { Write-Host "Results and pictures: $($run.FullName)" }
} catch {
    Write-Host "FAILED: $_" -ForegroundColor Red  # exit with the run's own code (2: a game crashed)
    if ($code -eq 0) { $code = 1 }
} finally {
    if (($ours -and -not $Keep) -or $code -eq 2) { & $skytest stop }
}
exit $code
