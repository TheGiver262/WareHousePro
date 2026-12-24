#Requires -Version 7
# Update authenticity is separate from Windows Authenticode. This script never creates,
# exports, logs or serializes a private key. Production signing opens the existing CNG key only.
Set-StrictMode -Version Latest
$script:WareProApprovedSpkiDerSha256='4ac308185dd4055f5b612432fd261df29b5cfeb13c6201e52f800007f1f7b105'
$script:WareProReleaseKeyName='WarePro.ReleaseSigning.2026.P256'
$script:WareProReleaseKeyProvider='Microsoft Software Key Storage Provider'
$script:WareProReleasePublicKeyResource='WarePro.Updates.ReleasePublicKey.spki.base64'

function Get-WareProManifestCrypto {
    if(!('WareProReleaseManifestCrypto' -as [type])){
        Add-Type -TypeDefinition @"
using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using System.Security.Cryptography;
public static class WareProReleaseManifestCrypto {
    public static byte[] Resource(string path, string name) {
        using(var stream=File.OpenRead(path))
        using(var pe=new PEReader(stream)) {
            var md=pe.GetMetadataReader();
            byte[] found=null;
            foreach(var h in md.ManifestResources) {
                var r=md.GetManifestResource(h);
                if(md.GetString(r.Name)!=name) continue;
                if(found!=null || !r.Implementation.IsNil) throw new InvalidDataException("Duplicate or external public key resource.");
                var block=pe.GetSectionData(pe.PEHeaders.CorHeader.ResourcesDirectory.RelativeVirtualAddress);
                var reader=block.GetReader((int)r.Offset,block.Length-(int)r.Offset);
                int length=reader.ReadInt32();
                if(length<1 || length>1024) throw new InvalidDataException("Unexpected key resource length.");
                found=reader.ReadBytes(length);
            }
            return found ?? throw new InvalidDataException("Embedded release public key not found.");
        }
    }
    public static byte[] Spki(byte[] fileBytes) {
        var raw=new UTF8Encoding(false,true).GetString(fileBytes);
        if(raw.EndsWith("\r\n",StringComparison.Ordinal)) raw=raw.Substring(0,raw.Length-2);
        else if(raw.EndsWith("\n",StringComparison.Ordinal)) raw=raw.Substring(0,raw.Length-1);
        byte[] bytes=Convert.FromBase64String(raw);
        if(Convert.ToBase64String(bytes)!=raw) throw new InvalidDataException("Noncanonical SPKI encoding.");
        using(var ec=ECDsa.Create()) {
            ec.ImportSubjectPublicKeyInfo(bytes,out int read);
            if(read!=bytes.Length || ec.KeySize!=256 || ec.ExportParameters(false).Curve.Oid.Value!="1.2.840.10045.3.1.7")
                throw new InvalidDataException("Expected exactly one P-256 SubjectPublicKeyInfo.");
            if(!ec.ExportSubjectPublicKeyInfo().SequenceEqual(bytes))
                throw new InvalidDataException("Noncanonical P-256 SPKI.");
        }
        return bytes;
    }
    static void AssertApproved(CngKey k, ECDsaCng ec, byte[] pinnedSpki) {
        if(k.IsMachineKey || k.ExportPolicy!=CngExportPolicies.None)
            throw new InvalidDataException("Expected nonexportable user CNG signing key.");
        if(ec.KeySize!=256 || !ec.ExportSubjectPublicKeyInfo().SequenceEqual(pinnedSpki))
            throw new InvalidDataException("Local CNG public key is not the pinned release key.");
    }
    public static void CheckKey(byte[] pinnedSpki,string name,string provider) {
        using(var k=CngKey.Open(name,new CngProvider(provider)))
        using(var ec=new ECDsaCng(k)) AssertApproved(k,ec,pinnedSpki);
    }
    public static byte[] Sign(byte[] pinnedSpki,byte[] bytes,string name,string provider) {
        using(var k=CngKey.Open(name,new CngProvider(provider)))
        using(var ec=new ECDsaCng(k)) {
            AssertApproved(k,ec,pinnedSpki);
            return ec.SignData(bytes,HashAlgorithmName.SHA256,DSASignatureFormat.Rfc3279DerSequence);
        }
    }
    public static bool Verify(byte[] spki,byte[] bytes,byte[] signatureFile) {
        if(signatureFile.Length<1 || signatureFile.Length>256 || signatureFile.Any(x=>x>127)) return false;
        try {
            string encoded=Encoding.ASCII.GetString(signatureFile);
            byte[] sig=Convert.FromBase64String(encoded);
            if(Convert.ToBase64String(sig)!=encoded) return false;
            using(var ec=ECDsa.Create()) {
                ec.ImportSubjectPublicKeyInfo(spki,out int read);
                return read==spki.Length && ec.KeySize==256 && ec.ExportParameters(false).Curve.Oid.Value=="1.2.840.10045.3.1.7" &&
                    ec.VerifyData(bytes,sig,HashAlgorithmName.SHA256,DSASignatureFormat.Rfc3279DerSequence);
            }
        } catch(CryptographicException) { return false; }
          catch(FormatException) { return false; }
    }
}
"@
    }
}
function Get-WareProSourcePublicSpki {
    param([Parameter(Mandatory)][string]$Source)
    Get-WareProManifestCrypto
    $file=Join-Path $Source 'WarePro.Desktop/Updates/ReleasePublicKey.spki.base64'
    if(!(Test-Path -LiteralPath $file -PathType Leaf)){throw 'Approved release public key file not found.'}
    $spki=[WareProReleaseManifestCrypto]::Spki([IO.File]::ReadAllBytes($file))
    if([Convert]::ToHexString([Security.Cryptography.SHA256]::HashData($spki)).ToLowerInvariant() -cne $script:WareProApprovedSpkiDerSha256){throw 'Approved release SPKI DER digest changed.'}
    return ,$spki
}
function Assert-WareProCompiledPublicKey {
    param([string]$Source,[string]$Assembly)
    $spki=Get-WareProSourcePublicSpki $Source
    $raw=[WareProReleaseManifestCrypto]::Resource($Assembly,$script:WareProReleasePublicKeyResource)
    $actual=[Convert]::ToHexString([Security.Cryptography.SHA256]::HashData($raw)).ToLowerInvariant()
    $sourceHash=(Get-FileHash -LiteralPath (Join-Path $Source 'WarePro.Desktop/Updates/ReleasePublicKey.spki.base64')).Hash.ToLowerInvariant()
    if($actual -cne $sourceHash -or [Convert]::ToBase64String([WareProReleaseManifestCrypto]::Spki($raw)) -cne [Convert]::ToBase64String($spki)){throw 'Compiled release public key does not match reviewed pinned bytes.'}
    return $script:WareProApprovedSpkiDerSha256
}
function Assert-WareProLocalReleaseKey {
    param([string]$Source)
    $spki=Get-WareProSourcePublicSpki $Source
    [WareProReleaseManifestCrypto]::CheckKey($spki,$script:WareProReleaseKeyName,$script:WareProReleaseKeyProvider)
}
function Write-WareProSignedManifest {
    param([string]$Source,$Manifest,[string]$ManifestFile,[string]$SignatureFile)
    if((Test-Path -LiteralPath $ManifestFile) -or (Test-Path -LiteralPath $SignatureFile)){throw 'Refusing to overwrite manifest or signature bytes.'}
    $spki=Get-WareProSourcePublicSpki $Source
    # Serialize once, UTF-8 without BOM, no newline. Signature is computed over these exact bytes.
    $bytes=[Text.UTF8Encoding]::new($false,$true).GetBytes(($Manifest|ConvertTo-Json -Depth 5 -Compress))
    $der=[WareProReleaseManifestCrypto]::Sign($spki,$bytes,$script:WareProReleaseKeyName,$script:WareProReleaseKeyProvider)
    $sig=[Text.Encoding]::ASCII.GetBytes([Convert]::ToBase64String($der))
    if(![WareProReleaseManifestCrypto]::Verify($spki,$bytes,$sig)){throw 'Local signed manifest verification failed.'}
    foreach($file in @(@($ManifestFile,$bytes),@($SignatureFile,$sig))){
        # CreateNew fails if a local race introduces a file between checks.
        $stream=[IO.File]::Open($file[0],[IO.FileMode]::CreateNew,[IO.FileAccess]::Write,[IO.FileShare]::None)
        try{$stream.Write([byte[]]$file[1],0,$file[1].Length)}finally{$stream.Dispose()}
    }
}
function Read-WareProVerifiedManifest {
    param([string]$Source,[string]$ManifestFile,[string]$SignatureFile)
    $spki=Get-WareProSourcePublicSpki $Source
    if(!(Test-Path -LiteralPath $ManifestFile -PathType Leaf) -or !(Test-Path -LiteralPath $SignatureFile -PathType Leaf) -or (Get-Item -LiteralPath $ManifestFile).Length -gt 65536 -or (Get-Item -LiteralPath $SignatureFile).Length -gt 256){throw 'Manifest or detached signature missing/oversize.'}
    $bytes=[IO.File]::ReadAllBytes($ManifestFile); $sig=[IO.File]::ReadAllBytes($SignatureFile)
    if(![WareProReleaseManifestCrypto]::Verify($spki,$bytes,$sig)){throw 'Manifest detached signature invalid.'}
    $raw=[Text.UTF8Encoding]::new($false,$true).GetString($bytes)
    $doc=[System.Text.Json.JsonDocument]::Parse($raw)
    try{
        $keys=@($doc.RootElement.EnumerateObject() | ForEach-Object Name)
        $required=@('schemaVersion','version','minimumClientVersion','minimumSchemaVersion','maximumSchemaVersion','installerAssetName','installerSize','sha256','mandatory','backupRequired','publishedAtUtc','releaseNotes')
        foreach($key in $required){if(@($keys|Where-Object {$_ -ceq $key}).Count -ne 1){throw 'Unknown, duplicate or missing manifest field.'}}
        if($keys.Count -ne $required.Count){throw 'Unexpected manifest field.'}
        foreach($key in 'schemaVersion','minimumSchemaVersion','maximumSchemaVersion','installerSize'){if($doc.RootElement.GetProperty($key).ValueKind -ne [System.Text.Json.JsonValueKind]::Number){throw 'Invalid manifest number.'}}
        foreach($key in 'version','minimumClientVersion','installerAssetName','sha256','publishedAtUtc','releaseNotes'){if($doc.RootElement.GetProperty($key).ValueKind -ne [System.Text.Json.JsonValueKind]::String){throw 'Invalid manifest string.'}}
        foreach($key in 'mandatory','backupRequired'){if($doc.RootElement.GetProperty($key).ValueKind -notin @([System.Text.Json.JsonValueKind]::True,[System.Text.Json.JsonValueKind]::False)){throw 'Invalid manifest boolean.'}}
        foreach($key in 'schemaVersion','minimumSchemaVersion','maximumSchemaVersion'){ $null=$doc.RootElement.GetProperty($key).GetInt32() }
        $null=$doc.RootElement.GetProperty('installerSize').GetInt64()
        $timeText=$doc.RootElement.GetProperty('publishedAtUtc').GetString()
    }finally{$doc.Dispose()}
    $m=$raw|ConvertFrom-Json
    $m.publishedAtUtc=$timeText
    if($m.publishedAtUtc -notmatch '^\d{4}-\d\d-\d\dT' -or ([datetimeoffset]$m.publishedAtUtc -eq [datetimeoffset]::MinValue) -or ([datetimeoffset]$m.publishedAtUtc).Offset -ne [timespan]::Zero -or [datetimeoffset]$m.publishedAtUtc -gt [datetimeoffset]::UtcNow.AddMinutes(10)){throw 'Invalid publication timestamp.'}
    $draft=$raw|ConvertFrom-Json
    $draft.publishedAtUtc=$null
    $draft|Add-Member -NotePropertyName state -NotePropertyValue 'draft-not-for-updater'
    $null=New-WareProPublicationManifest $draft ([datetimeoffset]$m.publishedAtUtc)
    return $m
}
function Assert-WareProManifestArtifact {
    param([string]$Source,[string]$ManifestFile,[string]$SignatureFile,[string]$Version,[string]$Hash,[long]$Bytes)
    $m=Read-WareProVerifiedManifest $Source $ManifestFile $SignatureFile
    if($m.version -cne $Version -or $m.sha256 -cne $Hash -or $m.installerSize -ne $Bytes){throw 'Authenticated manifest does not match the installer/version.'}
    return $m
}
