param(
    [string]$RuntimeRoot = 'C:\Users\fhn\Downloads\TouchBar-Windows-v1.0.1',
    [switch]$OpenSettings
)

$ErrorActionPreference = 'Stop'
$RepoRoot = Split-Path -Parent $MyInvocation.MyCommand.Path
$DotnetSdk = if (Test-Path 'C:\Program Files\dotnet\dotnet.exe') { 'C:\Program Files\dotnet\dotnet.exe' } else { 'dotnet' }

Write-Host "=== [1/5] Building Custom Touch Bar Binaries (Release) ===" -ForegroundColor Cyan
Push-Location $RepoRoot
try {
    if (Test-Path (Join-Path $RepoRoot 'DFRContentHost\obj\project.assets.json')) {
        & $DotnetSdk build DFRContentHost.sln --no-restore -c Release
    } else {
        & $DotnetSdk build DFRContentHost.sln -c Release
    }
    if ($LASTEXITCODE -ne 0) {
        throw "dotnet build failed with exit code $LASTEXITCODE"
    }
} finally {
    Pop-Location
}

$builtHostDll = Join-Path $RepoRoot 'DFRContentHost\bin\Release\netcoreapp3.0\DFRContentHost.dll'
$builtSettingsDll = Join-Path $RepoRoot 'TouchBarSettings\bin\Release\netcoreapp3.1\TouchBarSettings.dll'
if (-not (Test-Path $builtHostDll) -or -not (Test-Path $builtSettingsDll)) {
    throw "Expected build outputs not found: $builtHostDll / $builtSettingsDll"
}

Write-Host "=== [2/5] Stopping Active TouchBar Host Processes ===" -ForegroundColor Cyan
Get-Process -Name 'TouchBar','DFRContentHost','TouchBarSettings' -ErrorAction SilentlyContinue | ForEach-Object {
    Stop-Process -Id $_.Id -Force -ErrorAction SilentlyContinue
}

$targetProcs = Get-CimInstance Win32_Process -Filter "Name='dotnet.exe'" | Where-Object {
    $_.CommandLine -and $_.CommandLine.IndexOf($RuntimeRoot, [System.StringComparison]::OrdinalIgnoreCase) -ge 0
}
foreach ($tp in $targetProcs) {
    Write-Host "  Stopping PID $($tp.ProcessId)..."
    Stop-Process -Id $tp.ProcessId -Force -ErrorAction SilentlyContinue
}
Start-Sleep -Milliseconds 900

Write-Host "=== [3/5] Backing Up Stock DLLs & Copying Custom Build ===" -ForegroundColor Cyan
$destHostDll = Join-Path $RuntimeRoot 'HostApp_v2\DFRContentHost.dll'
$destSettingsDll = Join-Path $RuntimeRoot 'TouchBarSettings.dll'

if ((Test-Path $destHostDll) -and -not (Test-Path "$destHostDll.orig")) {
    Copy-Item -Path $destHostDll -Destination "$destHostDll.orig" -Force
}
if ((Test-Path $destSettingsDll) -and -not (Test-Path "$destSettingsDll.orig")) {
    Copy-Item -Path $destSettingsDll -Destination "$destSettingsDll.orig" -Force
}

Copy-Item -Path $builtHostDll -Destination $destHostDll -Force
Copy-Item -Path $builtSettingsDll -Destination $destSettingsDll -Force
Write-Host "  Updated: $destHostDll" -ForegroundColor Green
Write-Host "  Updated: $destSettingsDll" -ForegroundColor Green

Write-Host "=== [4/5] Launching Updated TouchBar Host Detached ===" -ForegroundColor Cyan
$crashFile = Join-Path $RuntimeRoot 'crash.txt'
$crashBeforeLen = if (Test-Path $crashFile) { (Get-Item $crashFile).Length } else { 0 }

$exePath = Join-Path $RuntimeRoot 'TouchBar.exe'
$launchCmd = if ($OpenSettings) { "`"$exePath`"" } else { "`"$exePath`" --tray" }
$wmiRes = Invoke-CimMethod -ClassName Win32_Process -MethodName Create -Arguments @{
    CommandLine = $launchCmd
    CurrentDirectory = $RuntimeRoot
}
Write-Host "  Win32_Process.Create ReturnValue=$($wmiRes.ReturnValue) LauncherPID=$($wmiRes.ProcessId)"

Write-Host "=== [5/5] Verifying Live Processes & Crash Log ===" -ForegroundColor Cyan
$liveDotnets = @()
for ($attempt = 0; $attempt -lt 20; $attempt++) {
    Start-Sleep -Milliseconds 500
    $liveDotnets = @(Get-CimInstance Win32_Process -Filter "Name='dotnet.exe'" | Where-Object {
        $_.CommandLine -and $_.CommandLine.IndexOf($RuntimeRoot, [System.StringComparison]::OrdinalIgnoreCase) -ge 0
    })
    if ($liveDotnets.Count -ge 2) {
        break
    }
}

foreach ($lp in $liveDotnets) {
    $procObj = Get-Process -Id $lp.ProcessId -ErrorAction SilentlyContinue
    Write-Host "  [LIVE] PID=$($lp.ProcessId) Responding=$($procObj.Responding) Cmd=$($lp.CommandLine)" -ForegroundColor Green
}

$crashAfterLen = if (Test-Path $crashFile) { (Get-Item $crashFile).Length } else { 0 }
if ($crashAfterLen -gt $crashBeforeLen) {
    Write-Host "  [WARN] New crash.txt entries detected:" -ForegroundColor Red
    Get-Content $crashFile -Tail 25
    exit 1
}

if ($liveDotnets.Count -lt 2) {
    throw "Expected both TouchBarSettings.dll and DFRContentHost.dll to be running, found $($liveDotnets.Count) process(es)."
}

Get-Service -Name 'DFRDisplayKm','T2SepBootstrap' -ErrorAction SilentlyContinue |
    Select-Object Status, Name, DisplayName | Format-Table -AutoSize
Write-Host "HOT-SWAP DEPLOYMENT COMPLETE [OK]" -ForegroundColor Green
