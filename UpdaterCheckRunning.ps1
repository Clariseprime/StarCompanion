param([Parameter(Mandatory = $true)][string]$TargetExe)

$target = [System.IO.Path]::GetFullPath($TargetExe)
try {
    $processes = Get-CimInstance Win32_Process -Filter "Name='星伴.exe'" -ErrorAction Stop
    foreach ($process in $processes) {
        if (-not $process.ExecutablePath) {
            exit 20
        }
        if ([string]::Equals([System.IO.Path]::GetFullPath($process.ExecutablePath), $target, [System.StringComparison]::OrdinalIgnoreCase)) {
            exit 10
        }
    }
    exit 0
}
catch {
    exit 20
}
