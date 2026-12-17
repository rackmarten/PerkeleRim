# Pester 5 tests for scripts/esp-stale.ps1 (a PerkeleRim.esp older than its sources), run by scripts/test.ps1.

BeforeAll {
    . (Join-Path $PSScriptRoot '..\esp-stale.ps1')

    function Set-Written([string] $Path, [datetime] $When) {
        New-Item -ItemType Directory -Force (Split-Path $Path) | Out-Null
        if (-not (Test-Path -LiteralPath $Path)) { [IO.File]::WriteAllText($Path, 'x') }
        (Get-Item -LiteralPath $Path).LastWriteTimeUtc = $When
    }
}

Describe 'Get-StaleEspSources, Get-StaleEspReason and Assert-EspFresh' {
    BeforeEach {
        # A repo in miniature: esp-gen, its layout and tests, the MSC file its project compiles in, and a built ESP.
        $root = Join-Path $TestDrive ([guid]::NewGuid())
        $espGen = Join-Path $root 'tools\esp-gen'
        $esp = Join-Path $root 'tools\out\esp\PerkeleRim.esp'
        $built = [datetime]::UtcNow.AddHours(-1)
        $before = $built.AddMinutes(-10)
        $after = $built.AddMinutes(10)
        New-Item -ItemType Directory -Force $espGen | Out-Null
        [IO.File]::WriteAllText((Join-Path $espGen 'EspGen.csproj'), @'
<Project Sdk="Microsoft.NET.Sdk">
  <ItemGroup>
    <Compile Remove="tests/**" />
    <Compile Include="..\..\msc\src\Link\SatsumaBay.cs" Link="SatsumaBay.cs" />
    <Compile Include="..\..\msc\src\Generated\*.cs" />
  </ItemGroup>
</Project>
'@)
        foreach ($source in 'tools\esp-gen\EspGen.csproj', 'tools\esp-gen\Program.cs', 'tools\esp-gen\layout\garage.json',
            'tools\esp-gen\layout\README.md', 'tools\esp-gen\tests\LayoutExportTests.cs', 'msc\src\Link\SatsumaBay.cs',
            'msc\src\Link\Other.cs') {
            Set-Written (Join-Path $root $source) $before
        }
        Set-Written $esp $built
    }

    It 'passes an ESP built after all of its sources (no rebuild, deploys as before)' {
        Get-StaleEspSources $espGen $esp | Should -BeNullOrEmpty
        Get-StaleEspReason $espGen $esp | Should -BeNullOrEmpty
        { Assert-EspFresh $espGen $esp } | Should -Not -Throw
    }

    It 'finds a layout written after the ESP and refuses to deploy it' {
        Set-Written (Join-Path $espGen 'layout\garage.json') $after
        Get-StaleEspSources $espGen $esp | Should -Be @('tools/esp-gen/layout/garage.json')
        Get-StaleEspReason $espGen $esp | Should -Be 'PerkeleRim.esp is older than tools/esp-gen/layout/garage.json'
        { Assert-EspFresh $espGen $esp } | Should -Throw '*garage.json: run scripts/build-esp.ps1*'
    }

    It "finds esp-gen's code and project written after the ESP" {
        Set-Written (Join-Path $espGen 'Program.cs') $after
        Set-Written (Join-Path $espGen 'EspGen.csproj') $after
        Get-StaleEspSources $espGen $esp | Should -Be @('tools/esp-gen/EspGen.csproj', 'tools/esp-gen/Program.cs')
    }

    It 'finds a file the project compiles in from outside esp-gen, and only that one' {
        Set-Written (Join-Path $root 'msc\src\Link\SatsumaBay.cs') $after
        Set-Written (Join-Path $root 'msc\src\Link\Other.cs') $after
        Get-StaleEspSources $espGen $esp | Should -Be @('msc/src/Link/SatsumaBay.cs')
    }

    It "ignores esp-gen's tests, build output and docs" {
        Set-Written (Join-Path $espGen 'tests\LayoutExportTests.cs') $after
        Set-Written (Join-Path $espGen 'obj\project.assets.json') $after
        Set-Written (Join-Path $espGen 'bin\Release\EspGen.deps.json') $after
        Set-Written (Join-Path $espGen 'layout\README.md') $after
        Get-StaleEspSources $espGen $esp | Should -BeNullOrEmpty
        { Assert-EspFresh $espGen $esp } | Should -Not -Throw
    }

    It 'names three sources and counts the rest' {
        foreach ($source in 'A.cs', 'B.cs', 'C.cs', 'D.cs', 'E.cs') { Set-Written (Join-Path $espGen $source) $after }
        Get-StaleEspReason $espGen $esp | Should -Be 'PerkeleRim.esp is older than tools/esp-gen/A.cs, tools/esp-gen/B.cs, tools/esp-gen/C.cs and 2 more'
    }

    It 'leaves an ESP never built alone (deploy-local.ps1 skips it)' {
        Remove-Item -LiteralPath $esp
        Set-Written (Join-Path $espGen 'layout\garage.json') $after
        Get-StaleEspSources $espGen $esp | Should -BeNullOrEmpty
        { Assert-EspFresh $espGen $esp } | Should -Not -Throw
    }

    It "reads the repo's own esp-gen and its SatsumaBay.cs by default" {
        { Get-StaleEspReason } | Should -Not -Throw
    }
}
