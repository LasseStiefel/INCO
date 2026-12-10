param([switch]$Browser, [string]$Workspace)
$ErrorActionPreference = 'Stop'
$previousWorkspace = $env:SIMBRIDGE_WORKSPACE
Push-Location $PSScriptRoot
try {
    if ($Workspace) { $env:SIMBRIDGE_WORKSPACE = [System.IO.Path]::GetFullPath($Workspace) }
    $dotnetCandidates = @()
    if ($env:DOTNET_ROOT) { $dotnetCandidates += Join-Path $env:DOTNET_ROOT 'dotnet.exe' }
    $pathDotnet = Get-Command dotnet -CommandType Application -ErrorAction SilentlyContinue
    if ($pathDotnet) { $dotnetCandidates += $pathDotnet.Source }
    if ($env:LOCALAPPDATA) { $dotnetCandidates += Join-Path $env:LOCALAPPDATA 'Microsoft\dotnet\dotnet.exe' }

    $dotnetPath = $null
    foreach ($candidate in ($dotnetCandidates | Select-Object -Unique)) {
        if (-not (Test-Path -LiteralPath $candidate)) { continue }
        $sdkList = & $candidate --list-sdks 2>$null
        $hasCompatibleSdk = @($sdkList | Where-Object {
            $_ -match '^\s*(\d+)\.' -and [int]$Matches[1] -ge 10
        }).Count -gt 0
        if ($LASTEXITCODE -eq 0 -and $hasCompatibleSdk) {
            $dotnetPath = $candidate
            break
        }
    }
    if (-not $dotnetPath) {
        throw 'A .NET 10 SDK or newer is required. Install the .NET SDK and reopen PowerShell. Checked dotnet on PATH, DOTNET_ROOT, and the per-user .NET installation.'
    }

    $frontendLockHash = (Get-FileHash -LiteralPath 'frontend/package-lock.json').Hash
    $frontendInstallStamp = 'frontend/node_modules/.simbridge-lock-hash'
    $installedLockHash = if (Test-Path -LiteralPath $frontendInstallStamp) {
        Get-Content -LiteralPath $frontendInstallStamp -Raw
    }
    if ($installedLockHash -ne $frontendLockHash -or
        -not (Test-Path -LiteralPath 'frontend/node_modules/monaco-editor') -or
        -not (Test-Path -LiteralPath 'frontend/node_modules/@tailwindcss/vite') -or
        -not (Test-Path -LiteralPath 'frontend/node_modules/@hugeicons/react') -or
        -not (Test-Path -LiteralPath 'frontend/node_modules/@hugeicons/core-free-icons')) {
        npm.cmd --prefix frontend ci
        if ($LASTEXITCODE -ne 0) { throw 'Frontend dependency installation failed.' }
        Set-Content -LiteralPath $frontendInstallStamp -Value $frontendLockHash -NoNewline
    }
    npm.cmd --prefix frontend run build
    if ($LASTEXITCODE -ne 0) { throw 'Frontend build failed.' }
    if ($Browser) { & $dotnetPath run --project src/SimBridge.Api }
    else { & $dotnetPath run --project src/SimBridge.Desktop }
    if ($LASTEXITCODE -ne 0) { throw 'Workspace launch failed.' }
}
finally { $env:SIMBRIDGE_WORKSPACE = $previousWorkspace; Pop-Location }
