# Pester 5 tests for the games lock guard (scripts/games-lock.ps1) and the scripts that write into the game folders,
# run by scripts/test.ps1. The scripts run as copies in a fake checkout, with fake game folders and its own lock, and
# with the process commands stubbed: nothing here reads the machine's games or its lock.

BeforeAll {
    . (Join-Path $PSScriptRoot '..\common.ps1')
    . (Join-Path $PSScriptRoot '..\games-lock.ps1')

    function Set-Lock([string] $Path, [string] $Holder, [int] $MinutesOld = 0, $SessionPid = $null) {
        New-Item -ItemType Directory -Force $Path | Out-Null
        $owner = Join-Path $Path 'owner.txt'
        [IO.File]::WriteAllText($owner, "$Holder, 2026-12-01T20:00:00")
        (Get-Item -LiteralPath $owner).LastWriteTime = (Get-Date).AddMinutes(-$MinutesOld)
        if ($SessionPid) { [IO.File]::WriteAllText((Join-Path $Path 'skytest-session.json'), "{`"pid`": $SessionPid}") }
    }

    $savedEnv = @{}
    foreach ($name in 'SKYTEST_GAMES_LOCK', 'SKYTEST_OWNER', 'LOCALAPPDATA', 'USERPROFILE', 'PERKELERIM_MSC_SAVE') {
        $savedEnv[$name] = [Environment]::GetEnvironmentVariable($name)
    }
    $env:SKYTEST_GAMES_LOCK = $null
    $env:SKYTEST_OWNER = $null
    $env:PERKELERIM_MSC_SAVE = $null
}

AfterAll {
    foreach ($name in $savedEnv.Keys) { [Environment]::SetEnvironmentVariable($name, $savedEnv[$name]) }
}

Describe 'Get-GamesLockPath and Get-GamesLockIdentity' {
    AfterEach { $env:SKYTEST_GAMES_LOCK = $null; $env:SKYTEST_OWNER = $null }

    It "takes SKYTEST_GAMES_LOCK over local.props' GamesLock over the kit's default" {
        Get-GamesLockPath @{} | Should -BeLike '*\skse-test-kit\games-lock'
        Get-GamesLockPath @{ GamesLock = 'D:\lock' } | Should -Be 'D:\lock'
        $env:SKYTEST_GAMES_LOCK = 'E:\other'
        Get-GamesLockPath @{ GamesLock = 'D:\lock' } | Should -Be 'E:\other'
    }

    It 'names the checkout, or SKYTEST_OWNER' {
        Get-GamesLockIdentity 'C:\Mods\one' | Should -Be 'skytest PerkeleRim (C:\Mods\one)'
        $env:SKYTEST_OWNER = 'night run'
        Get-GamesLockIdentity 'C:\Mods\one' | Should -Be 'skytest PerkeleRim (night run)'
    }

    It 'agrees with the test kit about who holds the lock' {
        $kit = Join-Path $PSScriptRoot '..\..\skse\extern\skse-test-kit\powershell\SkyrimTest.psm1'
        if ($PSVersionTable.PSEdition -ne 'Core' -or -not (Test-Path $kit)) { Set-ItResult -Skipped -Because 'the kit needs PowerShell 7 and its submodule'; return }
        Import-Module $kit -Force
        $root = (Resolve-Path (Join-Path $PSScriptRoot '..\..')).Path
        $lock = Join-Path $TestDrive 'kit-lock'
        $props = @{ GamesLock = $lock }
        $name = (Import-PowerShellDataFile (Join-Path $root 'skytest.psd1')).Name
        Enter-GamesLock ([pscustomobject]@{ Name = $name; ModRoot = $root; GamesLock = $lock })
        (Get-GamesLock (Get-GamesLockPath $props) (Get-GamesLockIdentity $root)).State | Should -Be 'ours'
        (Get-GamesLock (Get-GamesLockPath $props) (Get-GamesLockIdentity 'C:\Mods\two')).State | Should -Be 'other'
    }
}

Describe 'Get-GamesLock' {
    BeforeEach { $lock = Join-Path $TestDrive ([guid]::NewGuid()) }

    It 'is free without the folder' {
        (Get-GamesLock $lock 'skytest PerkeleRim (C:\Mods\one)').State | Should -Be 'free'
    }

    It 'is ours when owner.txt names this checkout, in any case' {
        Set-Lock $lock 'skytest PerkeleRim (c:\mods\ONE)' -MinutesOld 500
        (Get-GamesLock $lock 'skytest PerkeleRim (C:\Mods\one)').State | Should -Be 'ours'
    }

    It "is someone else's for another checkout, mod or unnamed holder" {
        Set-Lock $lock 'skytest PerkeleRim (C:\Mods\one-more)'
        $seen = Get-GamesLock $lock 'skytest PerkeleRim (C:\Mods\one)'
        $seen.State | Should -Be 'other'
        $seen.Holder | Should -BeLike 'skytest PerkeleRim (C:\Mods\one-more),*'
        Remove-Item (Join-Path $lock 'owner.txt')
        (Get-GamesLock $lock 'skytest PerkeleRim (C:\Mods\one)').State | Should -Be 'other'
    }

    It 'is stale once not refreshed for 90 minutes, unless its test Skyrim still runs' {
        Set-Lock $lock 'skytest AhShitRim (C:\Mods\two)' -MinutesOld 91 -SessionPid 4321
        Mock Get-Process { }
        (Get-GamesLock $lock 'skytest PerkeleRim (C:\Mods\one)').State | Should -Be 'stale'
        Mock Get-Process { [pscustomobject]@{ ProcessName = 'SkyrimSE' } }
        (Get-GamesLock $lock 'skytest PerkeleRim (C:\Mods\one)').State | Should -Be 'other'
    }
}

Describe 'Get-GamesLockRefusal' {
    BeforeAll {
        function New-Lock($State) { [pscustomobject]@{ Path = 'D:\lock'; Identity = 'skytest PerkeleRim (C:\Mods\one)'; State = $State; Holder = 'skytest AhShitRim (C:\Mods\two), now'; Since = Get-Date } }
    }

    It 'lets the holder do anything' {
        Get-GamesLockRefusal (New-Lock 'ours') -MustHold -Kept 'D:\store' | Should -BeNullOrEmpty
    }

    It "always refuses over someone else's lock, naming the holder" {
        Get-GamesLockRefusal (New-Lock 'other') | Should -BeLike '*AhShitRim*another session*'
        Get-GamesLockRefusal (New-Lock 'other') -StaleToo | Should -Not -BeNullOrEmpty
    }

    It 'without the lock refuses what must hold it, and what runs over kept files: <_>' -ForEach 'free', 'stale' {
        Get-GamesLockRefusal (New-Lock $_) | Should -BeNullOrEmpty
        Get-GamesLockRefusal (New-Lock $_) -MustHold | Should -BeLike "*doesn't hold the games lock*"
        Get-GamesLockRefusal (New-Lock $_) -Kept 'D:\store' | Should -BeLike '*files are kept (D:\store)*restore -Force*'
    }

    It 'lets a stale lock through where asked, a free one not' {
        Get-GamesLockRefusal (New-Lock 'stale') -MustHold -StaleToo | Should -BeNullOrEmpty
        Get-GamesLockRefusal (New-Lock 'free') -MustHold -StaleToo | Should -Not -BeNullOrEmpty
    }
}

Describe 'the scripts that write into the games' {
    BeforeAll {
        $source = (Resolve-Path (Join-Path $PSScriptRoot '..\..')).Path

        function New-File([string] $Path, [string] $Text) {
            New-Item -ItemType Directory -Force (Split-Path $Path) | Out-Null
            [IO.File]::WriteAllText($Path, $Text)
        }

        # Runs a script of the fake checkout in a PowerShell of its own (this edition), where no process command can
        # reach the machine's real processes: the guard failing here mustn't close or start anyone's games.
        # -GameRunning: the stubbed Get-Process reports a My Summer Car, so a script that got as far as closing it would
        # fail on the stubbed Stop-Process instead.
        function Invoke-Fake([string] $Script, [string] $Arguments = '', [switch] $GameRunning) {
            $found = if ($GameRunning) { "if (`$args -notcontains '-Id') { [pscustomobject]@{ Name = 'mysummercar' } }" } else { '' }
            $stubs = "function Get-Process { $found }; function Wait-Process { }; function Stop-Process { throw 'STUB: Stop-Process' }; function Start-Process { throw 'STUB: Start-Process' }; function dotnet { throw 'STUB: dotnet' }"
            $command = "$stubs; Set-StrictMode -Version 3.0; try { & '$(Join-Path $repo $Script)' $Arguments *>&1 | Out-String -Width 4096; exit 0 } catch { `$_.Exception.Message; exit 1 }"
            $output = & (Get-Process -Id $PID).Path -NoProfile -ExecutionPolicy Bypass -Command $command
            return [pscustomobject]@{ Code = $LASTEXITCODE; Text = ($output -join ' ') -replace '\s+', ' ' }
        }
    }

    BeforeEach {
        $base = Join-Path $TestDrive ([guid]::NewGuid().ToString('N').Substring(0, 8))
        $repo = Join-Path $base 'repo'
        $lock = Join-Path $base 'lock'
        $skyrim = Join-Path $base 'Skyrim'
        $msc = Join-Path $base 'MSC'
        $env:LOCALAPPDATA = Join-Path $base 'local'
        $env:USERPROFILE = Join-Path $base 'user'

        foreach ($folder in 'scripts', 'tools', 'launcher') {
            New-Item -ItemType Directory -Force (Join-Path $repo $folder) | Out-Null
            Copy-Item (Join-Path $source "$folder\*.ps1") (Join-Path $repo $folder)
        }
        New-Item -ItemType Directory -Force (Join-Path $repo 'tools\esp-gen'), $msc | Out-Null
        New-File (Join-Path $repo 'local.props') "<Project><PropertyGroup><SkyrimPath>$skyrim</SkyrimPath><MscPath>$msc</MscPath><MscModsPath>$msc\Mods</MscModsPath><GamesLock>$lock</GamesLock></PropertyGroup></Project>"
        New-File (Join-Path $repo 'skse\build\release\PerkeleRim.dll') 'the test build'
        New-File (Join-Path $repo 'skse\build\release\MscMenu.swf') 'menu'
        New-File (Join-Path $repo 'msc\bin\Release\net35\PerkeleRim.dll') 'the test mod'
        New-File (Join-Path $repo 'tools\out\esp\PerkeleRim.esp') 'esp'
        $plugin = Join-Path $skyrim 'Data\SKSE\Plugins\PerkeleRim.dll'
        New-File $plugin "the player's own"
        New-File (Join-Path $env:LOCALAPPDATA 'Skyrim Special Edition\plugins.txt') "*Other.esp`r`n"
        $save = Join-Path $env:USERPROFILE 'AppData\LocalLow\Amistech\My Summer Car\defaultES2File.txt'
        New-File $save "the player's save"
        $saveTime = (Get-Date).AddDays(-30)
        (Get-Item -LiteralPath $save).LastWriteTime = $saveTime
        New-File (Join-Path $repo 'launcher\saves\MSC\defaultES2File.txt') 'the starter save'
        New-File (Join-Path $env:LOCALAPPDATA 'PerkeleRim\msc-saves\baseline\defaultES2File.txt') 'a snapshot'
        $store = Join-Path $env:LOCALAPPDATA 'PerkeleRim\test-session'
        $ours = "skytest PerkeleRim ($repo)"
        $theirs = 'skytest AhShitRim (C:\Mods\two)'
    }

    AfterEach {
        $env:LOCALAPPDATA = $savedEnv['LOCALAPPDATA']
        $env:USERPROFILE = $savedEnv['USERPROFILE']
        $env:PERKELERIM_MSC_SAVE = $null
    }

    It 'refuses a test deploy without the lock, touching nothing' {
        $run = Invoke-Fake 'scripts\test-deploy.ps1' 'deploy'
        $run.Code | Should -Be 1
        $run.Text | Should -BeLike "*test-deploy.ps1 deploy refused: this checkout doesn't hold the games lock*-Force*"
        [IO.File]::ReadAllText($plugin) | Should -Be "the player's own"
        Test-Path $store | Should -BeFalse
    }

    It 'deploys and restores for the holder' {
        Set-Lock $lock $ours
        (Invoke-Fake 'scripts\test-deploy.ps1' 'deploy').Code | Should -Be 0
        [IO.File]::ReadAllText($plugin) | Should -Be 'the test build'
        (Invoke-Fake 'scripts\test-deploy.ps1' 'restore').Code | Should -Be 0
        [IO.File]::ReadAllText($plugin) | Should -Be "the player's own"
    }

    It "plays a copy of the starter MSC save by default, and puts the player's back as it was" {
        Set-Lock $lock $ours
        (Invoke-Fake 'scripts\test-deploy.ps1' 'deploy').Code | Should -Be 0
        [IO.File]::ReadAllText($save) | Should -Be 'the starter save'
        [IO.File]::WriteAllText($save, 'msc wrote the copy')  # MSC writes its save as it starts
        [IO.File]::ReadAllText((Join-Path $repo 'launcher\saves\MSC\defaultES2File.txt')) | Should -Be 'the starter save'
        (Invoke-Fake 'scripts\test-deploy.ps1' 'restore').Code | Should -Be 0
        [IO.File]::ReadAllText($save) | Should -Be "the player's save"
        (Get-Item -LiteralPath $save).LastWriteTime | Should -Be $saveTime
    }

    It "plays the player's own MSC save only opted in, and puts it back as it was before the session" {
        Set-Lock $lock $ours
        $env:PERKELERIM_MSC_SAVE = 'player'
        $run = Invoke-Fake 'scripts\test-deploy.ps1' 'deploy'
        $run.Code | Should -Be 0
        $run.Text | Should -BeLike "*plays the player's own save*"
        [IO.File]::ReadAllText($save) | Should -Be "the player's save"
        [IO.File]::WriteAllText($save, 'msc wrote it')
        $stray = Join-Path (Split-Path $save) 'new.txt'
        [IO.File]::WriteAllText($stray, 'a file msc added')
        (Invoke-Fake 'scripts\test-deploy.ps1' 'restore').Code | Should -Be 0
        [IO.File]::ReadAllText($save) | Should -Be "the player's save"
        (Get-Item -LiteralPath $save).LastWriteTime | Should -Be $saveTime
        Test-Path $stray | Should -BeFalse
    }

    It "puts the player's MSC save back on forget, and drops only the game's files" {
        Set-Lock $lock $ours
        (Invoke-Fake 'scripts\test-deploy.ps1' 'deploy').Code | Should -Be 0
        $stray = Join-Path (Split-Path $save) 'new.txt'
        [IO.File]::WriteAllText($stray, 'a file msc added')
        $run = Invoke-Fake 'scripts\test-deploy.ps1' 'forget'
        $run.Code | Should -Be 0
        $run.Text | Should -BeLike "*Put back the player's My Summer Car save*"
        [IO.File]::ReadAllText($save) | Should -Be "the player's save"
        (Get-Item -LiteralPath $save).LastWriteTime | Should -Be $saveTime
        Test-Path $stray | Should -BeFalse
        [IO.File]::ReadAllText($plugin) | Should -Be 'the test build'  # the game's files stay as they are
        Test-Path $store | Should -BeFalse
    }

    It "doesn't keep a file MSC added as the player's when the session deploys again" {
        Set-Lock $lock $ours
        (Invoke-Fake 'scripts\test-deploy.ps1' 'deploy').Code | Should -Be 0
        $stray = Join-Path (Split-Path $save) 'new.txt'
        [IO.File]::WriteAllText($stray, 'a file msc added')
        (Invoke-Fake 'scripts\test-deploy.ps1' 'deploy').Code | Should -Be 0  # restarted for a new build
        (Invoke-Fake 'scripts\test-deploy.ps1' 'restore').Code | Should -Be 0
        Test-Path $stray | Should -BeFalse
        [IO.File]::ReadAllText($save) | Should -Be "the player's save"
    }

    It 'plays the starter save where MSC has no save folder yet, and leaves none of it behind' {
        Set-Lock $lock $ours
        Remove-Item -Recurse -Force (Split-Path $save)
        (Invoke-Fake 'scripts\test-deploy.ps1' 'deploy').Code | Should -Be 0
        [IO.File]::ReadAllText($save) | Should -Be 'the starter save'
        (Invoke-Fake 'scripts\test-deploy.ps1' 'restore').Code | Should -Be 0
        Test-Path $save | Should -BeFalse
    }

    It 'refuses a session whose starter MSC save is missing, touching nothing' {
        Set-Lock $lock $ours
        Remove-Item -Recurse -Force (Join-Path $repo 'launcher\saves')
        $run = Invoke-Fake 'scripts\test-deploy.ps1' 'deploy'
        $run.Code | Should -Be 1
        $run.Text | Should -BeLike '*no My Summer Car save*'
        [IO.File]::ReadAllText($save) | Should -Be "the player's save"
        [IO.File]::ReadAllText($plugin) | Should -Be "the player's own"
    }

    It "refuses to <_> another session's deploy" -ForEach 'deploy', 'restore', 'restore-anyway', 'forget' {
        Set-Lock $lock $ours
        (Invoke-Fake 'scripts\test-deploy.ps1' 'deploy').Code | Should -Be 0
        Remove-Item -Recurse -Force $lock
        Set-Lock $lock $theirs
        $run = Invoke-Fake 'scripts\test-deploy.ps1' $_
        $run.Code | Should -Be 1
        $run.Text | Should -BeLike "*refused: the games lock is 'skytest AhShitRim*"
        [IO.File]::ReadAllText($plugin) | Should -Be 'the test build'
        Test-Path (Join-Path $store 'list.json') | Should -BeTrue
    }

    It 'refuses to <_> after the lock was let go, unless forced' -ForEach 'restore', 'restore-anyway' {
        Set-Lock $lock $ours
        (Invoke-Fake 'scripts\test-deploy.ps1' 'deploy').Code | Should -Be 0
        Remove-Item -Recurse -Force $lock
        $run = Invoke-Fake 'scripts\test-deploy.ps1' $_
        $run.Code | Should -Be 1
        $run.Text | Should -BeLike "*doesn't hold the games lock*'scripts/test-deploy.ps1 $_ -Force' goes ahead anyway*"
        [IO.File]::ReadAllText($plugin) | Should -Be 'the test build'
        $forced = Invoke-Fake 'scripts\test-deploy.ps1' "$_ -Force"
        $forced.Code | Should -Be 0
        $forced.Text | Should -BeLike '*-Force, going ahead although*'
        [IO.File]::ReadAllText($plugin) | Should -Be "the player's own"
    }

    It 'restores under a stale lock, as skytest stop does for a crashed session' {
        Set-Lock $lock $ours
        (Invoke-Fake 'scripts\test-deploy.ps1' 'deploy').Code | Should -Be 0
        Remove-Item -Recurse -Force $lock
        Set-Lock $lock $theirs -MinutesOld 120
        (Invoke-Fake 'scripts\test-deploy.ps1' 'restore').Code | Should -Be 0
        [IO.File]::ReadAllText($plugin) | Should -Be "the player's own"
    }

    It 'has nothing to refuse in a restore with nothing kept and no lock' {
        $run = Invoke-Fake 'scripts\test-deploy.ps1' 'restore'
        $run.Code | Should -Be 0
        $run.Text | Should -BeLike '*Nothing kept to put back*'
    }

    It 'takes -Force through a test deploy by hand' {
        (Invoke-Fake 'scripts\test-deploy.ps1' 'deploy -Force').Code | Should -Be 0
        [IO.File]::ReadAllText($plugin) | Should -Be 'the test build'
    }

    It 'still deploys by hand with the lock free and nothing kept' {
        (Invoke-Fake 'scripts\deploy-local.ps1').Code | Should -Be 0
        [IO.File]::ReadAllText($plugin) | Should -Be 'the test build'
    }

    It "refuses a deploy by hand while a test session's files are kept, unless forced" {
        New-File (Join-Path $store 'list.json') '[]'
        $run = Invoke-Fake 'scripts\deploy-local.ps1'
        $run.Code | Should -Be 1
        $run.Text | Should -BeLike "*deploy-local.ps1 refused: a test session's files are kept*"
        [IO.File]::ReadAllText($plugin) | Should -Be "the player's own"
        (Invoke-Fake 'scripts\deploy-local.ps1' '-Force').Code | Should -Be 0
        [IO.File]::ReadAllText($plugin) | Should -Be 'the test build'
    }

    It "deploys over its own session's kept files while it holds the lock" {
        New-File (Join-Path $store 'list.json') '[]'
        Set-Lock $lock $ours
        (Invoke-Fake 'scripts\deploy-local.ps1').Code | Should -Be 0
    }

    It "refuses over another session's lock: <Script> <Arguments>" -ForEach @(
        @{ Script = 'scripts\deploy-local.ps1'; Arguments = '' }
        @{ Script = 'scripts\restart-games.ps1'; Arguments = '' }
        @{ Script = 'scripts\restart-games.ps1'; Arguments = '-Build' }
        @{ Script = 'scripts\launch-msc.ps1'; Arguments = '-Hidden' }
        @{ Script = 'scripts\spike.ps1'; Arguments = '-Command dump' }
        @{ Script = 'scripts\msc-save.ps1'; Arguments = 'restore' }
        @{ Script = 'scripts\layout.ps1'; Arguments = 'seed -Force' }
        @{ Script = 'tools\convert-vehicle.ps1'; Arguments = '-Deploy' }
    ) {
        Set-Lock $lock $theirs
        $run = Invoke-Fake $Script $Arguments -GameRunning
        $run.Code | Should -Be 1
        $run.Text | Should -BeLike "$($Script.Replace('\', '/'))*refused: the games lock is 'skytest AhShitRim*"
        [IO.File]::ReadAllText($plugin) | Should -Be "the player's own"
        [IO.File]::ReadAllText($save) | Should -Be "the player's save"
        Test-Path (Join-Path $msc 'PerkeleRim_cmd.txt') | Should -BeFalse
    }

    It "refuses over kept files with the lock free: <Script> <Arguments>" -ForEach @(
        @{ Script = 'scripts\restart-games.ps1'; Arguments = '' }
        @{ Script = 'scripts\msc-save.ps1'; Arguments = 'restore' }
        @{ Script = 'tools\convert-vehicle.ps1'; Arguments = '-Deploy' }
    ) {
        New-File (Join-Path $store 'list.json') '[]'
        $run = Invoke-Fake $Script $Arguments -GameRunning
        $run.Code | Should -Be 1
        $run.Text | Should -BeLike "$($Script.Replace('\', '/'))*refused: a test session's files are kept*"
    }

    It 'restores an MSC save by hand with the lock free, and over another lock only forced' {
        (Invoke-Fake 'scripts\msc-save.ps1' 'restore').Code | Should -Be 0
        [IO.File]::ReadAllText($save) | Should -Be 'a snapshot'
        Set-Lock $lock $theirs
        (Invoke-Fake 'scripts\msc-save.ps1' 'restore -Force').Code | Should -Be 0
    }

    It "lists and snapshots MSC saves whoever holds the lock" {
        Set-Lock $lock $theirs
        (Invoke-Fake 'scripts\msc-save.ps1' 'snapshot mine').Code | Should -Be 0
        (Invoke-Fake 'scripts\msc-save.ps1' 'list').Code | Should -Be 0
    }
}
