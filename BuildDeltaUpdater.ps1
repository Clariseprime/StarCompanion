param(
    [Parameter(Mandatory = $true)][string]$PayloadDirectory,
    [Parameter(Mandatory = $true)][string[]]$BaselineDirectories,
    [Parameter(Mandatory = $true)][string]$OutputPath,
    [string]$Makensis = 'C:\Program Files (x86)\NSIS\makensis.exe',
    [string]$SevenZip = 'C:\Program Files\7-Zip\7z.exe'
)
$ErrorActionPreference = 'Stop'
$coreFiles = @('星伴.exe', 'StarCitizenFleetManager.deps.json', 'StarCitizenFleetManager.dll', 'starcompanion.integrity')
$additionalFiles = @('Resources\Notices\Chromium-Dino-Attribution.txt', 'Resources\Notices\Chromium-Dino-LICENSE.txt')
$patchFiles = @($coreFiles) + @($additionalFiles)
$installerManagedFiles = @('uninstall.exe')
$payload = (Resolve-Path -LiteralPath $PayloadDirectory).Path.TrimEnd('\')
$output = [IO.Path]::GetFullPath($OutputPath)
$outputDirectory = Split-Path -Parent $output
function Read-Hashes([string]$directory) {
    $hashes = @{}
    foreach ($file in Get-ChildItem -LiteralPath $directory -Recurse -File) {
        $relative = $file.FullName.Substring($directory.TrimEnd('\').Length + 1)
        $hashes[$relative] = (Get-FileHash -LiteralPath $file.FullName -Algorithm SHA256).Hash
    }
    return $hashes
}
function Select-PatchHashes($hashes) {
    $selected = [ordered]@{}
    foreach ($name in $coreFiles) {
        if (-not $hashes.ContainsKey($name)) { throw "Missing release file: $name" }
        $selected[$name] = $hashes[$name]
    }
    return $selected
}
$targetHashes = Read-Hashes $payload
foreach ($name in $patchFiles) {
    if (-not $targetHashes.ContainsKey($name)) { throw "Missing release file: $name" }
}
$baselines = @()
foreach ($directory in $BaselineDirectories) {
    $baselinePath = (Resolve-Path -LiteralPath $directory).Path.TrimEnd('\')
    $hashes = Read-Hashes $baselinePath
    # Stop when a new release changes anything outside this patch's file list.
    foreach ($relative in (@($targetHashes.Keys) + @($hashes.Keys) | Sort-Object -Unique)) {
        if ($relative -notin $patchFiles -and $relative -notin $installerManagedFiles -and $targetHashes[$relative] -ne $hashes[$relative]) {
            throw "Additional changed file must be included before building: $relative"
        }
    }
    $baselines += Select-PatchHashes $hashes
}
if ($baselines.Count -eq 0) { throw 'At least one baseline is required.' }
$version = ([xml](Get-Content -LiteralPath (Join-Path $PSScriptRoot 'StarCitizenFleetManager.csproj') -Raw)).Project.PropertyGroup.Version | Where-Object { $_ } | Select-Object -First 1
$fileVersion = [Diagnostics.FileVersionInfo]::GetVersionInfo((Join-Path $payload '星伴.exe')).FileVersion
if ([version]$fileVersion -ne [version]"$version.0") { throw 'Payload and source versions differ.' }
$manifestPath = Join-Path $PSScriptRoot 'UpdaterPatchManifest.json'
$previousManifest = $null
if (Test-Path -LiteralPath $manifestPath) {
    $previousManifest = Get-Content -LiteralPath $manifestPath -Raw -Encoding UTF8 | ConvertFrom-Json
    if ([version]$previousManifest.Version -gt [version]$version) { throw 'Existing update manifest is newer than the source version.' }
}
$uniqueBaselines = @()
$baselineSignatures = [System.Collections.Generic.HashSet[string]]::new([StringComparer]::OrdinalIgnoreCase)
foreach ($candidate in (@($baselines) + @($previousManifest.Baselines))) {
    if ($null -eq $candidate) { continue }
    $isDictionary = $candidate -is [System.Collections.IDictionary]
    $propertyCount = if ($isDictionary) { $candidate.Count } else { @($candidate.PSObject.Properties).Count }
    if ($propertyCount -ne $coreFiles.Count) { throw 'Existing baseline manifest has an invalid file set.' }
    $selected = [ordered]@{}
    foreach ($name in $coreFiles) {
        if ($isDictionary) {
            if (-not $candidate.Contains($name)) { throw "Existing baseline hash is missing: $name" }
            $value = [string]$candidate[$name]
        } else {
            $property = $candidate.PSObject.Properties[$name]
            if ($null -eq $property) { throw "Existing baseline hash is missing: $name" }
            $value = [string]$property.Value
        }
        if ($value -notmatch '^[0-9A-Fa-f]{64}$') { throw "Existing baseline hash is invalid: $name" }
        $selected[$name] = $value.ToUpperInvariant()
    }
    $signature = ($coreFiles | ForEach-Object { $selected[$_] }) -join '|'
    if ($baselineSignatures.Add($signature)) { $uniqueBaselines += ,$selected }
}
$baselines = $uniqueBaselines
$patchHashes = [ordered]@{}
foreach ($name in $patchFiles) { $patchHashes[$name] = $targetHashes[$name] }
$manifest = [ordered]@{ Version = $version; Files = $patchHashes; Baselines = $baselines }
[IO.File]::WriteAllText($manifestPath, ($manifest | ConvertTo-Json -Depth 5), [Text.UTF8Encoding]::new($true))
$helper = Join-Path $PSScriptRoot 'UpdaterPatchCheck.ps1'
& powershell.exe -NoProfile -ExecutionPolicy Bypass -File $helper $payload post $manifestPath
if ($LASTEXITCODE -ne 0) { throw 'Payload preflight failed.' }
$work = Join-Path ([IO.Path]::GetTempPath()) ('StarCompanionDelta-' + [Guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $work -Force | Out-Null
$temporaryExe = Join-Path $work 'update.exe'
& $Makensis "/DAPP_VERSION=$version" "/DAPP_PAYLOAD=$payload" "/DUPDATER_OUTPUT=$temporaryExe" "/DPATCH_MANIFEST=$manifestPath" (Join-Path $PSScriptRoot 'StarCompanionDeltaUpdater.nsi')
if ($LASTEXITCODE -ne 0) { throw 'NSIS compilation failed.' }
$extracted = Join-Path $work 'extracted'
& $SevenZip x $temporaryExe "-o$extracted" -y -bso0 -bsp0
if ($LASTEXITCODE -ne 0) { throw 'Cannot inspect compiled update package.' }
$plugins = Join-Path $extracted '$PLUGINSDIR'
$patch = Join-Path $plugins 'patch'
if (@(Get-ChildItem -LiteralPath $patch -File -Recurse).Count -ne $patchFiles.Count) { throw 'Unexpected packaged files.' }
foreach ($name in @('UpdaterPatchManifest.json', 'UpdaterPatchCheck.ps1')) {
    if ((Get-FileHash -LiteralPath (Join-Path $plugins $name)).Hash -ne (Get-FileHash -LiteralPath (Join-Path $PSScriptRoot $name)).Hash) { throw "Packaged control file differs: $name" }
}
& powershell.exe -NoProfile -ExecutionPolicy Bypass -File (Join-Path $plugins 'UpdaterPatchCheck.ps1') $patch post (Join-Path $plugins 'UpdaterPatchManifest.json')
if ($LASTEXITCODE -ne 0) { throw 'Compiled package contains mismatched payload files.' }
New-Item -ItemType Directory -Path $outputDirectory -Force | Out-Null
Copy-Item -LiteralPath $temporaryExe -Destination $output -Force
$report = [ordered]@{ Version = $version; Bytes = (Get-Item -LiteralPath $output).Length; Sha256 = (Get-FileHash -LiteralPath $output).Hash; Files = $manifest.Files; BaselineCount = $baselines.Count; PackageInspectedWith7Zip = $true; PackagedPayloadVerified = $true }
$report | ConvertTo-Json -Depth 5 | Set-Content -LiteralPath (Join-Path $outputDirectory 'delta-verification.json') -Encoding utf8
Remove-Item -LiteralPath $work -Recurse -Force
$report | ConvertTo-Json -Depth 5
