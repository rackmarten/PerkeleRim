<#
.SYNOPSIS
    The machine's games lock, for the scripts that write into the game folders (docs/DEV_SETUP.md, "The games lock").
    skse-test-kit's test sessions take it (its powershell/SkyrimTest.psm1, "The games lock"): a folder whose owner.txt
    names the holder, beside the session's skytest-session.json. This only reads it, the way the kit does; nothing here
    takes or releases it. Dot-source it after common.ps1; scripts/test.ps1 covers it (scripts/tests). Runs on Windows
    PowerShell 5.1 too (the kit itself doesn't, so it isn't imported).
#>

. "$PSScriptRoot/test-session.ps1"  # $TestSessionStore

$GamesLockStaleMinutes = 90  # the kit's: a lock not refreshed this long, with no test Skyrim running, anyone may take

# The lock folder: SKYTEST_GAMES_LOCK, else local.props' GamesLock, else the kit's default.
function Get-GamesLockPath([hashtable] $Config) {
    if ($env:SKYTEST_GAMES_LOCK) { return $env:SKYTEST_GAMES_LOCK }
    if ($Config -and $Config['GamesLock']) { return $Config['GamesLock'] }
    return [IO.Path]::Combine([Environment]::GetFolderPath('LocalApplicationData'), 'skse-test-kit', 'games-lock')
}

# Who this checkout is to the lock, as skytest names itself there: the checkout, unless SKYTEST_OWNER names the session.
function Get-GamesLockIdentity([string] $Root) {
    if ($env:SKYTEST_OWNER) { return "skytest PerkeleRim ($env:SKYTEST_OWNER)" }
    return "skytest PerkeleRim ($Root)"
}

# The lock at $Path as $Identity sees it. State: free; ours; stale (someone else's, abandoned); other (someone else
# has the games). A folder whose owner.txt can't be read is someone's, holder "?".
function Get-GamesLock([string] $Path, [string] $Identity) {
    $lock = [pscustomobject]@{ Path = $Path; Identity = $Identity; State = 'free'; Holder = $null; Since = $null }
    if (-not (Test-Path -LiteralPath $Path)) { return $lock }
    $lock.State = 'other'
    $lock.Holder = '?'
    try {
        $owner = Join-Path $Path 'owner.txt'
        if (Test-Path -LiteralPath $owner) {
            $lock.Since = (Get-Item -LiteralPath $owner).LastWriteTime
            $lock.Holder = ([IO.File]::ReadAllText($owner)).Trim()
        } else {
            $lock.Since = (Get-Item -LiteralPath $Path).LastWriteTime
        }
    } catch {
        # Being taken or let go right now.
        if (-not (Test-Path -LiteralPath $Path)) { $lock.State = 'free'; $lock.Holder = $null }
        return $lock
    }
    if ($lock.Holder.StartsWith("$Identity,", [StringComparison]::OrdinalIgnoreCase)) { $lock.State = 'ours' }
    elseif (((Get-Date) - $lock.Since).TotalMinutes -ge $GamesLockStaleMinutes -and -not (Test-GamesLockSessionLive $Path)) { $lock.State = 'stale' }
    return $lock
}

# Whether the test session recorded in the lock still has its Skyrim running.
function Test-GamesLockSessionLive([string] $Path) {
    try {
        $session = Get-Content -Raw -LiteralPath (Join-Path $Path 'skytest-session.json') -ErrorAction Stop | ConvertFrom-Json
    } catch { return $false }
    if (-not $session.pid) { return $false }
    $process = Get-Process -Id $session.pid -ErrorAction SilentlyContinue
    return [bool] ($process -and $process.ProcessName -eq 'SkyrimSE')
}

# Why a write into the games mustn't happen under $Lock (Get-GamesLock), or $null. Someone else's lock always refuses.
# Without the lock (free, or stale): -MustHold refuses too, and so does -Kept (the store of a test session's files that
# are kept right now). -StaleToo lets a stale lock through (skytest stop clears one up before it lets it go).
function Get-GamesLockRefusal {
    param($Lock, [switch] $MustHold, [string] $Kept, [switch] $StaleToo)
    if ($Lock.State -eq 'ours') { return $null }
    if ($Lock.State -eq 'other') {
        return "the games lock is '$($Lock.Holder)' since $($Lock.Since) ($($Lock.Path)), not this checkout's ('$($Lock.Identity)'): another session has the games. Wait for it."
    }
    if ($Lock.State -eq 'stale' -and $StaleToo) { return $null }
    $state = if ($Lock.State -eq 'stale') { "$($Lock.Path) is a stale one of '$($Lock.Holder)'" } else { "$($Lock.Path) is free" }
    if ($MustHold) {
        return "this checkout doesn't hold the games lock ($state). scripts/skytest.ps1 session and stop take it, and deploy and restore under it."
    }
    if ($Kept) {
        return "a test session's files are kept ($Kept) and this checkout doesn't hold the games lock ($state). scripts/test-deploy.ps1 restore -Force puts the game's own files back first (forget drops the copies instead)."
    }
    return $null
}

# Throws unless this checkout may write into the games now; $Doing names the script and what it was asked, for the
# message. -KeptToo: also refuse without the lock while a test session's files are kept. -Force (whose name there is
# $ForceName) goes ahead all the same, with a warning.
function Assert-GamesLock {
    param([Parameter(Mandatory)] [string] $Doing, [switch] $MustHold, [switch] $KeptToo, [switch] $StaleToo, [switch] $Force,
        [string] $ForceName = '-Force')
    $config = if (Test-Path -LiteralPath (Join-Path $RepoRoot 'local.props')) { Get-LocalConfig } else { @{} }
    $lock = Get-GamesLock (Get-GamesLockPath $config) (Get-GamesLockIdentity $RepoRoot)
    $kept = if ($KeptToo -and (Test-Path -LiteralPath (Join-Path $TestSessionStore 'list.json'))) { $TestSessionStore } else { '' }
    $refusal = Get-GamesLockRefusal $lock -MustHold:$MustHold -Kept $kept -StaleToo:$StaleToo
    if ($refusal) {
        if (-not $Force) { throw "$Doing refused: $refusal With no session using the games, $ForceName goes ahead anyway." }
        Write-Warning "${Doing}: $ForceName, going ahead although $refusal"
    } elseif ($lock.State -eq 'stale' -and $StaleToo) {
        Write-Host "${Doing}: the games lock is a stale one of '$($lock.Holder)', going ahead." -ForegroundColor Yellow
    }
}
