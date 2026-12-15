param(
    [ValidateSet("Debug", "Release")]
    [string]$Configuration = "Release",
    [string]$PmxEditorDir = "",
    [switch]$BuildFirst
)

$ErrorActionPreference = "Stop"

$scriptDir = Split-Path -Parent $MyInvocation.MyCommand.Path
$projectRoot = Split-Path -Parent $scriptDir
$peRoot = if (-not [string]::IsNullOrWhiteSpace($PmxEditorDir)) {
    $PmxEditorDir
} elseif (-not [string]::IsNullOrWhiteSpace($env:PMX_EDITOR_DIR)) {
    $env:PMX_EDITOR_DIR
} else {
    Split-Path -Parent $projectRoot
}
$peRoot = $peRoot.TrimEnd('\', '/')

$srcDll = Join-Path $projectRoot "bridge\bin\$Configuration\net48\PmxAgentBridge.dll"
$targetDir = Join-Path $peRoot "_plugin\User"
$targetDll = Join-Path $targetDir "PmxAgentBridge.dll"

if (-not (Test-Path $peRoot)) {
    Write-Error "PmxEditor directory not found at '$peRoot'. Pass -PmxEditorDir `"C:\path\to\PmxEditor`" or set `$env:PMX_EDITOR_DIR."
    exit 1
}

if ($BuildFirst) {
    & (Join-Path $scriptDir "build.ps1") -Configuration $Configuration -PmxEditorDir $peRoot -BridgeOnly
    if ($LASTEXITCODE -ne 0) {
        exit $LASTEXITCODE
    }
}

if (-not (Test-Path $srcDll)) {
    Write-Error "Compiled plugin not found at '$srcDll'. Run scripts\build.ps1 first or pass -BuildFirst."
    exit 1
}

$runningPe = Get-Process -Name "PmxEditor", "PmxEditor_x64" -ErrorAction SilentlyContinue
if ($runningPe) {
    Write-Warning "PmxEditor is currently running (PID(s): $(($runningPe.Id) -join ', ')). Windows may lock _plugin\User\PmxAgentBridge.dll until PmxEditor is closed."
}

if (-not (Test-Path $targetDir)) {
    New-Item -ItemType Directory -Path $targetDir -Force | Out-Null
}

try {
    Copy-Item -Path $srcDll -Destination $targetDll -Force
}
catch {
    Write-Error "Failed to copy '$srcDll' to '$targetDll'. Close PmxEditor if it is running and retry. Error: $($_.Exception.Message)"
    exit 1
}

$deployed = Get-Item $targetDll
Write-Host "Deployed PmxAgentBridge.dll -> $($deployed.FullName)" -ForegroundColor Green
Write-Host "  Size: $([Math]::Round($deployed.Length / 1KB, 1)) KB | Timestamp: $($deployed.LastWriteTime)" -ForegroundColor Gray
Write-Host "Launch PmxEditor.exe or PmxEditor_x64.exe to auto-start the bridge on http://127.0.0.1:19840/." -ForegroundColor Cyan
