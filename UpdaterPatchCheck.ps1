param(
    [Parameter(Mandatory = $true)][string]$TargetDirectory,
    [Parameter(Mandatory = $true)][ValidateSet('pre', 'post')][string]$Mode,
    [Parameter(Mandatory = $true)][string]$ManifestPath
)
$ErrorActionPreference = 'Stop'
try {
    $coreFiles = @('星伴.exe', 'StarCitizenFleetManager.deps.json', 'StarCitizenFleetManager.dll', 'starcompanion.integrity')
    $patchFiles = @($coreFiles) + @('Resources\Notices\Chromium-Dino-Attribution.txt', 'Resources\Notices\Chromium-Dino-LICENSE.txt')
    $config = Get-Content -LiteralPath $ManifestPath -Raw -Encoding UTF8 | ConvertFrom-Json
    $manifestFiles = @($config.Files.PSObject.Properties | ForEach-Object { $_.Name })
    if ($manifestFiles.Count -ne $patchFiles.Count -or @($patchFiles | Where-Object { $_ -notin $manifestFiles }).Count -ne 0) { throw 'Invalid update file set.' }
    $actual = @{}
    foreach ($name in $patchFiles) {
        $path = Join-Path $TargetDirectory $name
        if (-not (Test-Path -LiteralPath $path -PathType Leaf)) { continue }
        $stream = [IO.File]::OpenRead($path)
        $sha = [Security.Cryptography.SHA256]::Create()
        try { $actual[$name] = [BitConverter]::ToString($sha.ComputeHash($stream)).Replace('-', '') }
        finally { $sha.Dispose(); $stream.Dispose() }
    }
    function Test-FileSet($expected, [string[]]$expectedFiles) {
        if ($null -eq $expected -or @($expected.PSObject.Properties).Count -ne $expectedFiles.Count) { throw 'Invalid update manifest.' }
        $allMatch = $true
        foreach ($name in $expectedFiles) {
            $property = $expected.PSObject.Properties[$name]
            if ($null -eq $property -or $property.Value -notmatch '^[0-9A-Fa-f]{64}$') { throw 'Invalid file hash in update manifest.' }
            $allMatch = $allMatch -and $actual.ContainsKey($name) -and [string]::Equals($actual[$name], $property.Value, [StringComparison]::OrdinalIgnoreCase)
        }
        return $allMatch
    }
    $isCurrent = Test-FileSet $config.Files $patchFiles
    if ($Mode -eq 'post') { if ($isCurrent) { exit 0 }; exit 11 }
    foreach ($name in $coreFiles) { if (-not $actual.ContainsKey($name)) { exit 11 } }
    if (-not (Test-Path -LiteralPath (Join-Path $TargetDirectory 'cryptolens.activate-token') -PathType Leaf)) { exit 11 }
    $targetExe = [IO.Path]::GetFullPath((Join-Path $TargetDirectory '星伴.exe'))
    foreach ($process in (Get-Process -Name '星伴' -ErrorAction SilentlyContinue)) {
        if (-not $process.Path) { exit 20 }
        if ([string]::Equals([IO.Path]::GetFullPath($process.Path), $targetExe, [StringComparison]::OrdinalIgnoreCase)) { exit 10 }
    }
    if ($isCurrent) { exit 12 }
    foreach ($baseline in $config.Baselines) {
        if (Test-FileSet $baseline $coreFiles) {
            $compatibleAssets = $true
            foreach ($name in ($patchFiles | Where-Object { $_ -notin $coreFiles })) {
                if ($actual.ContainsKey($name) -and -not [string]::Equals($actual[$name], $config.Files.PSObject.Properties[$name].Value, [StringComparison]::OrdinalIgnoreCase)) { $compatibleAssets = $false }
            }
            if ($compatibleAssets) { exit 0 }
        }
    }
    exit 11
}
catch { [Console]::Error.WriteLine('Update validation failed: ' + $_.Exception.Message); exit 20 }
