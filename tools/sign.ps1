# Signs a file with the "Jurgen Leitner" code-signing certificate from Cert:\CurrentUser\My.
# Used by build.ps1 for SoundNote.exe and by Inno Setup for the installer and uninstaller.
param(
    [Parameter(Mandatory)][string]$File,
    [string]$Publisher = "Jurgen Leitner",
    [string]$TimestampServer = "http://timestamp.digicert.com"
)
$ErrorActionPreference = "Stop"

$cert = Get-ChildItem Cert:\CurrentUser\My -CodeSigningCert |
    Where-Object { $_.Subject -eq "CN=$Publisher" -and $_.NotAfter -gt (Get-Date) -and $_.HasPrivateKey } |
    Sort-Object NotAfter -Descending | Select-Object -First 1
if (-not $cert) { throw "No code-signing certificate for '$Publisher'. Run tools\new-signing-cert.ps1 first." }

# The timestamp keeps the signature valid after the certificate expires. If the timestamp
# server can't be reached, sign without it rather than failing the build.
$sig = $null
try {
    $sig = Set-AuthenticodeSignature -FilePath $File -Certificate $cert -HashAlgorithm SHA256 -TimestampServer $TimestampServer
} catch { }
if (-not $sig -or -not $sig.SignerCertificate) {
    $sig = Set-AuthenticodeSignature -FilePath $File -Certificate $cert -HashAlgorithm SHA256
}
if (-not $sig.SignerCertificate) { throw "Signing failed for $File : $($sig.StatusMessage)" }

# A self-signed certificate is not in Windows' trusted roots, so the status is "UnknownError"
# (untrusted root). The signature itself is still applied.
Write-Host "Signed $([IO.Path]::GetFileName($File)) as $($sig.SignerCertificate.Subject) ($($sig.Status))"
