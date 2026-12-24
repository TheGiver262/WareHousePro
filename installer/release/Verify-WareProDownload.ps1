#Requires -Version 7
# Read-only verification of three official WarePro release assets. Never executes the installer.
[CmdletBinding()]
param([Parameter(Mandatory)][string]$DownloadDirectory)
Set-StrictMode -Version Latest
$ErrorActionPreference='Stop'
. "$PSScriptRoot/ManifestSigning.ps1"
$source=Split-Path -Parent (Split-Path -Parent $PSScriptRoot)
$dir=(Resolve-Path -LiteralPath $DownloadDirectory).Path
$installer=Join-Path $dir 'WarePro-Setup.exe'
$manifest=Join-Path $dir 'warepro-update.json'
$signature=Join-Path $dir 'warepro-update.json.sig'
foreach($p in @($installer,$manifest,$signature)){
    if(!(Test-Path -LiteralPath $p -PathType Leaf)){throw 'Missing a required official release asset.'}
}
$version=[version](Get-Item -LiteralPath $installer).VersionInfo.ProductVersion
if($version.Build -lt 0 -or $version.Revision -gt 0){throw 'Invalid installer PE version.'}
$hash=(Get-FileHash -LiteralPath $installer -Algorithm SHA256).Hash.ToLowerInvariant()
$bytes=(Get-Item -LiteralPath $installer).Length
$verified=Assert-WareProManifestArtifact $source $manifest $signature $version.ToString(3) $hash $bytes
$windowsStatus=(Get-AuthenticodeSignature -LiteralPath $installer).Status
if($windowsStatus -notin @('NotSigned','Valid')){throw 'Installer has an invalid Windows Authenticode signature.'}
[pscustomobject]@{projectManifest='Verified';version=$verified.version;sha256=$hash;bytes=$bytes;windowsAuthenticode=$windowsStatus.ToString()}
if($windowsStatus -eq 'NotSigned'){Write-Warning 'This verifies the project signature, not Windows publisher trust. Windows can warn about an unsigned installer. Never bypass a security warning unless you independently trust the source and administrator approval is appropriate.'}
