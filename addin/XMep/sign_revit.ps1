param(
    [Parameter(Mandatory)][string]$Directory,
    [Parameter(Mandatory)][ValidatePattern('^[A-Fa-f0-9]{40}$')][string]$Thumbprint
)
$ErrorActionPreference = 'Stop'
Import-Module "$PSHOME\Modules\Microsoft.PowerShell.Security\Microsoft.PowerShell.Security.psd1"
$cert = Get-Item -LiteralPath "Cert:\CurrentUser\My\$Thumbprint"
if (!$cert.HasPrivateKey -or !$cert.Verify() -or !(Test-Path -LiteralPath "Cert:\CurrentUser\TrustedPublisher\$Thumbprint")) {throw 'Missing or untrusted signing identity'}
if ($cert.EnhancedKeyUsageList.ObjectId -notcontains '1.3.6.1.5.5.7.3.3') {throw 'Missing code signing EKU'}
$names = 'XMEP.Pro.Single.dll','XMEP.Issue.R79.2024.dll','XMEP.Pro.Main.dll','XMEP.Pro.Core.dll','XMEP.Pro.Route.dll','XMEP.Pro.Dim.dll','XMEP.Pro.Level.dll'
foreach ($name in $names) {
    $path = Join-Path $Directory $name
    if ((Get-AuthenticodeSignature -LiteralPath $path).Status -ne 'NotSigned') {throw "Unexpected signature $name"}
    if ([Reflection.AssemblyName]::GetAssemblyName($path).Name -ne [IO.Path]::GetFileNameWithoutExtension($name)) {throw "Unexpected assembly $name"}
}
foreach ($name in $names) {
    $path = Join-Path $Directory $name
    $null = Set-AuthenticodeSignature -LiteralPath $path -Certificate $cert -HashAlgorithm SHA256 -IncludeChain Signer
    $result = Get-AuthenticodeSignature -LiteralPath $path
    if ($result.Status -ne 'Valid' -or $result.SignerCertificate.Thumbprint -ne $Thumbprint) { throw "Failed $name - $($result.Status)" }
    Write-Output "$name Valid"
}
