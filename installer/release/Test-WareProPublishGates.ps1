#Requires -Version 7
# Pure gate verification. No app installation, publish, repo API, certificate or container used.
$ErrorActionPreference='Stop'
Set-StrictMode -Version Latest
. "$PSScriptRoot/ReleaseStages.ps1"
$commit='a'*40; $hash='b'*64; $pin='C'*40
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
$r=[pscustomobject]@{mode='ReleasePrep';complete=$true;publishAllowed=$true;published=$false;dirty=$false;nugetLocked=$true;nugetAudited=$true;sqlCleanup=$true;sourceCommit=$commit;version='1.2.1';stages=[pscustomobject]$stages;artifact=[pscustomobject]@{file='WarePro-Setup.exe';version='1.2.1';signed=$true;devOnly=$false;publisherThumbprint=$pin;timestampThumbprint='D'*40;sha256=$hash;bytes=123};manifest=$draft}
Assert-WareProPublishReceipt $r $commit '1.2.1' $pin $hash 123
foreach($field in 'complete','publishAllowed','nugetLocked','nugetAudited','sqlCleanup'){
    $bad=Copy-Object $r; $bad.$field=$false;Reject {Assert-WareProPublishReceipt $bad $commit '1.2.1' $pin $hash 123} "false $field"
}
$bad=Copy-Object $r;$bad.stages.G5.status='Blocked';Reject {Assert-WareProPublishReceipt $bad $commit '1.2.1' $pin $hash 123} 'VM gate blocked'
$bad=Copy-Object $r;$bad.artifact.devOnly=$true;Reject {Assert-WareProPublishReceipt $bad $commit '1.2.1' $pin $hash 123} 'QA artifact'
Reject {Assert-WareProPublishReceipt $r ('0'*40) '1.2.1' $pin $hash 123} 'mismatched commit'
Reject {Assert-WareProPublishReceipt $r $commit '1.2.1' $pin ('0'*64) 123} 'mismatched bytes'
$tests=[ordered]@{}; foreach($name in 'freshFull','appOnly','upgradeFromPrevious','forcedUpgradeRollback','uninstall','databaseIntegrity','signatureAndVersion','credentialsNotLeaked'){$tests[$name]=$true}
$vmId=[guid]::NewGuid().ToString()
$oldHash='c'*64
$vm=[pscustomobject]@{status='Passed';commit=$commit;version='1.2.1';artifactSha256=$hash;previousInstallerSha256=$oldHash;vmId=$vmId;actualWindowsGuest=$true;checkpointRestored=$true;bootstrap=$false;previousBaselineCommit='' ;tests=[pscustomobject]$tests}
Assert-WareProVmEvidence $vm $commit '1.2.1' $hash $oldHash $vmId
$bad=Copy-Object $vm;$bad.tests.forcedUpgradeRollback=$false;Reject {Assert-WareProVmEvidence $bad $commit '1.2.1' $hash $oldHash $vmId} 'rollback absent'
$bad=Copy-Object $vm;$bad.checkpointRestored=$false;Reject {Assert-WareProVmEvidence $bad $commit '1.2.1' $hash $oldHash $vmId} 'checkpoint not restored'
Reject {& "$PSScriptRoot/Publish-WareProRelease.ps1" -ReceiptPath 'does-not-exist' -ExpectedPublisherThumbprint $pin -ExpectedGitHubLogin qa -ConfirmRepository 'TheGiver262/WarePro-Releases' -SignToolPath 'does-not-exist'} 'publication not approved'
$baseline=[pscustomobject]@{kind='UnsignedBootstrapBaseline';status='Passed';sourceCommit=$commit;sourceClean=$true;version='1.2.0';artifactSha256=$oldHash;devOnly=$true;published=$false;artifactBytes=99;artifactFile='WarePro-Setup-BOOTSTRAP-QA-1.2.0.exe';compilerVersion='6.5.4';sdkVersion='8.0.419';locks=@('WarePro.Core.packages.lock.json','WarePro.Desktop.packages.lock.json','WarePro.SetupHelper.packages.lock.json'|ForEach-Object{[pscustomobject]@{file=$_;sha256=('e'*64)}})}
Assert-WareProBootstrapBaseline $baseline $commit $oldHash $oldHash '1.2.0'
Reject {Assert-WareProBootstrapBaseline $baseline $commit $oldHash ('d'*64) '1.2.0'} 'bootstrap baseline hash mismatch'
$boot=Copy-Object $vm;$boot.bootstrap=$true;$boot.previousBaselineCommit=$commit
Assert-WareProVmEvidence $boot $commit '1.2.1' $hash $oldHash $vmId -FirstReleaseBootstrap -PreviousBaselineCommit $commit
Reject {Assert-WareProVmEvidence $vm $commit '1.2.1' $hash $oldHash $vmId -FirstReleaseBootstrap -PreviousBaselineCommit $commit} 'standard proof cannot count as bootstrap'
Assert-WareProFeedVersion @() '1.2.1' -FirstReleaseBootstrap
Reject {Assert-WareProFeedVersion @([pscustomobject]@{tagName='v1.2.0';isDraft=$false;isPrerelease=$false}) '1.2.1' -FirstReleaseBootstrap} 'public feed prohibits bootstrap'
Write-Output 'Manifest, full-stage receipt, isolated VM and publication authorization gates passed.'
