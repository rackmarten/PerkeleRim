# Pester 5 tests for scripts/release-notes.ps1, run by scripts/test.ps1.

BeforeAll {
    $script = Join-Path $PSScriptRoot '..\release-notes.ps1'
    $zip = Join-Path $TestDrive 'PerkeleRim-1.2.3.zip'
    $src = Join-Path $TestDrive 'src'
    New-Item -ItemType Directory -Path $src | Out-Null
    Set-Content -LiteralPath (Join-Path $src 'readme.txt') -Value 'hi'
    Add-Type -AssemblyName System.IO.Compression.FileSystem
    [IO.Compression.ZipFile]::CreateFromDirectory($src, $zip)
    $changelog = Join-Path $TestDrive 'CHANGELOG.md'
    $lines = @(
        '# Changelog', '', '## [1.2.3] - 2026-12-17', '',
        '![Teimo at his stall](docs/media/teimo-stall.jpg)', '',
        '![The garage](docs/media/garage.jpg "Garage")', '',
        '- See [the guide](docs/GUIDE.md) and [Discord](https://discord.gg/x).',
        '![Already absolute](https://example.com/a.jpg)', '',
        '## [1.2.2] - 2026-11-23', '', '- Older.'
    )
    Set-Content -LiteralPath $changelog -Value $lines
    $out = Join-Path $TestDrive 'notes.md'
    $savedRepo = $env:GITHUB_REPOSITORY
    $env:GITHUB_REPOSITORY = $null
    & $script -Zip $zip -Changelog $changelog -Out $out | Out-Null
    $notes = Get-Content -Raw -LiteralPath $out
}

AfterAll { $env:GITHUB_REPOSITORY = $savedRepo }

Describe 'release-notes.ps1' {
    It 'points pictures at the raw file on the tag' {
        $notes | Should -Match ([regex]::Escape('![Teimo at his stall](https://github.com/rackmarten/PerkeleRim/raw/v1.2.3/docs/media/teimo-stall.jpg)'))
        $notes | Should -Match ([regex]::Escape('![The garage](https://github.com/rackmarten/PerkeleRim/raw/v1.2.3/docs/media/garage.jpg "Garage")'))
    }
    It 'points other relative links at the blob page on the tag' {
        $notes | Should -Match ([regex]::Escape('[the guide](https://github.com/rackmarten/PerkeleRim/blob/v1.2.3/docs/GUIDE.md)'))
    }
    It 'leaves absolute links alone' {
        $notes | Should -Match ([regex]::Escape('[Discord](https://discord.gg/x)'))
        $notes | Should -Match ([regex]::Escape('![Already absolute](https://example.com/a.jpg)'))
    }
    It 'takes only the version''s own section' {
        $notes | Should -Not -Match 'Older\.'
    }
}
