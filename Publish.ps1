param([string]$OutputPath = '.\publish', [switch]$SelfContained, [string]$Version)
$ErrorActionPreference = 'Stop'
$resolvedOutputPath = [System.IO.Path]::GetFullPath($OutputPath)
$selfContainedArgument = 'false'
if ($SelfContained) { $selfContainedArgument = 'true' }
Push-Location $PSScriptRoot
try {
    npm.cmd --prefix frontend ci
    if ($LASTEXITCODE -ne 0) { throw 'Frontend dependency installation failed.' }

    npm.cmd --prefix frontend run build
    if ($LASTEXITCODE -ne 0) { throw 'Frontend build failed.' }

    $publishArguments = @('publish', 'src/IncoConnector.Desktop', '--configuration', 'Release',
        '--runtime', 'win-x64', '--self-contained', $selfContainedArgument, '--output', $resolvedOutputPath)
    if ($Version) { $publishArguments += "-p:Version=$Version" }
    dotnet @publishArguments
    if ($LASTEXITCODE -ne 0) { throw 'Desktop publish failed.' }
    Copy-Item -LiteralPath 'LICENSE', 'THIRD-PARTY-NOTICES.md' -Destination $resolvedOutputPath -Force

    $noticePattern = '^(license|licence|notice|copyright|third[- ]?party[- ]?notices?)([._-].*|$)'
    $nodeModules = (Resolve-Path -LiteralPath 'frontend/node_modules').Path
    Get-ChildItem -LiteralPath $nodeModules -Recurse -File | Where-Object { $_.Name -match $noticePattern } | ForEach-Object {
        $relative = $_.FullName.Substring($nodeModules.Length + 1)
        $destination = Join-Path (Join-Path $resolvedOutputPath 'licenses/npm') $relative
        New-Item -ItemType Directory -Force -Path (Split-Path -Parent $destination) | Out-Null
        Copy-Item -LiteralPath $_.FullName -Destination $destination -Force
    }

    $assets = Get-Content -Raw -LiteralPath 'src/IncoConnector.Desktop/obj/project.assets.json' | ConvertFrom-Json
    $packageRoots = $assets.packageFolders.PSObject.Properties.Name
    foreach ($package in $assets.libraries.PSObject.Properties.Value) {
        if ($package.type -ne 'package') { continue }
        foreach ($notice in $package.files) {
            if ((Split-Path -Leaf $notice) -notmatch $noticePattern) { continue }
            foreach ($packageRoot in $packageRoots) {
                $source = Join-Path (Join-Path $packageRoot $package.path) $notice
                if (-not (Test-Path -LiteralPath $source -PathType Leaf)) { continue }
                $destination = Join-Path (Join-Path $resolvedOutputPath 'licenses/nuget') (Join-Path $package.path $notice)
                New-Item -ItemType Directory -Force -Path (Split-Path -Parent $destination) | Out-Null
                Copy-Item -LiteralPath $source -Destination $destination -Force
                break
            }
        }
    }
}
finally { Pop-Location }
