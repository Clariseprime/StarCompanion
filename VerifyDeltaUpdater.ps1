param(
    [Parameter(Mandatory = $true)][string]$PackagePath,
    [Parameter(Mandatory = $true)][string[]]$BaselineDirectories,
    [string]$SevenZip = 'C:\Program Files\7-Zip\7z.exe',
    [string]$Makensis = 'C:\Program Files (x86)\NSIS\makensis.exe'
)
$ErrorActionPreference = 'Stop'
$files = @('星伴.exe', 'StarCitizenFleetManager.deps.json', 'StarCitizenFleetManager.dll', 'starcompanion.integrity')
$tempRoot = [IO.Path]::GetFullPath([IO.Path]::GetTempPath()).TrimEnd('\')
$work = Join-Path $tempRoot ('StarCompanionPatchChecks-' + [Guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $work | Out-Null
$script:checks = 0
function Assert-Check([bool]$value, [string]$label) {
    if (-not $value) { throw $label }
    $script:checks++
}
function Expect-Code([string]$directory, [string]$mode, [int]$expected, [string]$manifest = $script:manifest) {
    & powershell.exe -NoProfile -ExecutionPolicy Bypass -File $script:helper $directory $mode $manifest
    Assert-Check ($LASTEXITCODE -eq $expected) "$mode returned $LASTEXITCODE; expected $expected"
}
try {
    & $SevenZip x $PackagePath "-o$work\extracted" -y -bso0 -bsp0
    Assert-Check ($LASTEXITCODE -eq 0) 'Package extraction failed'
    $plugins = Join-Path $work 'extracted\$PLUGINSDIR'
    $patch = Join-Path $plugins 'patch'
    $script:helper = Join-Path $plugins 'UpdaterPatchCheck.ps1'
    $script:manifest = Join-Path $plugins 'UpdaterPatchManifest.json'
    Assert-Check (@(Get-ChildItem -LiteralPath $patch -File -Recurse).Count -eq 4) 'Unexpected payload files'
    Expect-Code $patch post 0
    $target = Join-Path $work 'target'
    New-Item -ItemType Directory -Path $target | Out-Null
    $token = Join-Path $target 'cryptolens.activate-token'
    $data = Join-Path $target 'user-data-sentinel.json'
    [IO.File]::WriteAllText($token, 'isolated-test-token')
    [IO.File]::WriteAllText($data, '{"preserve":true}')
    $tokenHash = (Get-FileHash -LiteralPath $token).Hash
    $dataHash = (Get-FileHash -LiteralPath $data).Hash
    foreach ($baseline in $BaselineDirectories) {
        foreach ($name in $files) { Copy-Item -LiteralPath (Join-Path $baseline $name) -Destination (Join-Path $target $name) -Force }
        Expect-Code $target pre 0
        foreach ($name in $files) { Copy-Item -LiteralPath (Join-Path $patch $name) -Destination (Join-Path $target $name) -Force }
        Expect-Code $target post 0
        Expect-Code $target pre 12
        Assert-Check ((Get-FileHash -LiteralPath $token).Hash -eq $tokenHash -and (Get-FileHash -LiteralPath $data).Hash -eq $dataHash) 'Update altered preserved test data'
        # Restore the baseline files to check the rollback file set without running the installer UI.
        foreach ($name in $files) { Copy-Item -LiteralPath (Join-Path $baseline $name) -Destination (Join-Path $target $name) -Force }
        Expect-Code $target pre 0
    }
    foreach ($name in $files) { Copy-Item -LiteralPath (Join-Path $patch $name) -Destination (Join-Path $target $name) -Force }
    Copy-Item -LiteralPath (Join-Path $BaselineDirectories[0] 'starcompanion.integrity') -Destination (Join-Path $target 'starcompanion.integrity') -Force
    Expect-Code $target pre 11
    Expect-Code $target post 11
    foreach ($name in $files) { Copy-Item -LiteralPath (Join-Path $patch $name) -Destination (Join-Path $target $name) -Force }
    [IO.File]::AppendAllText((Join-Path $target 'StarCitizenFleetManager.dll'), 'tampered')
    Expect-Code $target post 11
    Remove-Item -LiteralPath (Join-Path $target 'StarCitizenFleetManager.dll')
    Expect-Code $target pre 11
    Copy-Item -LiteralPath (Join-Path $patch 'StarCitizenFleetManager.dll') -Destination $target
    Remove-Item -LiteralPath $token
    Expect-Code $target pre 11
    $badManifest = Join-Path $work 'invalid.json'
    [IO.File]::WriteAllText($badManifest, '{"Files":{}}')
    Expect-Code $target post 20 $badManifest
    $rejectedOutput = Join-Path $work 'must-not-build.exe'
    & $Makensis "/DAPP_PAYLOAD=$($BaselineDirectories[0])" "/DPATCH_MANIFEST=$script:manifest" "/DUPDATER_OUTPUT=$rejectedOutput" (Join-Path $PSScriptRoot 'StarCompanionDeltaUpdater.nsi') *> (Join-Path $work 'expected-build-rejection.log')
    Assert-Check ($LASTEXITCODE -ne 0 -and -not (Test-Path -LiteralPath $rejectedOutput)) 'Mismatched payload was not blocked at compile time'
    Write-Output "Updater checks: $script:checks passed; extracted payload, all baselines, unchanged data, rollback file sets, tamper/missing-file rejection and compile-time rejection."
}
finally {
    if ([string]::Equals([IO.Path]::GetDirectoryName([IO.Path]::GetFullPath($work)), $tempRoot, [StringComparison]::OrdinalIgnoreCase)) {
        Remove-Item -LiteralPath $work -Recurse -Force
    }
}
