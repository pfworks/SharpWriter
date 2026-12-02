# Signs one file with a code-signing certificate from the current user's store,
# using Windows' own Set-AuthenticodeSignature, so no Windows SDK is needed.
# Called by build-installer.ps1 for the executable, and by Inno Setup for the
# installer and the uninstaller it builds.
#
# Fails, with exit code 1, if the file does not end up carrying a signature
# from that certificate. An untrusted (self-signed) chain is not a failure:
# the signature is there, Windows simply does not vouch for who made it.

param(
    [Parameter(Mandatory)] [string]$File,
    [Parameter(Mandatory)] [string]$Thumbprint,
    [string]$TimestampServer = ''
)

$certificate = Get-Item "Cert:\CurrentUser\My\$Thumbprint" -ErrorAction SilentlyContinue
if ($certificate -eq $null) { Write-Error "No certificate $Thumbprint in Cert:\CurrentUser\My"; exit 1 }

$arguments = @{ FilePath = $File; Certificate = $certificate; HashAlgorithm = 'SHA256' }
if ($TimestampServer) { $arguments.TimestampServer = $TimestampServer }
Set-AuthenticodeSignature @arguments | Out-Null

$signature = Get-AuthenticodeSignature -FilePath $File
if ($signature.SignerCertificate.Thumbprint -ne $certificate.Thumbprint) {
    Write-Error "$File was not signed: $($signature.Status) $($signature.StatusMessage)"
    exit 1
}
"signed $(Split-Path $File -Leaf) ($($signature.Status))"
