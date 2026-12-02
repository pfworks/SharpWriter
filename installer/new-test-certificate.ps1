# Creates a self-signed code-signing certificate in the current user's own
# certificate store (Cert:\CurrentUser\My) and prints its thumbprint, to pass
# to build-installer.ps1 -CertThumbprint.
#
# Self-signed means the signing step works end to end, but Windows does not
# trust it: SmartScreen still warns and a signature check reports the chain as
# untrusted. A real certificate replaces it by thumbprint, with no other change.
#
# The private key stays in the store; nothing is written to the repository.
#
#   powershell -File installer\new-test-certificate.ps1

$certificate = New-SelfSignedCertificate `
    -Type CodeSigningCert `
    -Subject 'CN=SharpWriter Test Signing (self-signed)' `
    -FriendlyName 'SharpWriter test code signing' `
    -CertStoreLocation 'Cert:\CurrentUser\My' `
    -KeyAlgorithm RSA -KeyLength 3072 -HashAlgorithm SHA256 `
    -NotAfter (Get-Date).AddYears(3)

"Created '$($certificate.Subject)', valid to $($certificate.NotAfter.ToString('yyyy-MM-dd'))"
"Thumbprint: $($certificate.Thumbprint)"
