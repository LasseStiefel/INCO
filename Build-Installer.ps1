[CmdletBinding()]
param(
    [Parameter(Mandatory)]
    [ValidatePattern('^(0|[1-9]\d{0,4})\.(0|[1-9]\d{0,4})\.(0|[1-9]\d{0,4})$')]
    [string]$Version,
    [string]$OutputPath = '.\publish\installer',
    [string]$CompilerPath,
    [string]$SignToolPath,
    [ValidatePattern('^[0-9A-Fa-f]{40}$')]
    [string]$CertificateThumbprint,
    [uri]$TimestampUrl = 'http://timestamp.digicert.com',
    [string]$WebViewBootstrapper,
    [switch]$Unsigned
)

$ErrorActionPreference = 'Stop'
if ($Version.Split('.') | Where-Object { [int]$_ -gt 65535 }) {
    throw 'Each version field must be at most 65535.'
}
if ($Unsigned -and $CertificateThumbprint) { throw 'Choose a signed release or an unsigned test build.' }
if (-not $Unsigned -and -not $CertificateThumbprint) {
    throw 'A signed release requires -CertificateThumbprint. For a local smoke test, use -Unsigned.'
}

function Find-Executable([string]$ExplicitPath, [string]$Name, [string[]]$Candidates) {
    if ($ExplicitPath) { return (Get-Item -LiteralPath $ExplicitPath).FullName }
    $command = Get-Command $Name -CommandType Application -ErrorAction SilentlyContinue | Select-Object -First 1
    if ($command) { return $command.Source }
    foreach ($candidate in $Candidates) {
        if (Test-Path -LiteralPath $candidate -PathType Leaf) { return $candidate }
    }
    throw "Could not find $Name. Supply its path explicitly."
}

function Confirm-Signature([string]$File, [string]$Thumbprint) {
    $signature = Get-AuthenticodeSignature -LiteralPath $File
    if ($signature.Status -ne 'Valid' -or
        $signature.SignerCertificate.Thumbprint -ne $Thumbprint -or -not $signature.TimeStamperCertificate) {
        throw "The signed file did not pass Authenticode verification with a timestamp: $File"
    }
}

$programFiles32 = [Environment]::GetEnvironmentVariable('ProgramFiles(x86)')
$innoLocations = @(
    (Join-Path $env:LOCALAPPDATA 'Programs\Inno Setup 6\ISCC.exe'),
    (Join-Path $env:LOCALAPPDATA 'Programs\Inno Setup 7\ISCC.exe'),
    (Join-Path $programFiles32 'Inno Setup 6\ISCC.exe'),
    (Join-Path $env:ProgramFiles 'Inno Setup 7\ISCC.exe')
)
$compiler = Find-Executable $CompilerPath 'ISCC.exe' $innoLocations
if (-not $Unsigned) {
    if (-not $TimestampUrl.IsAbsoluteUri -or $TimestampUrl.Scheme -notin @('http', 'https')) {
        throw 'Supply an absolute HTTP or HTTPS timestamp URL.'
    }
    $certificate = Get-Item -LiteralPath "Cert:\CurrentUser\My\$CertificateThumbprint"
    if (-not $certificate.HasPrivateKey) { throw 'The signing certificate has no available private key.' }
    $sdk = Join-Path $programFiles32 'Windows Kits\10\bin'
    $sdkTools = @(Get-ChildItem -LiteralPath $sdk -Directory -ErrorAction SilentlyContinue |
        Sort-Object Name -Descending | ForEach-Object { Join-Path $_.FullName 'x64\signtool.exe' })
    $signTool = Find-Executable $SignToolPath 'signtool.exe' $sdkTools
}

$output = [System.IO.Path]::GetFullPath($OutputPath)
$stageRoot = [System.IO.Path]::GetFullPath([System.IO.Path]::GetTempPath())
$stage = Join-Path $stageRoot ('simbridge-installer-build-' + [guid]::NewGuid().ToString('N'))
$publish = Join-Path $stage 'app'
$compileOutput = Join-Path $stage 'installer'
New-Item -ItemType Directory -Path $stage, $compileOutput | Out-Null
try {
    $bootstrapper = Join-Path $stage 'MicrosoftEdgeWebview2Setup.exe'
    if ($WebViewBootstrapper) {
        Copy-Item -LiteralPath $WebViewBootstrapper -Destination $bootstrapper
    } else {
        Invoke-WebRequest -UseBasicParsing -Uri 'https://go.microsoft.com/fwlink/p/?LinkId=2124703' -OutFile $bootstrapper
    }
    $bootstrapSignature = Get-AuthenticodeSignature -LiteralPath $bootstrapper
    if ($bootstrapSignature.Status -ne 'Valid' -or
        $bootstrapSignature.SignerCertificate.Subject -notmatch '(?:^|,\s*)O=Microsoft Corporation(?:,|$)') {
        throw 'The WebView2 bootstrapper does not have a valid Microsoft Authenticode signature.'
    }

    & (Join-Path $PSScriptRoot 'Publish.ps1') -OutputPath $publish -SelfContained -Version $Version
    $app = Join-Path $publish 'SimBridge.Desktop.exe'
    if (-not (Test-Path -LiteralPath $app -PathType Leaf)) { throw 'The desktop executable was not published.' }

    $installerNotices = Join-Path $publish 'licenses\installer'
    New-Item -ItemType Directory -Path $installerNotices | Out-Null
    $compilerLicense = Join-Path (Split-Path -Parent $compiler) 'license.txt'
    Copy-Item -LiteralPath $compilerLicense -Destination (Join-Path $installerNotices 'Inno-Setup-LICENSE.txt')
    Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'installer\WebView2-Bootstrapper.txt') -Destination $installerNotices

    $name = "SimBridge-$Version-win-x64-setup"
    if ($Unsigned) { $name += '-unsigned' }
    $compilerArguments = @("/DAppVersion=$Version", "/DPublishDir=$publish", "/DBootstrapper=$bootstrapper",
        "/O$compileOutput", "/F$name", '/Qp')
    if (-not $Unsigned) {
        & $signTool sign /fd SHA256 /sha1 $CertificateThumbprint /tr $TimestampUrl.AbsoluteUri /td SHA256 $app
        if ($LASTEXITCODE -ne 0) { throw 'Signing the desktop executable failed.' }
        Confirm-Signature $app $CertificateThumbprint

        $signCommand = '$q{0}$q sign /fd SHA256 /sha1 {1} /tr $q{2}$q /td SHA256 $f' -f
            $signTool, $CertificateThumbprint, $TimestampUrl.AbsoluteUri
        $compilerArguments += @('/DSignRelease', "/DSignedUninstallerDir=$stage", "/Srelease=$signCommand")
    }
    & $compiler @compilerArguments (Join-Path $PSScriptRoot 'installer\SimBridge.iss')
    if ($LASTEXITCODE -ne 0) { throw 'Installer compilation failed.' }
    $artifact = Join-Path $compileOutput "$name.exe"
    if (-not $Unsigned) { Confirm-Signature $artifact $CertificateThumbprint }
    New-Item -ItemType Directory -Force -Path $output | Out-Null
    $destination = Join-Path $output "$name.exe"
    Move-Item -LiteralPath $artifact -Destination $destination -Force
    Get-Item -LiteralPath $destination
} finally {
    $resolvedStage = [System.IO.Path]::GetFullPath($stage)
    if ((Split-Path $resolvedStage -Parent) -eq $stageRoot.TrimEnd([System.IO.Path]::DirectorySeparatorChar) -and
        (Split-Path $resolvedStage -Leaf) -like 'simbridge-installer-build-*' -and
        (Test-Path -LiteralPath $resolvedStage -PathType Container)) {
        Remove-Item -LiteralPath $resolvedStage -Recurse -Force
    }
}
