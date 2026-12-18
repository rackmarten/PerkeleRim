<#
.SYNOPSIS
    Helpers for test sessions (scripts/test-deploy.ps1, scripts/launch-msc.ps1 -Hidden): keeping a game's files while a
    session deploys over them, and the ini edit My Summer Car's hidden start needs. File work only, no games, so
    scripts/test.ps1 covers them (scripts/tests). Dot-source it. Runs on Windows PowerShell 5.1 too.
#>

# Where a test session's kept files are (scripts/test-deploy.ps1), one store for every checkout on the machine.
$TestSessionStore = Join-Path $env:LOCALAPPDATA 'PerkeleRim\test-session'

# The list of kept files in $Store (list.json): one entry per path, with absent (wasn't there) or moved (set aside), and
# the copy's file name.
function Read-SessionList([string] $Store) {
    $file = Join-Path $Store 'list.json'
    if (-not (Test-Path -LiteralPath $file)) { return $null }
    # ForEach-Object unrolls the array: Windows PowerShell 5.1's ConvertFrom-Json hands it on as one object.
    return @(Get-Content -Raw -LiteralPath $file | ConvertFrom-Json | ForEach-Object { $_ })
}

function Write-SessionList([string] $Store, $List) {
    [IO.File]::WriteAllText((Join-Path $Store 'list.json'), (ConvertTo-Json -InputObject @($List) -Depth 3), (New-Object Text.UTF8Encoding $false))
}

function Get-FileStamp([string] $Path) {
    if (Test-Path -LiteralPath $Path) { (Get-FileHash -LiteralPath $Path -Algorithm SHA256).Hash } else { '' }
}

# Before a deploy: copies each of $Keep (files the deploy overwrites) into $Store, notes those that aren't there, and
# moves each of $Move that's there (another mod's files) into $Store; the list is written after each, so it always says
# where everything is. A second deploy of the same session keeps the first copies (those are the originals) and only
# sets aside what came back. It refuses when the game's files changed since the deploy before (a session that was
# never stopped, and a new PerkeleRim installed meanwhile): restoring then would put old files over new ones.
# $true when it started a new list.
function Save-SessionFiles([string] $Store, [string[]] $Keep = @(), [string[]] $Move = @()) {
    $list = Read-SessionList $Store
    $new = -not $list
    if ($new) {
        $list = @()
        New-Item -ItemType Directory -Force $Store | Out-Null
    } else {
        $changed = @(Get-ChangedSinceDeploy $Store)
        if ($changed) {
            throw "The game's files changed since an earlier test session deployed (it was never stopped): $($changed -join ', '). Look at them, then run scripts/test-deploy.ps1 restore-anyway (puts back what was there before that session) or scripts/test-deploy.ps1 forget (keeps them as they are now; the player's My Summer Car save still comes back). Without the games lock, restore-anyway needs -Force."
        }
    }
    $n = @($list).Count
    foreach ($path in @($Keep) + @($Move)) {
        if (-not $path) { continue }
        $moved = @($Move) -contains $path
        $entry = @($list | Where-Object { $_.path -eq $path }) | Select-Object -First 1
        if ($entry) {
            # Set aside before, and there again: someone put it back meanwhile, so the kept copy may be older.
            if ($moved -and (Test-Path -LiteralPath $path)) { throw "$path was set aside by this test session and is back: look at it, then scripts/test-deploy.ps1 restore or forget. Without the games lock, restore needs -Force." }
            continue
        }
        if ($moved -and -not (Test-Path -LiteralPath $path)) { continue }  # not there: nothing to set aside
        $entry = [pscustomobject]@{ path = $path; absent = -not (Test-Path -LiteralPath $path); moved = $moved; copy = $null }
        if (-not $entry.absent) {
            $entry.copy = "{0:D2}-{1}" -f $n++, (Split-Path -Leaf $path)
            $target = Join-Path $Store $entry.copy
            if ($moved) {
                Copy-Item -LiteralPath $path $target  # the list names it before the original goes
                $list = @($list) + $entry
                Write-SessionList $Store $list
                Remove-Item -LiteralPath $path -Force
                continue
            }
            Copy-Item -LiteralPath $path $target
        }
        $list = @($list) + $entry
        Write-SessionList $Store $list
    }
    if ($new -and -not @($list).Count) { Write-SessionList $Store @() }
    return $new
}

# After a deploy: what it wrote over the kept paths, so a later deploy or restore can tell whether anyone changed them.
# $Skip: kept paths the game writes itself while it runs (Skyrim rewrites plugins.txt), which aren't watched.
function Save-DeployStamps([string] $Store, [string[]] $Skip = @()) {
    $stamps = [ordered]@{}
    foreach ($entry in @(Read-SessionList $Store)) {
        if (-not $entry.moved -and @($Skip) -notcontains $entry.path) { $stamps[$entry.path] = Get-FileStamp $entry.path }
    }
    [IO.File]::WriteAllText((Join-Path $Store 'deployed.json'), (ConvertTo-Json -InputObject $stamps), (New-Object Text.UTF8Encoding $false))
}

# The kept paths whose file is neither what the session's deploy wrote there nor the original again. A restore that
# stopped partway (a game's DLL still held just after it was closed) has put some originals back already: counting
# those as changed would refuse every further try, and every later session's deploy.
function Get-ChangedSinceDeploy([string] $Store) {
    $file = Join-Path $Store 'deployed.json'
    if (-not (Test-Path -LiteralPath $file)) { return @() }
    $stamps = Get-Content -Raw -LiteralPath $file | ConvertFrom-Json
    $list = @(Read-SessionList $Store)
    foreach ($property in $stamps.PSObject.Properties) {
        $now = Get-FileStamp $property.Name
        if ($now -eq $property.Value) { continue }
        $entry = @($list | Where-Object { $_.path -eq $property.Name }) | Select-Object -First 1
        if ($entry -and $entry.absent -and -not $now) { continue }
        if ($entry -and $entry.copy -and $now -and $now -eq (Get-FileStamp (Join-Path $Store $entry.copy))) { continue }
        $property.Name
    }
}

# Puts every file in $Store's list back where it was, deletes the ones that weren't there, then $Store. The paths it
# put back or deleted; none without a list. Refuses, keeping everything, when a file changed since the deploy (-Force:
# puts them back all the same).
function Restore-SessionFiles([string] $Store, [switch] $Force) {
    if (-not (Test-Path -LiteralPath (Join-Path $Store 'list.json'))) { return @() }
    $list = @(Read-SessionList $Store)
    # And a set-aside file that's there again as something else: another mod's newer build, installed meanwhile.
    $replaced = @($list | Where-Object { $_.moved -and (Test-Path -LiteralPath $_.path) -and
            (Get-FileStamp $_.path) -ne (Get-FileStamp (Join-Path $Store $_.copy)) } | ForEach-Object { $_.path })
    $changed = @(Get-ChangedSinceDeploy $Store) + $replaced
    if ($changed -and -not $Force) {
        throw "Not put back: $($changed -join ', ') changed since the test session deployed (a newer build installed meanwhile?). Look at them, then scripts/test-deploy.ps1 restore-anyway or forget. Without the games lock, restore-anyway needs -Force."
    }
    $done = @()
    foreach ($entry in $list) {
        if ($entry.absent) {
            if (Test-Path -LiteralPath $entry.path) { Remove-Item -LiteralPath $entry.path -Force; $done += $entry.path }
            continue
        }
        $copy = Join-Path $Store $entry.copy
        if (-not (Test-Path -LiteralPath $copy)) { throw "The kept copy of $($entry.path) is missing ($copy): left as it is." }
        New-Item -ItemType Directory -Force (Split-Path $entry.path) | Out-Null
        Copy-Item -LiteralPath $copy $entry.path -Force
        $done += $entry.path
    }
    Remove-Item -LiteralPath $Store -Recurse -Force
    return $done
}

# My Summer Car's doorstop_config.ini as it was before a hidden start (launch-msc.ps1 -Hidden keeps it here while its
# own copy has MSCLoader's skip switches on). $true when it put one back.
$MscDoorstopKept = Join-Path $env:LOCALAPPDATA 'PerkeleRim\doorstop_config.ini.test-backup'

# A test session's My Summer Car save (PERKELERIM_MSC_SAVE, scripts/test-deploy.ps1): the save files it changes in
# MSC's save folder $SaveDir, i.e. every file there or in the chosen save $Source, MSC's settings aside. The deploy keeps
# them like its own files (restore puts the player's save back), then Use-MscSave puts the chosen one in. A session
# that plays the player's own save passes $SaveDir as $Source: its files are kept the same way and come back as they were.
$MscSettingsFiles = @('options.txt', 'Mods.txt', 'steam_autocloud.vdf')
function Get-MscSavePaths([string] $SaveDir, [string] $Source) {
    $names = @(@(Get-ChildItem -LiteralPath $SaveDir -File -ErrorAction SilentlyContinue) + @(Get-ChildItem -LiteralPath $Source -File -ErrorAction SilentlyContinue) |
        ForEach-Object { $_.Name } | Where-Object { $MscSettingsFiles -notcontains $_ } | Sort-Object -Unique)
    return @($names | ForEach-Object { Join-Path $SaveDir $_ })
}

# Makes $SaveDir's save the one in $Source: its files copied in, the other save files there deleted, settings kept.
function Use-MscSave([string] $SaveDir, [string] $Source) {
    New-Item -ItemType Directory -Force $SaveDir | Out-Null  # MSC never run on this machine yet
    foreach ($path in Get-MscSavePaths $SaveDir $Source) {
        $from = Join-Path $Source (Split-Path -Leaf $path)
        if (Test-Path -LiteralPath $from) { Copy-Item -LiteralPath $from $path -Force }
        elseif (Test-Path -LiteralPath $path) { Remove-Item -LiteralPath $path -Force }
    }
}

# Files a session's own MSC save left in $SaveDir that neither save had (MSC writes new ones as it plays): deleted
# once the kept files are back (test-deploy.ps1 restore), the settings aside. $Kept: the save paths the session kept (Read-SessionList).
function Remove-MscStrayFiles([string] $SaveDir, [string[]] $Kept) {
    if (-not $Kept -or -not (Test-Path -LiteralPath $SaveDir)) { return @() }
    $stray = @(Get-ChildItem -LiteralPath $SaveDir -File | Where-Object { $MscSettingsFiles -notcontains $_.Name -and $Kept -notcontains $_.FullName })
    $stray | Remove-Item -Force
    return @($stray | ForEach-Object { $_.Name })
}

# The entries of $Store's list for files in MSC's save folder $SaveDir; none without a list (Read-SessionList's $null
# would reach Where-Object, where skytest's strict mode refuses $null.path).
function Get-MscKeptEntries([string] $Store, [string] $SaveDir) {
    $list = Read-SessionList $Store
    if (-not $list) { return @() }
    return @($list | Where-Object { $_.path -like (Join-Path $SaveDir '*') })
}

# The player's MSC save files kept in $Store (the list's paths in $SaveDir) put back, with what MSC wrote beside them
# deleted, for test-deploy.ps1 forget: it drops a session's out-of-date game files, but the save is never out of date.
# Leaves $Store as it is. The paths put back or deleted.
function Restore-MscSaveFiles([string] $Store, [string] $SaveDir) {
    $entries = @(Get-MscKeptEntries $Store $SaveDir)
    if (-not $entries) { return @() }
    foreach ($entry in $entries) {  # every copy there before any file is touched
        if (-not $entry.absent -and -not (Test-Path -LiteralPath (Join-Path $Store $entry.copy))) { throw "The kept copy of $($entry.path) is missing: the player's save is left as it is, the kept files too." }
    }
    $done = @()
    foreach ($entry in $entries) {
        if ($entry.absent) {
            if (Test-Path -LiteralPath $entry.path) { Remove-Item -LiteralPath $entry.path -Force; $done += $entry.path }
            continue
        }
        Copy-Item -LiteralPath (Join-Path $Store $entry.copy) $entry.path -Force
        $done += $entry.path
    }
    $stray = @(Remove-MscStrayFiles $SaveDir @($entries | ForEach-Object { $_.path }))
    return @($done) + @($stray | ForEach-Object { Join-Path $SaveDir $_ })
}

# PERKELERIM_MSC_SAVE as the folder of the save a session plays: unset, the starter save $Starter (launcher/saves/MSC);
# 'player', $null for the player's own save (MSC writes it as it starts and plays, so the deploy keeps it and restore
# puts it back as it was); a folder path as it is; else the name of a scripts/msc-save.ps1 snapshot.
$MscPlayerSave = 'player'
function Resolve-MscSave([string] $Value, [string] $Starter) {
    if ($Value -eq $MscPlayerSave) { return $null }
    if (-not $Value) {
        if (-not $Starter) { throw 'No starter My Summer Car save given.' }
        $Value = $Starter
    }
    $folder = if (Test-Path -LiteralPath $Value -PathType Container) { $Value } else { Join-Path $env:LOCALAPPDATA "PerkeleRim\msc-saves\$Value" }
    if (-not (Test-Path -LiteralPath (Join-Path $folder 'defaultES2File.txt'))) { throw "PERKELERIM_MSC_SAVE '$Value': no My Summer Car save (defaultES2File.txt) in $folder." }
    return (Resolve-Path -LiteralPath $folder).Path
}
function Restore-MscDoorstop([string] $Msc) {
    if (-not (Test-Path -LiteralPath $MscDoorstopKept)) { return $false }
    Copy-Item -LiteralPath $MscDoorstopKept (Join-Path $Msc 'doorstop_config.ini') -Force
    Remove-Item -LiteralPath $MscDoorstopKept -Force
    return $true
}

# <MSC>/PerkeleRim_autoload.txt makes the mod continue MSC's save from its main menu (AutoloadMarker in msc/src/Link).
# The dev loop (scripts/launch-msc.ps1, restart-games.ps1) keeps an empty one there, which the mod leaves alone. The
# launcher's text is one-shot: the mod deletes it after using it, so a marker the launcher wrote over is gone after
# one start. Set-MscAutoload makes sure the empty marker is there (a leftover set-aside one comes back first, never
# overwritten); with -Aside (launch-msc.ps1 -NoContinue) it sets the marker aside instead, until Restore-MscAutoload.
$MscAutoloadName = 'PerkeleRim_autoload.txt'
function Restore-MscAutoload([string] $Msc) {
    $kept = Join-Path $Msc "$MscAutoloadName.kept"
    if (-not (Test-Path -LiteralPath $kept)) { return $false }
    $marker = Join-Path $Msc $MscAutoloadName
    if (Test-Path -LiteralPath $marker) { Remove-Item -LiteralPath $kept -Force } else { Move-Item -LiteralPath $kept $marker }
    return $true
}
function Set-MscAutoload([string] $Msc, [switch] $Aside) {
    [void] (Restore-MscAutoload $Msc)
    $marker = Join-Path $Msc $MscAutoloadName
    if ($Aside) {
        if (Test-Path -LiteralPath $marker) { Move-Item -LiteralPath $marker "$marker.kept" }
    } elseif (-not (Test-Path -LiteralPath $marker)) {
        [IO.File]::WriteAllText($marker, '', (New-Object Text.UTF8Encoding $false))
    }
}

# $Text (an ini) with each of $Values set in [$Section], replacing a key that's there and adding one that isn't (at
# the section's end, or in a new section at the end). Other lines stay as they are, line endings included.
function Set-IniText([string] $Text, [string] $Section, [hashtable] $Values) {
    $newline = if ($Text -match "`r`n") { "`r`n" } else { "`n" }
    $lines = [Collections.Generic.List[string]] @($Text -split "`r?`n")
    if ($lines.Count -gt 0 -and $lines[$lines.Count - 1] -eq '') { $lines.RemoveAt($lines.Count - 1); $trailing = $true } else { $trailing = $false }
    $start = -1
    for ($i = 0; $i -lt $lines.Count; $i++) { if ($lines[$i].Trim() -ieq "[$Section]") { $start = $i; break } }
    if ($start -lt 0) {
        $lines.Add("[$Section]")
        $start = $lines.Count - 1
    }
    $end = $lines.Count
    for ($i = $start + 1; $i -lt $lines.Count; $i++) { if ($lines[$i].Trim().StartsWith('[')) { $end = $i; break } }
    foreach ($key in @($Values.Keys | Sort-Object)) {
        $found = $false
        for ($i = $start + 1; $i -lt $end; $i++) {
            if ($lines[$i] -match "^\s*$([regex]::Escape($key))\s*=") { $lines[$i] = "$key = $($Values[$key])"; $found = $true; break }
        }
        if (-not $found) {
            $at = $end
            while ($at -gt $start + 1 -and $lines[$at - 1].Trim() -eq '') { $at-- }  # before the blank lines that end the section
            $lines.Insert($at, "$key = $($Values[$key])")
            $end++
        }
    }
    return ($lines -join $newline) + $(if ($trailing) { $newline } else { '' })
}
