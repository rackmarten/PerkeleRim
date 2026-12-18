<#
.SYNOPSIS
    The whole in-game test loop in one command: closes both games, optionally builds, deploys,
    starts My Summer Car (launch-msc.ps1, which continues the save: it leaves an empty
    <MSC>/PerkeleRim_autoload.txt there; -NoContinue keeps MSC at its main menu), then starts Skyrim through SKSE (continues the most recent save if
    <Skyrim>/PerkeleRim_autoload.txt exists) and waits until both sides log "link up".
    Killing the games discards anything unsaved in them. Unless -NoPlace, both windows are moved to the
    dev layout: Skyrim in the top right corner of the primary screen, MSC directly left of it, tops aligned.
    Refuses, closing nothing, while someone else holds the games lock, and while a test session's files are kept unless
    this checkout holds it (scripts/games-lock.ps1); -Force goes ahead all the same.
.EXAMPLE
    scripts/restart-games.ps1           # deploy what's built and restart
    scripts/restart-games.ps1 -Build    # build first
    scripts/restart-games.ps1 -NoPlace  # leave the windows where Windows puts them
    scripts/restart-games.ps1 -NoContinue  # MSC stays at its main menu
    powershell -ExecutionPolicy Bypass -File scripts/restart-games.ps1 -Build
#>
param(
    [switch] $Build,
    [switch] $NoPlace,
    [switch] $NoContinue,
    [int] $LinkTimeoutSeconds = 180,
    [switch] $Force
)

. "$PSScriptRoot/common.ps1"
$config = Get-LocalConfig
$skyrim = Get-RequiredSetting $config 'SkyrimPath'
$msc = Get-RequiredSetting $config 'MscPath'
. "$PSScriptRoot/games-lock.ps1"
function Assert-GamesOurs { Assert-GamesLock 'scripts/restart-games.ps1' -KeptToo -Force:$Force }
Assert-GamesOurs

if ($Build) { & "$PSScriptRoot/build.ps1" }
# A stale PerkeleRim.esp is refused before the games are closed (deploy-local.ps1 would refuse it after).
. "$PSScriptRoot/esp-stale.ps1"
Assert-EspFresh
if ($Build) { Assert-GamesOurs }  # a session may have taken the games while it built

$running = Get-Process mysummercar, SkyrimSE, skse64_loader -ErrorAction SilentlyContinue
if ($running) {
    Write-Host "Closing $(($running.Name | Sort-Object -Unique) -join ', ')"
    $running | Stop-Process -Force
    $running | Wait-Process -Timeout 30 -ErrorAction SilentlyContinue
}

# Windows can keep the plugin DLL locked for a few seconds after the process is gone.
for ($attempt = 1; ; $attempt++) {
    try { & "$PSScriptRoot/deploy-local.ps1" -Force:$Force; break }
    catch {
        if ($attempt -ge 10) { throw }
        Start-Sleep -Seconds 2
    }
}

$skseLog = Join-Path ([Environment]::GetFolderPath('MyDocuments')) 'My Games\Skyrim Special Edition\SKSE\PerkeleRim.log'
$mscLog = Join-Path $msc 'output_log.txt'
$started = Get-Date

if (-not (Test-Path (Join-Path $skyrim 'PerkeleRim_autoload.txt'))) {
    Write-Host 'No PerkeleRim_autoload.txt in Skyrim: it will stay at its main menu.' -ForegroundColor Yellow
}
& "$PSScriptRoot/launch-msc.ps1" -NoPlace:$NoPlace -NoContinue:$NoContinue -Force:$Force

Write-Host 'Starting Skyrim (SKSE)'
Start-Process -WorkingDirectory $skyrim (Join-Path $skyrim 'skse64_loader.exe')
if (-not $NoPlace) {
    # Skyrim's window opens a while after the loader starts. Its real outer size also decides where MSC goes.
    if (Wait-GameWindow { Get-SkyrimWindow } 90) { Set-GameWindowLayout }
    else { Write-Host 'Skyrim window not found, left unplaced.' -ForegroundColor Yellow }
}

# Both logs are rewritten when their game starts, so a "link up" newer than this run is ours.
function Test-LinkUp($path) {
    (Test-Path $path) -and (Get-Item $path).LastWriteTime -gt $started -and
        (Select-String -Path $path -Pattern 'link up' -SimpleMatch -Quiet)
}
$deadline = $started.AddSeconds($LinkTimeoutSeconds)
while ((Get-Date) -lt $deadline) {
    if ((Test-LinkUp $skseLog) -and (Test-LinkUp $mscLog)) {
        Write-Host 'Link up on both sides. Load a save in Skyrim: Kumpo goes over to MSC by himself (F10 toggles it for debugging).' -ForegroundColor Green
        return
    }
    Start-Sleep -Seconds 2
}
throw "No 'link up' in both logs after $LinkTimeoutSeconds s. Check scripts/logs.ps1."
