<#
.SYNOPSIS
    A test session's deploy and undeploy (skytest.psd1's Deploy and Undeploy; docs/DEV_SETUP.md, "Test sessions").
    "deploy" first keeps a copy of every file scripts/deploy-local.ps1 overwrites (the player's own PerkeleRim, its
    plugins.txt), notes the ones that aren't there, and moves the other mods named after it out of the way (each one's
    SKSE plugin and its .pdb: two mods that both take over the player can't run at once), then runs deploy-local.ps1
    and notes what it wrote. My Summer Car plays a copy of the starter save (launcher/saves/MSC) unless
    PERKELERIM_MSC_SAVE names another, or is 'player' for the player's own; either way the player's save files are kept
    like the rest. "restore" puts all of it back as it was, deletes what wasn't there, and puts back My Summer
    Car's doorstop_config.ini should a hidden start have been killed before it did. The copies and their list are kept
    in %LOCALAPPDATA%\PerkeleRim\test-session until a restore; a second deploy before it (a session restarted for a new
    build) keeps the first ones, so the player's own files are what comes back. Both refuse when the game's files
    changed since the session deployed (a session never stopped, and a new PerkeleRim installed meanwhile):
    "restore-anyway" puts the old ones back all the same, "forget" drops the copies and leaves the games as they are,
    except the player's My Summer Car save, which it puts back first (it's never out of date).
    Run it with both games closed. deploy, restore and restore-anyway refuse unless this checkout holds the games lock,
    which skytest takes around them (scripts/games-lock.ps1; restore also goes on a stale lock, and with nothing kept
    whenever nobody else has the games); forget refuses while someone else holds it. -Force goes ahead all the same, for
    running one by hand when no session is using the games.
.EXAMPLE
    scripts/test-deploy.ps1 deploy AhShitRim   # the build into the games, AhShitRim's plugin aside (skytest's deploy)
    scripts/test-deploy.ps1 restore -Force     # by hand, without the games lock: everything as before
    scripts/test-deploy.ps1 status
    scripts/test-deploy.ps1 forget             # a kept session that's out of date: drop it, only the player's MSC save comes back
#>
param(
    [ValidateSet('deploy', 'restore', 'restore-anyway', 'forget', 'status')] [string] $Mode = 'status',
    # Other mods whose SKSE plugin (<Name>.dll, <Name>.pdb in Data/SKSE/Plugins) stays out of the game meanwhile.
    [Parameter(ValueFromRemainingArguments)] [string[]] $Aside = @(),
    # Go ahead without the games lock, or over someone else's.
    [switch] $Force
)

. "$PSScriptRoot/common.ps1"
. "$PSScriptRoot/test-session.ps1"
. "$PSScriptRoot/esp-stale.ps1"
. "$PSScriptRoot/games-lock.ps1"
$config = Get-LocalConfig
$skyrim = Get-RequiredSetting $config 'SkyrimPath'
$mods = Get-RequiredSetting $config 'MscModsPath'
$msc = Get-RequiredSetting $config 'MscPath'
$store = $TestSessionStore

# What deploy-local.ps1 writes (PerkeleRim.ini is the kit's: skytest keeps and restores it itself).
$plugins = Join-Path $skyrim 'Data\SKSE\Plugins'
$ours = @(
    (Join-Path $plugins 'PerkeleRim.dll'),
    (Join-Path $plugins 'PerkeleRim.pdb'),
    (Join-Path $skyrim 'Data\Interface\PerkeleRim\MscMenu.swf'),
    (Join-Path $skyrim 'Data\PerkeleRim.esp'),
    ($pluginsTxt = Join-Path $env:LOCALAPPDATA 'Skyrim Special Edition\plugins.txt'),
    (Join-Path $mods 'PerkeleRim.dll'))
$others = @($Aside | Where-Object { $_ } | ForEach-Object { (Join-Path $plugins "$_.dll"), (Join-Path $plugins "$_.pdb") })
# The My Summer Car save a session plays (PERKELERIM_MSC_SAVE, Resolve-MscSave), the player's kept meanwhile.
$mscSaveDir = Join-Path $env:USERPROFILE 'AppData\LocalLow\Amistech\My Summer Car'

# Before anything is read for writing: the session holding the games lock is the one these write for.
$doing = "scripts/test-deploy.ps1 $Mode"
switch ($Mode) {
    'deploy' { Assert-GamesLock $doing -MustHold -Force:$Force }
    'restore' {
        # With nothing kept there's nothing to undo: skytest stop with no session runs this, and stays quiet.
        $something = (Test-Path -LiteralPath (Join-Path $store 'list.json')) -or (Test-Path -LiteralPath $MscDoorstopKept)
        Assert-GamesLock $doing -MustHold:$something -StaleToo -Force:$Force
    }
    'restore-anyway' { Assert-GamesLock $doing -MustHold -Force:$Force }
    'forget' { Assert-GamesLock $doing -Force:$Force }  # the player's MSC save only, but another's way back
}

switch ($Mode) {
    'deploy' {
        # A stale PerkeleRim.esp is refused before anything is kept or set aside (deploy-local.ps1 checks it again).
        Assert-EspFresh
        $mscSave = Resolve-MscSave $env:PERKELERIM_MSC_SAVE (Join-Path $RepoRoot 'launcher\saves\MSC')
        # The player's own save (PERKELERIM_MSC_SAVE=player) is kept too: MSC writes it even in a session it's killed at.
        $mscPaths = @(Get-MscSavePaths $mscSaveDir $(if ($mscSave) { $mscSave } else { $mscSaveDir }))
        # A second deploy of a session that kept the player's save: a file MSC added meanwhile isn't the player's, so it
        # isn't kept (restore deletes it as a stray).
        $mscListed = @(Read-SessionList $store | Where-Object { $_.path -like (Join-Path $mscSaveDir '*') } | ForEach-Object { $_.path })
        $keep = $ours + @(if ($mscListed) { $mscPaths | Where-Object { $mscListed -contains $_ } } else { $mscPaths })
        if (Save-SessionFiles $store -Keep $keep -Move $others) {
            Write-Host "Kept the game's own files in $store$(if ($others) { "; set aside $(@($Aside) -join ', ')" })."
        } else {
            Write-Host "The game's own files from before this session are still kept in $store."
        }
        & "$PSScriptRoot/deploy-local.ps1" -Force:$Force
        if ($mscSave) {
            Use-MscSave $mscSaveDir $mscSave
            Write-Host "My Summer Car plays the save in $mscSave (the player's own comes back on restore)."
        } else {
            Write-Host "My Summer Car plays the player's own save (PERKELERIM_MSC_SAVE=player); restore puts it back as it was."
        }
        # Skyrim rewrites plugins.txt as it runs, MSC its save (kept by this or an earlier deploy of the session).
        $mscKept = @(Read-SessionList $store | Where-Object { $_.path -like (Join-Path $mscSaveDir '*') } | ForEach-Object { $_.path })
        Save-DeployStamps $store -Skip (@($pluginsTxt) + $mscPaths + $mscKept)
    }
    { $_ -in 'restore', 'restore-anyway' } {
        if (Restore-MscDoorstop $msc) { Write-Host "Put back My Summer Car's doorstop_config.ini (a hidden start hadn't)." }
        # The player's MSC save files come back with the rest; what MSC wrote there that neither save had goes too.
        $mscKept = @(Read-SessionList $store | Where-Object { $_.path -like (Join-Path $mscSaveDir '*') } | ForEach-Object { $_.path })
        # Said here too: skytest tries a failed restore again, and only the last try's error reaches its output.
        try { $back = Restore-SessionFiles $store -Force:($Mode -eq 'restore-anyway') }
        catch { Write-Warning "Restore stopped: $($_.Exception.Message)"; throw }
        $stray = Remove-MscStrayFiles $mscSaveDir $mscKept
        if ($stray) { Write-Host "Deleted what My Summer Car wrote beside the session's save: $($stray -join ', ')." }
        if ($back) { Write-Host "Put back the game's own files ($(@($back).Count))." } else { Write-Host 'Nothing kept to put back.' }
        # A hidden start's test session marker (launch-msc.ps1) that MSC never read: the player's next start keeps its
        # sound. After the files, and never fatal: those matter more.
        $testMarker = Join-Path $msc 'PerkeleRim_test_session.txt'
        if (-not (Get-Process mysummercar -ErrorAction SilentlyContinue) -and (Test-Path -LiteralPath $testMarker)) {
            try { Remove-Item -LiteralPath $testMarker -Force -ErrorAction Stop; Write-Host 'Removed a test session marker My Summer Car never read.' }
            catch { Write-Warning "Could not remove ${testMarker}: $($_.Exception.Message)" }
        }
    }
    'forget' {
        if (Test-Path -LiteralPath $store) {
            # The player's MSC save is never out of date: it comes back, and only the game's files are dropped.
            $saveKept = @(Read-SessionList $store | Where-Object { $_.path -like (Join-Path $mscSaveDir '*') })
            if ($saveKept -and (Get-Process mysummercar -ErrorAction SilentlyContinue)) {
                throw "scripts/test-deploy.ps1 forget refused: My Summer Car is running, and forget puts the player's save back. Close it first."
            }
            $saveBack = @(Restore-MscSaveFiles $store $mscSaveDir)
            if ($saveBack) { Write-Host "Put back the player's My Summer Car save ($($saveBack.Count) files)." }
            Remove-Item -LiteralPath $store -Recurse -Force
            Write-Host "Dropped the kept files in $store; the games stay as they are."
        } else {
            Write-Host 'Nothing kept.'
        }
    }
    'status' {
        if (Test-Path -LiteralPath $MscDoorstopKept) { Write-Host "My Summer Car's doorstop_config.ini is kept in $MscDoorstopKept (restore puts it back)." }
        $list = Read-SessionList $store
        if (-not $list) { Write-Host 'No test session files kept.'; return }
        $changed = @(Get-ChangedSinceDeploy $store)
        if ($changed) { Write-Host "Changed since the session deployed: $($changed -join ', ')" -ForegroundColor Yellow }
        $list | ForEach-Object { [pscustomobject]@{ Path = $_.path; Was = $(if ($_.moved) { 'set aside' } elseif ($_.absent) { 'not there' } else { 'kept' }) } } | Format-Table -AutoSize
    }
}
