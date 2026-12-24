#Requires -Version 7
# Pure gate verification. No app installation, publish, repo API, certificate or container used.
$ErrorActionPreference='Stop'
Set-StrictMode -Version Latest
. "$PSScriptRoot/ReleaseStages.ps1"
$commit='a'*40; $hash='b'*64; $pin=''
$draft=[pscustomobject]@{state='draft-not-for-updater';publishedAtUtc=$null;schemaVersion=1;version='1.2.1';minimumClientVersion='1.2.0';minimumSchemaVersion=12;maximumSchemaVersion=12;installerAssetName='WarePro-Setup.exe';installerSize=123;sha256=$hash;mandatory=$false;backupRequired=$true;releaseNotes='Synthetic notes'}
function Copy-Object($Object){$Object|ConvertTo-Json -Depth 15|ConvertFrom-Json}
function Reject([scriptblock]$Action,[string]$Name){
    $rejected=$false;try{& $Action|Out-Null}catch{$rejected=$true}
    if(!$rejected){throw "Expected rejection: $Name"};Write-Output "$Name rejected"
}
$m=New-WareProPublicationManifest $draft ([datetimeoffset]'2026-12-24T00:00:00Z')
if($m.Count -ne 12 -or $m.installerAssetName -cne 'WarePro-Setup.exe' -or !$m.publishedAtUtc -or $m.Contains('state')){throw 'Manifest does not match release schema.'}
foreach($case in @(@('minimumClientVersion','1.3.0'),@('version','1.2.1-beta'),@('sha256','ABC'),@('installerAssetName','other.exe'),@('backupRequired',$false),@('publishedAtUtc','2026-12-20T00:00:00Z'))){
    $bad=Copy-Object $draft;$bad.($case[0])=$case[1];Reject {New-WareProPublicationManifest $bad ([datetimeoffset]::UtcNow)} "bad manifest $($case[0])"
}
$stages=[ordered]@{};foreach($gate in 'G0','G1','G2','G3','G4','G5'){$stages[$gate]=[ordered]@{status='Passed'}}
$r=[pscustomobject]@{mode='ReleasePrep';complete=$true;publishAllowed=$true;published=$false;dirty=$false;nugetLocked=$true;nugetAudited=$true;sqlCleanup=$true;sourceCommit=$commit;version='1.2.1';stages=[pscustomobject]$stages;manifestSigningRequired=$true;manifestPublicKeySha256=$script:WareProApprovedSpkiDerSha256;manifestSignatureStatus='PendingPublication';artifact=[pscustomobject]@{file='WarePro-Setup.exe';version='1.2.1';signed=$false;authenticode='NotSigned';devOnly=$false;publisherThumbprint='';timestampThumbprint='';sha256=$hash;bytes=123};manifest=$draft}
Assert-WareProPublishReceipt $r $commit '1.2.1' $pin $hash 123
foreach($field in 'complete','publishAllowed','nugetLocked','nugetAudited','sqlCleanup'){
    $bad=Copy-Object $r; $bad.$field=$false;Reject {Assert-WareProPublishReceipt $bad $commit '1.2.1' $pin $hash 123} "false $field"
}
$bad=Copy-Object $r;$bad.stages.G5.status='Blocked';Reject {Assert-WareProPublishReceipt $bad $commit '1.2.1' $pin $hash 123} 'VM gate blocked'
$bad=Copy-Object $r;$bad.artifact.devOnly=$true;Reject {Assert-WareProPublishReceipt $bad $commit '1.2.1' $pin $hash 123} 'QA artifact'
Reject {Assert-WareProPublishReceipt $r ('0'*40) '1.2.1' $pin $hash 123} 'mismatched commit'
Reject {Assert-WareProPublishReceipt $r $commit '1.2.1' $pin ('0'*64) 123} 'mismatched bytes'
$tests=[ordered]@{}; foreach($name in 'freshFull','appOnly','upgradeFromPrevious','forcedUpgradeRollback','uninstall','databaseIntegrity','artifactIntegrityAndVersion','credentialsNotLeaked'){$tests[$name]=$true}
$vmId=[guid]::NewGuid().ToString()
$oldHash='c'*64
$vm=[pscustomobject]@{status='Passed';commit=$commit;version='1.2.1';artifactSha256=$hash;previousInstallerSha256=$oldHash;vmId=$vmId;artifactBytes=123;previousInstallerBytes=99;installerAuthenticode='NotSigned';actualWindowsGuest=$true;checkpointRestored=$true;bootstrap=$false;previousBaselineCommit='' ;tests=[pscustomobject]$tests}
Assert-WareProVmEvidence $vm $commit '1.2.1' $hash  $oldHash $vmId 123 99 NotSigned
$bad=Copy-Object $vm;$bad.tests.forcedUpgradeRollback=$false;Reject {Assert-WareProVmEvidence $bad $commit '1.2.1' $hash  $oldHash $vmId 123 99 NotSigned} 'rollback absent'
$bad=Copy-Object $vm;$bad.checkpointRestored=$false;Reject {Assert-WareProVmEvidence $bad $commit '1.2.1' $hash  $oldHash $vmId 123 99 NotSigned} 'checkpoint not restored'
Reject {& "$PSScriptRoot/Publish-WareProRelease.ps1" -ReceiptPath 'does-not-exist' -ExpectedGitHubLogin qa -ConfirmRepository 'TheGiver262/WareHousePro'} 'publication not approved'
$baseline=[pscustomobject]@{kind='UnsignedBootstrapBaseline';status='Passed';sourceCommit=$commit;sourceClean=$true;version='1.2.0';artifactSha256=$oldHash;devOnly=$true;published=$false;artifactBytes=99;artifactFile='WarePro-Setup-BOOTSTRAP-QA-1.2.0.exe';compilerVersion='6.5.4';sdkVersion='8.0.419';locks=@('WarePro.Core.packages.lock.json','WarePro.Desktop.packages.lock.json','WarePro.SetupHelper.packages.lock.json'|ForEach-Object{[pscustomobject]@{file=$_;sha256=('e'*64)}})}
Assert-WareProBootstrapBaseline $baseline $commit $oldHash $oldHash '1.2.0'
Reject {Assert-WareProBootstrapBaseline $baseline $commit $oldHash ('d'*64) '1.2.0'} 'bootstrap baseline hash mismatch'
$boot=Copy-Object $vm;$boot.bootstrap=$true;$boot.previousBaselineCommit=$commit
Assert-WareProVmEvidence $boot $commit '1.2.1' $hash  $oldHash $vmId 123 99 NotSigned -FirstReleaseBootstrap -PreviousBaselineCommit $commit
Reject {Assert-WareProVmEvidence $vm $commit '1.2.1' $hash  $oldHash $vmId 123 99 NotSigned -FirstReleaseBootstrap -PreviousBaselineCommit $commit} 'standard proof cannot count as bootstrap'
Assert-WareProFeedVersion @() '1.2.1' -FirstReleaseBootstrap
Reject {Assert-WareProFeedVersion @([pscustomobject]@{tagName='v1.2.0';isDraft=$false;isPrerelease=$false}) '1.2.1' -FirstReleaseBootstrap} 'public feed prohibits bootstrap'
$bad=Copy-Object $r;$bad.manifestSigningRequired=$false;Reject {Assert-WareProPublishReceipt $bad $commit '1.2.1' $pin $hash 123} 'manifest signature policy absent'
$bad=Copy-Object $r;$bad.manifestPublicKeySha256='0'*64;Reject {Assert-WareProPublishReceipt $bad $commit '1.2.1' $pin $hash 123} 'wrong embedded pin'
$bad=Copy-Object $r;$bad.artifact.signed=$true;Reject {Assert-WareProPublishReceipt $bad $commit '1.2.1' $pin $hash 123} 'unsigned EXE falsely marked signed'
$bad=Copy-Object $vm;$bad.installerAuthenticode='Valid';Reject {Assert-WareProVmEvidence $bad $commit '1.2.1' $hash $oldHash $vmId 123 99 NotSigned} 'false VM Authenticode claim'
$bad=Copy-Object $vm;$bad.artifactBytes=122;Reject {Assert-WareProVmEvidence $bad $commit '1.2.1' $hash $oldHash $vmId 123 99 NotSigned} 'VM artifact byte mismatch'
$optional=Copy-Object $r;$optional.artifact.signed=$true;$optional.artifact.authenticode='Valid';$optional.artifact.publisherThumbprint='C'*40;$optional.artifact.timestampThumbprint='D'*40
Assert-WareProPublishReceipt $optional $commit '1.2.1' ('C'*40) $hash 123
Reject {Assert-WareProPublishReceipt $r $commit '1.2.1' ('C'*40) $hash 123} 'optional Authenticode requested but absent'

# Only an ephemeral, nonpersistent test key. No production CNG signing or network.
Get-WareProManifestCrypto
$ec=[Security.Cryptography.ECDsa]::Create([Security.Cryptography.ECCurve+NamedCurves]::nistP256)
$other=[Security.Cryptography.ECDsa]::Create([Security.Cryptography.ECCurve+NamedCurves]::nistP256)
$dir=Join-Path $env:TEMP ('warepro-manifest-test-'+[guid]::NewGuid().ToString('N'))
$publicDir=Join-Path $dir 'WarePro.Desktop/Updates'
$null=[IO.Directory]::CreateDirectory($publicDir)
$originalPin=$script:WareProApprovedSpkiDerSha256
try{
    $spki=$ec.ExportSubjectPublicKeyInfo()
    $script:WareProApprovedSpkiDerSha256=[Convert]::ToHexString([Security.Cryptography.SHA256]::HashData($spki)).ToLowerInvariant()
    [IO.File]::WriteAllText((Join-Path $publicDir 'ReleasePublicKey.spki.base64'),[Convert]::ToBase64String($spki),[Text.Encoding]::ASCII)
    $json=Join-Path $dir 'warepro-update.json';$sig=Join-Path $dir 'warepro-update.json.sig'
    $encoding=[Text.UTF8Encoding]::new($false,$true)
    $bytes=$encoding.GetBytes(((New-WareProPublicationManifest $draft ([datetimeoffset]::UtcNow))|ConvertTo-Json -Compress))
    function Set-SyntheticSignature([byte[]]$Data,$Signer){
        [IO.File]::WriteAllBytes($json,$Data)
        $der=$Signer.SignData($Data,[Security.Cryptography.HashAlgorithmName]::SHA256,[Security.Cryptography.DSASignatureFormat]::Rfc3279DerSequence)
        [IO.File]::WriteAllBytes($sig,[Text.Encoding]::ASCII.GetBytes([Convert]::ToBase64String($der)))
    }
    Set-SyntheticSignature $bytes $ec
    $null=Assert-WareProManifestArtifact $dir $json $sig '1.2.1' $hash 123
    Reject {Assert-WareProManifestArtifact $dir $json $sig '1.2.1' $hash 124} 'signed manifest wrong artifact size'
    Reject {Assert-WareProManifestArtifact $dir $json $sig '1.2.2' $hash 123} 'signed manifest wrong version'
    [IO.File]::WriteAllBytes($json,$encoding.GetBytes(($encoding.GetString($bytes)+' ')))
    Reject {Read-WareProVerifiedManifest $dir $json $sig} 'manifest bytes changed'
    Set-SyntheticSignature $bytes $other
    Reject {Read-WareProVerifiedManifest $dir $json $sig} 'wrong signing key'
    Set-SyntheticSignature $bytes $ec
    [IO.File]::AppendAllText($sig,' ')
    Reject {Read-WareProVerifiedManifest $dir $json $sig} 'noncanonical signature'
    Set-SyntheticSignature $encoding.GetBytes(($encoding.GetString($bytes).Replace('"backupRequired":true','"backupRequired":false'))) $ec
    Reject {Read-WareProVerifiedManifest $dir $json $sig} 'signed unsafe backup policy'
    Set-SyntheticSignature $encoding.GetBytes(($encoding.GetString($bytes).Replace('"schemaVersion":1','"schemaVersion":1,"schemaVersion":1'))) $ec
    Reject {Read-WareProVerifiedManifest $dir $json $sig} 'signed duplicate manifest field'
    Set-SyntheticSignature $encoding.GetBytes(($encoding.GetString($bytes).Replace('"installerSize":123','"installerSize":1073741825'))) $ec
    Reject {Read-WareProVerifiedManifest $dir $json $sig} 'signed oversized installer'
    Set-SyntheticSignature $bytes $ec
    $wrong=$ec.SignData($bytes,[Security.Cryptography.HashAlgorithmName]::SHA256,[Security.Cryptography.DSASignatureFormat]::IeeeP1363FixedFieldConcatenation)
    [IO.File]::WriteAllBytes($sig,[Text.Encoding]::ASCII.GetBytes([Convert]::ToBase64String($wrong)))
    Reject {Read-WareProVerifiedManifest $dir $json $sig} 'wrong signature wire format'
}finally{
    $script:WareProApprovedSpkiDerSha256=$originalPin
    $ec.Dispose();$other.Dispose()
    $temp=[IO.Path]::GetFullPath($env:TEMP).TrimEnd('\')+'\'
    $resolved=[IO.Path]::GetFullPath($dir)
    if($resolved.StartsWith($temp,[StringComparison]::OrdinalIgnoreCase) -and [IO.Path]::GetFileName($resolved) -match '^warepro-manifest-test-[0-9a-f]{32}$'){
        Remove-Item -LiteralPath $resolved -Recurse -Force
    }
}
Write-Output 'Manifest, full-stage receipt, isolated VM and publication authorization gates passed.'
