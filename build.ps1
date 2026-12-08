# Builds Sound Note and its installer, and signs both if a signing certificate is present.
# Needs: .NET 10 SDK and Inno Setup 6 (winget install Microsoft.DotNet.SDK.10 JRSoftware.InnoSetup)
# Optional signing: run tools\new-signing-cert.ps1 once to create the certificate.
param([switch]$NoSign)
$ErrorActionPreference = "Stop"
$root = $PSScriptRoot
$publisher = "Jurgen Leitner"

& "$root\tools\make-icon.ps1"

dotnet publish "$root\src\SoundNote\SoundNote.csproj" -c Release -r win-x64 --self-contained true `
    -p:PublishSingleFile=true -p:EnableCompressionInSingleFile=true `
    -p:IncludeNativeLibrariesForSelfExtract=true -p:DebugType=none -o "$root\publish"
if ($LASTEXITCODE -ne 0) { throw "dotnet publish failed" }

$sign = -not $NoSign -and (Get-ChildItem Cert:\CurrentUser\My -CodeSigningCert |
    Where-Object { $_.Subject -eq "CN=$publisher" -and $_.NotAfter -gt (Get-Date) -and $_.HasPrivateKey })
if ($sign) { & "$root\tools\sign.ps1" -File "$root\publish\SoundNote.exe" }
else { Write-Warning "No signing certificate found: building unsigned." }

$iscc = @("$env:LOCALAPPDATA\Programs\Inno Setup 6\ISCC.exe",
          "${env:ProgramFiles(x86)}\Inno Setup 6\ISCC.exe",
          "$env:ProgramFiles\Inno Setup 6\ISCC.exe") | Where-Object { Test-Path $_ } | Select-Object -First 1
if (-not $iscc) { throw "Inno Setup 6 not found" }

$isccArgs = @("$root\installer\SoundNote.iss")
if ($sign) {
    # Inno Setup calls this for the installer and uninstaller; $f is the file to sign.
    $isccArgs = @("/DSIGN", "/Sps=powershell.exe -NoProfile -ExecutionPolicy Bypass -File `$q$root\tools\sign.ps1`$q -File `$f") + $isccArgs
}
& $iscc @isccArgs
if ($LASTEXITCODE -ne 0) { throw "Inno Setup failed" }
Write-Host "Installer: $root\dist"
