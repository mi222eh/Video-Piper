<#
.SYNOPSIS
    Create and locally trust a self-signed Authenticode code-signing certificate (.pfx)
    for local Video Piper builds.

.DESCRIPTION
    Creates a 5-year RSA-2048 CodeSigning certificate (CN=Video Piper Local) in
    Cert:\CurrentUser\My, exports a password-protected .pfx to .local/dev-sign.pfx
    (gitignored), and imports the public certificate into Cert:\CurrentUser\Root
    and Cert:\CurrentUser\TrustedPublisher (per-user, no admin required).

    Binaries signed with this certificate run on THIS machine without Windows
    SmartScreen or publisher warnings. Note: other machines will still see
    SmartScreen unless they trust this certificate or you sign public releases
    with a commercial / Azure Trusted Signing / SignPath certificate.

.PARAMETER OutPath
    Output .pfx path (default: <repo>\.local\dev-sign.pfx).

.PARAMETER Password
    Password protecting the exported .pfx (default: videopiper-dev).

.PARAMETER Subject
    Certificate subject (default: CN=Video Piper Local).

.PARAMETER Years
    Validity period in years (default: 5).

.PARAMETER SkipTrust
    Export the .pfx only; do not install into CurrentUser\Root or CurrentUser\TrustedPublisher.
#>
param(
    [string]$OutPath = (Join-Path $PSScriptRoot "..\.local\dev-sign.pfx"),
    [string]$Password = "videopiper-dev",
    [string]$Subject = "CN=Video Piper Local",
    [int]$Years = 5,
    [switch]$SkipTrust
)

$ErrorActionPreference = "Stop"

$outDir = Split-Path -Parent $OutPath
if ($outDir) {
    New-Item -ItemType Directory -Path $outDir -Force | Out-Null
}
$resolvedOut = [System.IO.Path]::GetFullPath($OutPath)

Write-Host "Creating self-signed CodeSigning certificate ($Subject, ${Years}y)..."
$cert = New-SelfSignedCertificate `
    -Type CodeSigningCert `
    -Subject $Subject `
    -KeyAlgorithm RSA `
    -KeyLength 2048 `
    -HashAlgorithm SHA256 `
    -CertStoreLocation "Cert:\CurrentUser\My" `
    -NotAfter (Get-Date).AddYears($Years) `
    -FriendlyName "Video Piper Local Code Signing"

$secPwd = ConvertTo-SecureString -String $Password -Force -AsPlainText
Export-PfxCertificate -Cert $cert -FilePath $resolvedOut -Password $secPwd -Force | Out-Null
Write-Host "[OK] Exported PFX: $resolvedOut (Thumbprint: $($cert.Thumbprint))"

if (-not $SkipTrust) {
    $tmpCer = Join-Path ([System.IO.Path]::GetTempPath()) ("vp-dev-cert-{0}.cer" -f [Guid]::NewGuid().ToString("N"))
    try {
        Export-Certificate -Cert $cert -FilePath $tmpCer -Force | Out-Null
        Import-Certificate -FilePath $tmpCer -CertStoreLocation "Cert:\CurrentUser\Root" | Out-Null
        Import-Certificate -FilePath $tmpCer -CertStoreLocation "Cert:\CurrentUser\TrustedPublisher" | Out-Null
        Write-Host "[OK] Installed public cert into Cert:\CurrentUser\Root and Cert:\CurrentUser\TrustedPublisher"
    }
    finally {
        Remove-Item -Path $tmpCer -Force -ErrorAction SilentlyContinue
    }
}

Write-Host ""
Write-Host "Set these environment variables before running the installer builder:"
Write-Host "  `$env:VPP_SIGN_PFX = `"$resolvedOut`""
Write-Host "  `$env:VPP_SIGN_PFX_PASSWORD = `"$Password`""
Write-Host "  vpp installer"
Write-Host "  # or: uv run --no-project installer/build_installer.py"
