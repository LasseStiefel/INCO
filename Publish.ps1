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

    $publishArguments = @('publish', 'src/SimBridge.Desktop', '--configuration', 'Release',
        '--runtime', 'win-x64', '--self-contained', $selfContainedArgument, '--output', $resolvedOutputPath)
    if ($Version) { $publishArguments += "-p:Version=$Version" }
    dotnet @publishArguments
    if ($LASTEXITCODE -ne 0) { throw 'Desktop publish failed.' }

    node installer/copy-dotnet-notices.mjs $resolvedOutputPath src/SimBridge.Desktop/obj/project.assets.json
    if ($LASTEXITCODE -ne 0) { throw 'Could not collect the licenses for the published .NET dependencies.' }
}
finally { Pop-Location }
