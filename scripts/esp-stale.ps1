<#
.SYNOPSIS
    Whether tools/out/esp/PerkeleRim.esp is older than what scripts/build-esp.ps1 builds it from: esp-gen's code
    (tools/esp-gen, and the files its EspGen.csproj compiles in from elsewhere, msc/src/Link/SatsumaBay.cs) and its layout
    (tools/esp-gen/layout/*.json). A merge that moves the garage leaves the old ESP in tools/out, and a test session would
    deploy the garage as it was. scripts/build.ps1 rebuilds a stale ESP; deploy-local.ps1, test-deploy.ps1 (a test
    session's deploy), restart-games.ps1 and package.ps1 refuse one. It goes by the files' times, so a source deleted
    since the ESP was built goes unnoticed. Dot-source it; scripts/test.ps1 covers it (scripts/tests). Runs on Windows
    PowerShell 5.1 too.
#>

# The sources written after the ESP, relative to the repo ($EspGen's grandparent) with forward slashes, sorted: esp-gen's
# code (.cs, .csproj) and layout (.json), not its tests or build output, and what its .csproj compiles in from outside it.
# None when the ESP is fresh or was never built.
function Get-StaleEspSources(
    [string] $EspGen = (Join-Path $PSScriptRoot '../tools/esp-gen'),
    [string] $Esp = (Join-Path $PSScriptRoot '../tools/out/esp/PerkeleRim.esp')
) {
    if (-not (Test-Path -LiteralPath $Esp)) { return @() }
    $built = (Get-Item -LiteralPath $Esp).LastWriteTimeUtc
    $root = (Resolve-Path -LiteralPath $EspGen).ProviderPath.TrimEnd('\', '/')
    $repo = Split-Path (Split-Path $root)
    $sources = @(Get-ChildItem -LiteralPath $root -Recurse -File |
        Where-Object { $_.Extension -in '.cs', '.csproj', '.json' -and
            $_.FullName.Substring($root.Length + 1) -notmatch '^(bin|obj|tests)[\\/]' })
    foreach ($project in @($sources | Where-Object { $_.Extension -eq '.csproj' })) {
        foreach ($item in ([xml] (Get-Content -Raw -LiteralPath $project.FullName)).SelectNodes('//Compile[@Include]')) {
            $include = $item.GetAttribute('Include')
            if ($include -match '[*?]') { continue }
            $file = [IO.Path]::GetFullPath((Join-Path $project.DirectoryName $include))
            if (-not $file.StartsWith("$root\") -and (Test-Path -LiteralPath $file -PathType Leaf)) { $sources += Get-Item -LiteralPath $file }
        }
    }
    return @($sources | Where-Object { $_.LastWriteTimeUtc -gt $built } |
        ForEach-Object { $_.FullName.Substring($repo.Length + 1) -replace '\\', '/' } | Sort-Object -Unique)
}

# Why the ESP is stale ("PerkeleRim.esp is older than tools/esp-gen/layout/garage.json"), or $null when it isn't.
function Get-StaleEspReason(
    [string] $EspGen = (Join-Path $PSScriptRoot '../tools/esp-gen'),
    [string] $Esp = (Join-Path $PSScriptRoot '../tools/out/esp/PerkeleRim.esp')
) {
    $stale = @(Get-StaleEspSources $EspGen $Esp)
    if (-not $stale) { return $null }
    $names = @($stale | Select-Object -First 3) -join ', '
    if ($stale.Count -gt 3) { $names += " and $($stale.Count - 3) more" }
    return "PerkeleRim.esp is older than $names"
}

# Refuses a stale ESP before anything is deployed or packaged.
function Assert-EspFresh(
    [string] $EspGen = (Join-Path $PSScriptRoot '../tools/esp-gen'),
    [string] $Esp = (Join-Path $PSScriptRoot '../tools/out/esp/PerkeleRim.esp')
) {
    $reason = Get-StaleEspReason $EspGen $Esp
    if ($reason) { throw "${reason}: run scripts/build-esp.ps1 (scripts/build.ps1 rebuilds it too), then try again." }
}
