# Pester 5 tests for scripts/test-session.ps1 (test sessions' file helpers), run by scripts/test.ps1.

BeforeAll {
    . (Join-Path $PSScriptRoot '..\test-session.ps1')
}

Describe 'Save-SessionFiles and Restore-SessionFiles' {
    BeforeEach {
        $game = Join-Path $TestDrive ([guid]::NewGuid())
        $store = Join-Path $game 'store'
        New-Item -ItemType Directory -Force (Join-Path $game 'Plugins') | Out-Null
        $ours = Join-Path $game 'Plugins\PerkeleRim.dll'
        $absent = Join-Path $game 'Plugins\PerkeleRim.pdb'
        $other = Join-Path $game 'Plugins\AhShitRim.dll'
        $missingOther = Join-Path $game 'Plugins\AhShitRim.pdb'
        [IO.File]::WriteAllText($ours, 'the player''s own')
        [IO.File]::WriteAllText($other, 'another mod')
    }

    It 'keeps, notes and sets aside, then puts everything back as it was' {
        Save-SessionFiles $store -Keep @($ours, $absent) -Move @($other, $missingOther) | Should -BeTrue
        Test-Path $other | Should -BeFalse  # set aside
        Test-Path $ours | Should -BeTrue    # only copied
        # The deploy writes over ours and adds the one that wasn't there.
        [IO.File]::WriteAllText($ours, 'the test build')
        [IO.File]::WriteAllText($absent, 'symbols')
        $back = Restore-SessionFiles $store
        $back.Count | Should -Be 3
        [IO.File]::ReadAllText($ours) | Should -Be 'the player''s own'
        Test-Path $absent | Should -BeFalse
        [IO.File]::ReadAllText($other) | Should -Be 'another mod'
        Test-Path $missingOther | Should -BeFalse
        Test-Path $store | Should -BeFalse
    }

    It 'keeps the first copies through a second deploy' {
        Save-SessionFiles $store -Keep @($ours) | Should -BeTrue
        [IO.File]::WriteAllText($ours, 'the test build')
        Save-SessionFiles $store -Keep @($ours) | Should -BeFalse
        [IO.File]::WriteAllText($ours, 'a newer test build')
        [void] (Restore-SessionFiles $store)
        [IO.File]::ReadAllText($ours) | Should -Be 'the player''s own'
    }

    It 'refuses to restore over files that changed since the deploy, unless forced' {
        Save-SessionFiles $store -Keep @($ours) | Should -BeTrue
        [IO.File]::WriteAllText($ours, 'the test build')
        Save-DeployStamps $store
        [IO.File]::WriteAllText($ours, 'a newer release the player installed')
        { Restore-SessionFiles $store } | Should -Throw '*changed since*'
        [IO.File]::ReadAllText($ours) | Should -Be 'a newer release the player installed'
        { Save-SessionFiles $store -Keep @($ours) } | Should -Throw '*changed since*'
        [void] (Restore-SessionFiles $store -Force)
        [IO.File]::ReadAllText($ours) | Should -Be 'the player''s own'
    }

    It 'finishes on a second try what a held file stopped halfway' {
        $ErrorActionPreference = 'Stop'  # as the scripts run it (common.ps1)
        $second = Join-Path $game 'Plugins\Msc.dll'
        [IO.File]::WriteAllText($second, 'the player''s own mod')
        Save-SessionFiles $store -Keep @($ours, $absent, $second) -Move @($other) | Should -BeTrue
        foreach ($path in $ours, $absent, $second) { [IO.File]::WriteAllText($path, 'the test build') }
        Save-DeployStamps $store
        # As a game's DLL still held just after it was closed: readable, not writable.
        $held = [IO.File]::Open($second, 'Open', 'Read', 'Read')
        try { { Restore-SessionFiles $store } | Should -Throw } finally { $held.Dispose() }
        [IO.File]::ReadAllText($ours) | Should -Be 'the player''s own'  # got this far
        Test-Path $other | Should -BeFalse
        @(Get-ChangedSinceDeploy $store).Count | Should -Be 0  # what's back isn't a change
        (Restore-SessionFiles $store) | Should -Contain $second
        [IO.File]::ReadAllText($second) | Should -Be 'the player''s own mod'
        [IO.File]::ReadAllText($other) | Should -Be 'another mod'
        Test-Path $absent | Should -BeFalse
        Test-Path $store | Should -BeFalse
    }

    It "doesn't watch a file the game writes itself" {
        Save-SessionFiles $store -Keep @($ours, $absent) | Should -BeTrue
        [IO.File]::WriteAllText($ours, 'the test build')
        [IO.File]::WriteAllText($absent, 'a load order')
        Save-DeployStamps $store -Skip $absent
        [IO.File]::WriteAllText($absent, 'the load order as the game rewrote it')
        @(Get-ChangedSinceDeploy $store).Count | Should -Be 0
        [void] (Restore-SessionFiles $store)
        Test-Path $absent | Should -BeFalse
    }

    It 'refuses to go on when a file it set aside is back' {
        Save-SessionFiles $store -Keep @($ours) -Move @($other) | Should -BeTrue
        [IO.File]::WriteAllText($other, 'put back by someone')
        { Save-SessionFiles $store -Keep @($ours) -Move @($other) } | Should -Throw '*is back*'
    }

    It "doesn't restore over a newer build of a file it set aside, unless forced" {
        Save-SessionFiles $store -Keep @($ours) -Move @($other) | Should -BeTrue
        Save-DeployStamps $store
        [IO.File]::WriteAllText($other, 'its newer build')
        { Restore-SessionFiles $store } | Should -Throw '*AhShitRim.dll*changed since*'
        [IO.File]::ReadAllText($other) | Should -Be 'its newer build'
        [void] (Restore-SessionFiles $store -Force)
        [IO.File]::ReadAllText($other) | Should -Be 'another mod'
    }

    It 'sets aside a file that turns up only by the second deploy' {
        Remove-Item $other
        Save-SessionFiles $store -Keep @($ours) -Move @($other) | Should -BeTrue
        [IO.File]::WriteAllText($other, 'deployed meanwhile')
        Save-SessionFiles $store -Keep @($ours) -Move @($other) | Should -BeFalse
        Test-Path $other | Should -BeFalse
        [void] (Restore-SessionFiles $store)
        [IO.File]::ReadAllText($other) | Should -Be 'deployed meanwhile'
    }

    It 'has nothing to put back without a list' {
        @(Restore-SessionFiles $store).Count | Should -Be 0
        Read-SessionList $store | Should -BeNullOrEmpty
    }
}

Describe 'Set-IniText' {
    It 'replaces keys in the section and keeps everything else, line endings included' {
        $text = "[General]`r`nenabled = true`r`n`r`n[MSCLoader]`r`nmods = GF`r`nskipIntro = false`r`nskipConfigScreen = false`r`n"
        Set-IniText $text 'MSCLoader' @{ skipIntro = 'true'; skipConfigScreen = 'true' } |
            Should -Be "[General]`r`nenabled = true`r`n`r`n[MSCLoader]`r`nmods = GF`r`nskipIntro = true`r`nskipConfigScreen = true`r`n"
    }

    It 'adds a missing key at the end of its section, before the blank lines' {
        $text = "[MSCLoader]`nmods = GF`n`n[Other]`nx = 1`n"
        Set-IniText $text 'MSCLoader' @{ skipIntro = 'true' } | Should -Be "[MSCLoader]`nmods = GF`nskipIntro = true`n`n[Other]`nx = 1`n"
    }

    It 'adds the section when there is none' {
        Set-IniText "[General]`nenabled = true`n" 'MSCLoader' @{ skipIntro = 'true' } | Should -Be "[General]`nenabled = true`n[MSCLoader]`nskipIntro = true`n"
    }
}

Describe 'Restore-MscDoorstop' {
    It 'puts the kept doorstop_config.ini back once' {
        $msc = Join-Path $TestDrive 'msc'
        $MscDoorstopKept = Join-Path $TestDrive 'kept\doorstop_config.ini.test-backup'  # the function reads it from here
        New-Item -ItemType Directory -Force $msc, (Split-Path $MscDoorstopKept) | Out-Null
        [IO.File]::WriteAllText($MscDoorstopKept, 'skipIntro = false')
        [IO.File]::WriteAllText((Join-Path $msc 'doorstop_config.ini'), 'skipIntro = true')
        Restore-MscDoorstop $msc | Should -BeTrue
        [IO.File]::ReadAllText((Join-Path $msc 'doorstop_config.ini')) | Should -Be 'skipIntro = false'
        Restore-MscDoorstop $msc | Should -BeFalse
    }
}

Describe 'A session''s own My Summer Car save' {
    BeforeEach {
        $root = Join-Path $TestDrive ([guid]::NewGuid())
        $saves = Join-Path $root 'My Summer Car'
        $chosen = Join-Path $root 'half-built'
        $store = Join-Path $root 'store'
        New-Item -ItemType Directory -Force $saves, $chosen | Out-Null
        foreach ($f in 'defaultES2File.txt', 'items.txt', 'meshsave.txt', 'options.txt') { [IO.File]::WriteAllText((Join-Path $saves $f), "player $f") }
        foreach ($f in 'defaultES2File.txt', 'items.txt', 'options.txt') { [IO.File]::WriteAllText((Join-Path $chosen $f), "test $f") }
    }

    It 'covers the save files of both, never the settings' {
        $names = @(Get-MscSavePaths $saves $chosen | ForEach-Object { Split-Path -Leaf $_ })
        $names | Should -Be @('defaultES2File.txt', 'items.txt', 'meshsave.txt')
    }

    It 'plays the chosen save and puts the player''s back on restore' {
        Save-SessionFiles $store -Keep @(Get-MscSavePaths $saves $chosen) | Should -BeTrue
        Use-MscSave $saves $chosen
        [IO.File]::ReadAllText((Join-Path $saves 'defaultES2File.txt')) | Should -Be 'test defaultES2File.txt'
        Test-Path (Join-Path $saves 'meshsave.txt') | Should -BeFalse  # not in the chosen save
        [IO.File]::ReadAllText((Join-Path $saves 'options.txt')) | Should -Be 'player options.txt'
        [void] (Restore-SessionFiles $store)
        foreach ($f in 'defaultES2File.txt', 'items.txt', 'meshsave.txt', 'options.txt') {
            [IO.File]::ReadAllText((Join-Path $saves $f)) | Should -Be "player $f"
        }
    }

    It 'deletes what MSC wrote beside the session''s save, never the settings or the kept files' {
        Save-SessionFiles $store -Keep @(Get-MscSavePaths $saves $chosen) | Should -BeTrue
        Use-MscSave $saves $chosen
        [IO.File]::WriteAllText((Join-Path $saves 'new.txt'), 'msc wrote it')
        $kept = @(Read-SessionList $store | ForEach-Object { $_.path })
        Remove-MscStrayFiles $saves $kept | Should -Be @('new.txt')
        Test-Path (Join-Path $saves 'new.txt') | Should -BeFalse
        Test-Path (Join-Path $saves 'options.txt') | Should -BeTrue
        Test-Path (Join-Path $saves 'defaultES2File.txt') | Should -BeTrue
        Remove-MscStrayFiles $saves @() | Should -BeNullOrEmpty  # nothing kept (a session from before saves were kept): nothing goes
    }

    It 'takes a folder, and refuses one without a save' {
        Resolve-MscSave $chosen | Should -Be (Resolve-Path $chosen).Path
        { Resolve-MscSave (Join-Path $root 'nothing') } | Should -Throw '*no My Summer Car save*'
    }

    It 'is the starter save unless set, and the player''s own only as player' {
        Resolve-MscSave '' $chosen | Should -Be (Resolve-Path $chosen).Path
        Resolve-MscSave $null $chosen | Should -Be (Resolve-Path $chosen).Path
        { Resolve-MscSave '' } | Should -Throw '*starter*'
        { Resolve-MscSave '' (Join-Path $root 'nothing') } | Should -Throw '*no My Summer Car save*'
        Resolve-MscSave 'player' $chosen | Should -BeNullOrEmpty
    }

    It 'keeps the player''s own save files and puts them back as they were' {
        $was = (Get-Date).AddDays(-30)
        (Get-Item (Join-Path $saves 'defaultES2File.txt')).LastWriteTime = $was
        Save-SessionFiles $store -Keep @(Get-MscSavePaths $saves $saves) | Should -BeTrue
        [IO.File]::WriteAllText((Join-Path $saves 'defaultES2File.txt'), 'msc wrote it')
        [IO.File]::WriteAllText((Join-Path $saves 'options.txt'), 'msc settings')
        [void] (Restore-SessionFiles $store)
        [IO.File]::ReadAllText((Join-Path $saves 'defaultES2File.txt')) | Should -Be 'player defaultES2File.txt'
        (Get-Item (Join-Path $saves 'defaultES2File.txt')).LastWriteTime | Should -Be $was
        [IO.File]::ReadAllText((Join-Path $saves 'options.txt')) | Should -Be 'msc settings'  # settings stay MSC's
        Get-MscSavePaths (Join-Path $root 'none') (Join-Path $root 'none') | Should -BeNullOrEmpty  # no MSC save folder yet
    }
}

Describe 'The dev loop''s MSC autoload marker (Set-MscAutoload, Restore-MscAutoload)' {
    BeforeEach {
        $msc = Join-Path $TestDrive ([guid]::NewGuid())
        New-Item -ItemType Directory -Force $msc | Out-Null
        $marker = Join-Path $msc 'PerkeleRim_autoload.txt'
    }

    It 'creates an empty marker, which the mod leaves for the next start (AutoloadMarker.IsOneShot is false for it)' {
        Set-MscAutoload $msc
        (Get-Item $marker).Length | Should -Be 0
    }

    It 'leaves a marker that is there as it is, the launcher''s one-shot text included' {
        [IO.File]::WriteAllText($marker, 'Written by the PerkeleRim launcher.')
        Set-MscAutoload $msc
        [IO.File]::ReadAllText($marker) | Should -Be 'Written by the PerkeleRim launcher.'
    }

    It 'sets the marker aside for -Aside (-NoContinue) and puts it back' {
        Set-MscAutoload $msc
        Set-MscAutoload $msc -Aside
        Test-Path $marker | Should -BeFalse
        Restore-MscAutoload $msc | Should -BeTrue
        Test-Path $marker | Should -BeTrue
        Test-Path "$marker.kept" | Should -BeFalse
    }

    It 'sets nothing aside, and puts nothing back, when there is no marker' {
        Set-MscAutoload $msc -Aside
        Test-Path $marker | Should -BeFalse
        Restore-MscAutoload $msc | Should -BeFalse
    }

    It 'brings a marker left aside by a killed -NoContinue start back at the next start' {
        Set-MscAutoload $msc
        Set-MscAutoload $msc -Aside
        Set-MscAutoload $msc  # the next, normal start
        Test-Path $marker | Should -BeTrue
        Test-Path "$marker.kept" | Should -BeFalse
    }

    It 'drops a stale set-aside copy when a marker is there again' {
        [IO.File]::WriteAllText("$marker.kept", 'old')
        [IO.File]::WriteAllText($marker, '')
        Restore-MscAutoload $msc | Should -BeTrue
        (Get-Item $marker).Length | Should -Be 0
        Test-Path "$marker.kept" | Should -BeFalse
    }
}

Describe 'launch-msc.ps1 and restart-games.ps1 continue MSC''s save' {
    BeforeAll { $scripts = Join-Path $PSScriptRoot '..' }
    It 'launch-msc.ps1 sets the marker for a normal start and takes -NoContinue' {
        $text = Get-Content -Raw -LiteralPath (Join-Path $scripts 'launch-msc.ps1')
        $text | Should -Match '\[switch\] \$NoContinue'
        $text | Should -Match 'Set-MscAutoload \$msc -Aside:\$NoContinue'
    }
    It 'restart-games.ps1 passes -NoContinue on and no longer warns about a missing marker' {
        $text = Get-Content -Raw -LiteralPath (Join-Path $scripts 'restart-games.ps1')
        $text | Should -Match '-NoContinue:\$NoContinue'
        $text | Should -Not -Match 'MSC will stay at its main menu'
    }
}
