# Builds the #Writer installer:
#   1. publishes the app framework-dependent for win-x64;
#   2. signs SharpWriter.exe and SharpWriter.dll, when given a certificate;
#   3. compiles installer\SharpWriter.iss with Inno Setup, which signs the
#      installer and its uninstaller with the same certificate.
#
#   powershell -File installer\build-installer.ps1 [-CertThumbprint <thumbprint>] [-TimestampServer <url>]
#
# Without -CertThumbprint everything is built unsigned. The output is
# publish\installer\SharpWriter-<version>-setup.exe.

param(
    [string]$CertThumbprint = '',
    [string]$TimestampServer = '',
    [string]$Configuration = 'Release'
)

$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
$output = Join-Path $root 'publish\installer'
$app = Join-Path $output 'app'
$sign = Join-Path $PSScriptRoot 'sign.ps1'

$iscc = @(
    (Get-Command ISCC.exe -ErrorAction SilentlyContinue).Source,
    "$env:LOCALAPPDATA\Programs\Inno Setup 6\ISCC.exe",
    "${env:ProgramFiles(x86)}\Inno Setup 6\ISCC.exe",
    "$env:ProgramFiles\Inno Setup 6\ISCC.exe"
) | Where-Object { $_ -and (Test-Path $_) } | Select-Object -First 1
if (-not $iscc) { throw 'Inno Setup 6 is not installed: winget install JRSoftware.InnoSetup' }

if (Test-Path $output) { Remove-Item -Recurse -Force $output }

Write-Host '== publishing'
# ReadyToRun: the app and its libraries compiled ahead, so the first window and
# the first document's layout don't wait for the JIT (about 950 ms to 300 ms for
# a 385-page document's first layout; Phase 34).
& dotnet publish (Join-Path $root 'SharpWriter\SharpWriter.csproj') -c $Configuration -r win-x64 --self-contained false -p:PublishReadyToRun=true -o $app --nologo -v quiet
if ($LASTEXITCODE -ne 0) { throw 'dotnet publish failed' }

$isccArguments = @("/DPublishDir=$app", "/DOutputDir=$output", '/Q')
if ($CertThumbprint) {
    Write-Host '== signing the application'
    foreach ($file in 'SharpWriter.exe', 'SharpWriter.dll') {
        # An empty argument would not survive the trip to another process.
        $signArguments = @('-File', (Join-Path $app $file), '-Thumbprint', $CertThumbprint)
        if ($TimestampServer) { $signArguments += '-TimestampServer', $TimestampServer }
        & powershell -NoProfile -ExecutionPolicy Bypass -File $sign @signArguments
        if ($LASTEXITCODE -ne 0) { throw "signing $file failed" }
    }

    # Inno Setup runs this for the installer and the uninstaller; $f is the file.
    $tool = "powershell.exe -NoProfile -ExecutionPolicy Bypass -File `$q$sign`$q -Thumbprint $CertThumbprint -File `$f"
    if ($TimestampServer) { $tool += " -TimestampServer $TimestampServer" }
    $isccArguments += '/DSignTool', "/Sswsign=$tool"
}

Write-Host '== compiling the installer'
& $iscc @isccArguments (Join-Path $PSScriptRoot 'SharpWriter.iss')
if ($LASTEXITCODE -ne 0) { throw 'Inno Setup failed' }

$setup = Get-ChildItem $output -Filter 'SharpWriter-*-setup.exe' | Select-Object -First 1
Write-Host "== built $($setup.FullName) ($([Math]::Round($setup.Length / 1MB, 1)) MB)"
