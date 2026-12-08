# Creates a self-signed code-signing certificate in your personal Windows certificate store
# (Cert:\CurrentUser\My). The private key stays in that store on this PC and is never
# written to the project folder. Run once; build.ps1 then finds and reuses it.
#
# Note: a self-signed certificate is not trusted by other PCs. It shows your publisher
# name in file properties and proves later releases were signed with the same key,
# but Windows SmartScreen will still warn users. Only a paid certificate removes that.
param(
    [string]$Publisher = "Jurgen Leitner",
    [int]$Years = 10
)

$existing = Get-ChildItem Cert:\CurrentUser\My -CodeSigningCert |
    Where-Object { $_.Subject -eq "CN=$Publisher" -and $_.NotAfter -gt (Get-Date) }
if ($existing) {
    Write-Host "A signing certificate for '$Publisher' already exists: $($existing[0].Thumbprint)"
    return
}

$cert = New-SelfSignedCertificate -Type CodeSigningCert `
    -Subject "CN=$Publisher" -FriendlyName "$Publisher code signing" `
    -KeyAlgorithm RSA -KeyLength 3072 -HashAlgorithm SHA256 `
    -KeyExportPolicy Exportable `
    -CertStoreLocation Cert:\CurrentUser\My `
    -NotAfter (Get-Date).AddYears($Years)

Write-Host "Created code-signing certificate for '$Publisher'"
Write-Host "Thumbprint: $($cert.Thumbprint)  Valid until: $($cert.NotAfter.ToString('yyyy-MM-dd'))"
Write-Host "Back it up (with a password you choose) via certmgr.msc > Personal > Certificates > Export, keep the .pfx out of the repo."
