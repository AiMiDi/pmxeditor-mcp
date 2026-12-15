param(
    [ValidateSet("Debug", "Release")]
    [string]$Configuration = "Release",
    [string]$PmxEditorDir = "",
    [switch]$BridgeOnly,
    [switch]$McpOnly
)

$ErrorActionPreference = "Stop"

$scriptDir = Split-Path -Parent $MyInvocation.MyCommand.Path
$projectRoot = Split-Path -Parent $scriptDir
$bridgeProj = Join-Path $projectRoot "bridge\PmxAgentBridge.csproj"
$bridgeOutDir = Join-Path $projectRoot "bridge\bin\$Configuration\net48"
$bridgeDll = Join-Path $bridgeOutDir "PmxAgentBridge.dll"
$mcpDir = Join-Path $projectRoot "mcp-cli"

$resolvedPeDir = if (-not [string]::IsNullOrWhiteSpace($PmxEditorDir)) {
    $PmxEditorDir
} elseif (-not [string]::IsNullOrWhiteSpace($env:PMX_EDITOR_DIR)) {
    $env:PMX_EDITOR_DIR
} else {
    Split-Path -Parent $projectRoot
}
$resolvedPeDir = $resolvedPeDir.TrimEnd('\', '/')

if (-not $McpOnly) {
    $pePluginDll = Join-Path $resolvedPeDir "Lib\PEPlugin\PEPlugin.dll"
    if (-not (Test-Path $pePluginDll)) {
        Write-Error "PEPlugin.dll not found at '$pePluginDll'. Pass -PmxEditorDir `"C:\path\to\PmxEditor`" or set `$env:PMX_EDITOR_DIR."
        exit 1
    }

    Write-Host "=== Building PmxAgentBridge ($Configuration, net48/AnyCPU) ===" -ForegroundColor Cyan
    Write-Host "  PmxEditorDir: $resolvedPeDir" -ForegroundColor Gray
    & dotnet build $bridgeProj -c $Configuration --nologo "-p:PmxEditorDir=$resolvedPeDir"
    if ($LASTEXITCODE -ne 0) {
        Write-Error "dotnet build failed with exit code $LASTEXITCODE"
        exit $LASTEXITCODE
    }

    if (-not (Test-Path $bridgeDll)) {
        Write-Error "Expected output DLL not found: $bridgeDll"
        exit 1
    }

    $dlls = Get-ChildItem -Path $bridgeOutDir -Filter "*.dll"
    $info = Get-Item $bridgeDll
    Write-Host "Built: $($info.FullName) ($([Math]::Round($info.Length / 1KB, 1)) KB)" -ForegroundColor Green
    if ($dlls.Count -gt 1) {
        Write-Warning "Multiple DLLs found in output directory: $($dlls.Name -join ', '). Only PmxAgentBridge.dll should be deployed."
    }
}

if (-not $BridgeOnly) {
    if (Test-Path (Join-Path $mcpDir "package.json")) {
        Write-Host "=== Building mcp-cli (TypeScript / Node.js) ===" -ForegroundColor Cyan
        Push-Location $mcpDir
        try {
            if (-not (Test-Path (Join-Path $mcpDir "node_modules"))) {
                Write-Host "Installing npm dependencies..." -ForegroundColor Yellow
                & npm install --no-audit --no-fund
                if ($LASTEXITCODE -ne 0) {
                    Write-Error "npm install failed with exit code $LASTEXITCODE"
                    exit $LASTEXITCODE
                }
            }
            & npm run build
            if ($LASTEXITCODE -ne 0) {
                Write-Error "npm run build failed with exit code $LASTEXITCODE"
                exit $LASTEXITCODE
            }
            Write-Host "Built mcp-cli successfully." -ForegroundColor Green
        }
        finally {
            Pop-Location
        }
    }
    else {
        Write-Warning "mcp-cli\package.json not found yet; skipping TypeScript build."
    }
}

Write-Host "=== Build complete ===" -ForegroundColor Green
