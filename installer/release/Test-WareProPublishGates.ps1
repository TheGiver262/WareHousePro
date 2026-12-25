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
$tests=[ordered]@{}; foreach($name in 'freshFull','serverRole','standaloneRole','reboot','appOnly','upgradeFromPrevious','forcedUpgradeRollback','uninstall','databaseIntegrity','artifactIntegrityAndVersion','credentialsNotLeaked'){$tests[$name]=$true}
$vmId=[guid]::NewGuid().ToString()
$oldHash='c'*64
$vm=[pscustomobject]@{status='Passed';commit=$commit;version='1.2.1';artifactSha256=$hash;previousInstallerSha256=$oldHash;vmId=$vmId;artifactBytes=123;previousInstallerBytes=99;installerAuthenticode='NotSigned';actualWindowsGuest=$true;checkpointRestored=$true;checkpointName='WarePro-QA-Clean-NoAutologon';bootstrap=$false;previousBaselineCommit='' ;tests=[pscustomobject]$tests;additionalChecks=[pscustomobject]@{bootstrapLogin=$true;finalCleanNoResidue=$true};finalCleanVerification=$null;qaAutologonAllowed=$false;autologonChecks=@();startedAtUtc='2026-12-24T01:00:00.0000000Z';completedAtUtc='2026-12-24T01:10:00.0000000Z'}
# Synthetic validation-only receipts are isolated from the release output directory.
$vmFixture=Join-Path $env:TEMP ('warepro-vm-fixture-'+[guid]::NewGuid().ToString('N'))
$vm|Add-Member -NotePropertyName runId -NotePropertyValue ([guid]::NewGuid().ToString('N'))
$vm|Add-Member -NotePropertyName evidenceDirectory -NotePropertyValue ('vm-evidence-'+$vm.runId)
$guidHex=[Convert]::ToHexString(([guid]$vmId).ToByteArray()).ToLowerInvariant()
$alternate=$guidHex.Substring(0,8)+'-'+$guidHex.Substring(8,4)+'-'+$guidHex.Substring(12,4)+'-'+$guidHex.Substring(16,4)+'-'+$guidHex.Substring(20,12)
$vm|Add-Member -NotePropertyName vmAlternativeId -NotePropertyValue $alternate
$vm|Add-Member -NotePropertyName guestUuid -NotePropertyValue $vmId
$vm|Add-Member -NotePropertyName steps -NotePropertyValue @()
$vmEvidence=Join-Path $vmFixture $vm.evidenceDirectory
$null=[IO.Directory]::CreateDirectory($vmEvidence)
function Write-SyntheticFinalClean($fixture,[string]$directory){
    $final=[ordered]@{status='Passed';runId=$fixture.runId;commit=$commit;artifactSha256=$hash;vmId=$vmId;mechanism='authenticated-read-only-guest-exit-code';identityVerified=$true;nicDisconnected=$true;noWareProApp=$true;noWareProConfig=$true;noSqlExpress=$true;noStagedQaArtifacts=$true;noPendingInstaller=$true;noAutologonConfiguration=$true;noAutologonLsaSecret=$true;completedAtUtc='2026-12-24T01:09:59.0000000Z'}
    $name='final-clean-verification.json';$path=Join-Path $directory $name;$final|ConvertTo-Json -Depth 5|Set-Content -LiteralPath $path -Encoding utf8
    $fixture.finalCleanVerification=[pscustomobject]@{receipt=$name;sha256=(Get-FileHash -LiteralPath $path).Hash.ToLowerInvariant()}
}
function Write-SyntheticVmSteps($fixture,[string]$directory,[string[]]$stepNames){
    $fixture.steps=@()
    $marker="warepro-qa-unmanaged-$($fixture.runId).txt"
    $hist=[Collections.Generic.SortedDictionary[string,object]]::new([StringComparer]::Ordinal)
    foreach($path in 'WarePro.exe','WarePro.dll','WarePro.Core.dll','coreclr.dll','hostfxr.dll','hostpolicy.dll','Setup/WarePro.SetupHelper.exe','unins000.exe','unins000.dat',$marker){
        $sha=switch($path){'WarePro.exe'{'d'*64};'WarePro.Core.dll'{'e'*64};default{'7'*64}}
        $bytes=12
        if($fixture.bootstrap -and $path -ceq 'Setup/WarePro.SetupHelper.exe'){$sha=$fixture.historicalEvidence.setupHelperSha256;$bytes=(Get-Item -LiteralPath $fakeHelper).Length}
        $hist.Add($path,[ordered]@{path=$path;bytes=$bytes;sha256=$sha})
    }
    $legacy=Get-Content -LiteralPath (Join-Path $PSScriptRoot '../../WarePro.SetupHelper/Resources/legacy-1.2.0-payload.json') -Raw|ConvertFrom-Json
    $hist['WarePro.exe'].sha256=$legacy.appSha256
    $represented=if($fixture.bootstrap){$legacy.files}else{@($legacy.files|Where-Object {$hist.ContainsKey($_.path) -or $_.path -in 'Microsoft.VisualBasic.Forms.dll','Accessibility.dll','Azure.Core.dll'})}
    foreach($entry in $represented){$hist[$entry.path]=[ordered]@{path=$entry.path;bytes=$entry.bytes;sha256=$entry.sha256}}
    if($fixture.bootstrap){$hist['Setup/WarePro.SetupHelper.exe'].sha256=$fixture.historicalEvidence.setupHelperSha256;$hist['Setup/WarePro.SetupHelper.exe'].bytes=(Get-Item -LiteralPath $fakeHelper).Length}
    else{$hist['Microsoft.VisualBasic.Forms.dll'].sha256='0'*64} # User-modified obsolete file is preserved in ordinary upgrades.
    $inputPath=Join-Path $vmFixture 'warepro-payload.json'
    if(!(Test-Path -LiteralPath $inputPath)){
        [ordered]@{schemaVersion=1;appVersion='1.2.1';files=@($hist['Setup/WarePro.SetupHelper.exe'],$hist['WarePro.Core.dll'],$hist['WarePro.exe'])}|ConvertTo-Json -Depth 5|Set-Content -LiteralPath $inputPath
    }
    $g4=Get-WareProG4PayloadEvidence $vmFixture '1.2.1'
    $installed=[Collections.Generic.SortedDictionary[string,object]]::new([StringComparer]::Ordinal)
    foreach($p in $hist.Keys){$installed.Add($p,$hist[$p])}
    foreach($entry in $represented){if($entry.sha256 -ceq $hist[$entry.path].sha256){[void]$installed.Remove($entry.path)}}
    foreach($p in $g4.tree.Keys){$installed[$p]=$g4.tree[$p]}
    $installed.Add('warepro-payload.json',[ordered]@{path='warepro-payload.json';sha256=$g4.sha256;bytes=(Get-Item -LiteralPath $inputPath).Length})
    for($i=0;$i -lt $stepNames.Count;$i++){
        $name=$stepNames[$i];$guestStep=if($name -eq 'RestoredIdentity'){'Identity'}else{$name}
        $guestVersion=if($name -in @('Historical','HistoricalClient','ForceRollback')){'1.2.0+'+$commit}else{'1.2.1+'+$commit}
        $role=switch($name){'FreshStandalone'{'standalone'} 'ResumeStandalone'{'standalone'} 'FreshServer'{'server'} 'Client'{'client'} 'Historical'{'historical'} 'HistoricalClient'{'historical-client'} default{''}}
        $restart=($i+1 -lt $stepNames.Count -and (($name -eq 'FreshStandalone' -and $stepNames[$i+1] -eq 'InteractiveReady') -or ($name -eq 'BootstrapSql' -and $stepNames[$i+1] -eq 'SqlBootstrapAfter')))
        $status=if($restart){'RestartRequired'}else{'Passed'};$sqlExit=if($restart -and $name -eq 'BootstrapSql'){3010}else{0}
        $receipt=[ordered]@{runId=$fixture.runId;commit=$commit;previousInstallerSha256=$oldHash;artifactBytes=123;previousInstallerBytes=99;installerRole=$role;status=$status;step=$guestStep;guest='WAREPRO-QA';guestUuid=$vmId;guestOs='Windows Server 2022';artifactSha256=$hash;databaseIntegrity=$true;installedVersion=$guestVersion;credentialsNotLeaked=$true;bootstrapAuthChallenge=$true;callerSecretFileUnchanged=$true;windowCreated=$true;identityVerified=$true;sqlVersion='16.0.1000.6';sqlService='Running';sqlInstallerExit=$sqlExit;sqlBootstrapRestartRequired=$restart;pendingFullResume=$restart;resumedFull=$true;consoleInteractiveVerified=$true;interactiveUserPresent=$true;priorBootUtc='2026-12-24T01:00:00.0000000Z';bootUtc='2026-12-24T01:01:00.0000000Z';rebooted=$true;realRollback=$true;historicalFingerprintsRestored=$true;historicalAppSha256=('d'*64);historicalCoreSha256=('e'*64)}
        if($name -in 'Historical','HistoricalClient','ForceRollback','Upgrade','Uninstall'){
            $product=$guestVersion.Split('+')[0]
            $receipt.databaseRelease=[ordered]@{schema=12;minimumClient=$product;appliedBy=$product;schemaStamp='2026-12-24T01:00:01';journal='Finalized';journalSchema=12;preparedBy=$product;preparedStamp='2026-12-24T01:00:00';completedStamp='2026-12-24T01:00:02';dbStatus='ONLINE';accessMode='MULTI_USER';updateability='READ_WRITE'}
            $receipt.arp=if($name -eq 'Uninstall'){@{present=$false}}else{@{present=$true;version=$product;uninstallTargetVerified=$true;valuesSha256=('5'*64)}}
            $receipt.config=@{fileSha256=('7'*64);aclSha256=('6'*64)}
            if($name -eq 'Uninstall' -and $i -gt 0 -and $stepNames[$i-1] -eq 'Upgrade'){$receipt.unmanagedSentinelSha256=$hist[$marker].sha256}
        }
        if($name -in 'Historical','HistoricalClient'){$receipt.historicalBootstrapLogin=$true;$receipt.historicalTreeSha256=Get-WareProTreeFingerprint $hist;$receipt.historicalTreeCount=$hist.Count}
        if($name -ceq 'ForceRollback'){
            $receipt.noPendingCutover=$true;$receipt.historicalCoreSha256=$hist['WarePro.Core.dll'].sha256;$receipt.historicalAppSha256=$legacy.appSha256;$receipt.historicalBootstrapLogin=$true;$receipt.settingsAclPreserved=$true;$receipt.installedHelperConnectionExit=0
            $receipt.databaseRollbackCommand='rollback-database-bound';$receipt.treeBefore=@($hist.Values);$receipt.treeAfter=@($hist.Values);$receipt.cutoverExit=7;$receipt.logSequence=@(2,4,6,8)
        }
        if($name -ceq 'Upgrade'){$receipt.logSequence=@(2,4,6,8,10);$receipt.noPendingCutover=$true;$receipt.verifiedPayloadManifestSha256=$g4.sha256;$receipt.verifiedPayloadFiles=$g4.files;$receipt.unmanagedSentinelSha256=$hist[$marker].sha256;$receipt.treeAfterUpgrade=@($installed.Values)}
        if($name -ceq 'RebootProof'){
            $ready=[ordered]@{status='Ready';reason='Synthetic ready';startedAtUtc='2026-12-24T01:02:00.0000000Z';completedAtUtc='2026-12-24T01:02:01.0000000Z';serviceExists=$true;serviceState='Running';startMode='Auto';sqlVersion='16.0.1000.6 Express Edition';masterReady=$true;targetExists=$true;targetState='ONLINE';targetReady=$true;networkDisconnected=$true}
            $receipt.rebootSqlReadiness=[ordered]@{status='Passed';reason='Synthetic readiness';startedAtUtc='2026-12-24T01:02:00.0000000Z';completedAtUtc='2026-12-24T01:02:02.0000000Z';elapsedSeconds=2;timeoutSeconds=480;attemptCount=1;observations=@($ready);final=$ready};$receipt.completedAtUtc='2026-12-24T01:02:10.0000000Z';$receipt.installedHelperConnectionExit=0
        }
        if($name -in @('HistoricalPrepare','HistoricalClient')){
            $h=$fixture.historicalEvidence;$receipt.historicalProvisioning=$fixture.historicalProvisioning
            $receipt.historicalHelperManifestSha256=$h.manifestSha256;$receipt.historicalHelperArchiveSha256=$h.archiveSha256;$receipt.historicalCompilerLogSha256=$h.compilerLogSha256;$receipt.historicalSetupHelperSha256=$h.setupHelperSha256;$receipt.historicalSchemaVersion=12;$receipt.historicalAppliedByVersion='1.2.0';$receipt.historicalInstalledHelperTreeVerified=$true;$receipt.historicalInstalledHelperSha256=$h.setupHelperSha256
        }
        $filename='{0:D2}-{1}.json' -f ($i+1),$guestStep;$path=Join-Path $directory $filename
        $receipt|ConvertTo-Json -Depth 8|Set-Content -LiteralPath $path -Encoding utf8
        $fixture.steps+=@([pscustomobject]@{step=$name;guestStep=$guestStep;receipt=$filename;sha256=(Get-FileHash -LiteralPath $path).Hash.ToLowerInvariant()})
    }
}
$stepNames=@('Identity','FreshStandalone','Uninstall','Client','CaptureBoot','RebootProof','Identity','BootstrapSql','InteractiveReady','FreshServer','Identity','BootstrapSql','InteractiveReady','Historical','ForceRollback','Upgrade','Uninstall','RestoredIdentity')
Write-SyntheticVmSteps $vm $vmEvidence $stepNames
Write-SyntheticFinalClean $vm $vmEvidence
Assert-WareProVmEvidence $vm $commit '1.2.1' $hash  $oldHash $vmId 123 99 NotSigned -EvidenceRoot $vmFixture
foreach($mutation in 'missingRuntime','extraFile','changedBytes','changedRuntime','bothTreesTampered','oldAuthSkipped','fakeAcl','badOrder','successExit','strippedUninstaller','duplicateRow','invalidHash','duplicateField','missingSlot','fakeUpgradeManifest','shortUpgrade','changedUnmanaged','leftoverRuntime','changedOwned','removedModifiedObsolete','droppedHistoricalAnchor','wrongPriorSchema','dbStillMigrated','wrongMinClient','staleJournal','readOnly','restricted','wrongArp','pendingBinary','successNotFinalized','successWrongArp','uninstallLeftArp','uninstallRemovedSentinel','uninstallAclChanged','unboundRollback'){
    $bad=Copy-Object $vm
    $target=if($mutation -in 'fakeUpgradeManifest','shortUpgrade','changedUnmanaged','leftoverRuntime','changedOwned','removedModifiedObsolete','successNotFinalized','successWrongArp'){'Upgrade'}elseif($mutation -like 'uninstall*'){'Uninstall'}elseif($mutation -eq 'droppedHistoricalAnchor'){'Historical'}else{'ForceRollback'}
    $ref=@($bad.steps|Where-Object step -ceq $target)[-1];$file=Join-Path $vmEvidence $ref.receipt;$original=[IO.File]::ReadAllBytes($file)
    try{
        $v=Get-Content -LiteralPath $file -Raw|ConvertFrom-Json
        switch($mutation){
            'missingRuntime'{$v.treeAfter=@($v.treeAfter|Where-Object path -cne 'coreclr.dll')}
            'extraFile'{$v.treeAfter+=@([pscustomobject]@{path='zzzz.dll';bytes=1;sha256='1'*64})}
            'changedBytes'{$v.treeAfter[0].bytes++}
            'changedRuntime'{($v.treeAfter|Where-Object path -ceq 'hostfxr.dll').sha256='1'*64}
            'bothTreesTampered'{$v.treeBefore[0].sha256='1'*64;$v.treeAfter[0].sha256='1'*64}
            'oldAuthSkipped'{$v.historicalBootstrapLogin=$false}
            'fakeAcl'{$v.settingsAclPreserved='true'}
            'badOrder'{$v.logSequence=@(0,3,1,4)}
            'successExit'{$v.cutoverExit=3010}
            'strippedUninstaller'{$v.treeAfter=@($v.treeAfter|Where-Object path -cne 'unins000.dat')}
            'duplicateRow'{$v.treeBefore+=@($v.treeBefore[-1])}
            'invalidHash'{$v.treeAfter[0].sha256=('E'*64)}
            'missingSlot'{$v.PSObject.Properties.Remove('treeBefore')}
            'fakeUpgradeManifest'{$v.verifiedPayloadManifestSha256='1'*64}
            'shortUpgrade'{$v.verifiedPayloadFiles=1}
            'changedUnmanaged'{$v.unmanagedSentinelSha256='1'*64}
            'leftoverRuntime'{$extra=(Get-Content -LiteralPath (Join-Path $PSScriptRoot '../../WarePro.SetupHelper/Resources/legacy-1.2.0-payload.json') -Raw|ConvertFrom-Json).files[1];$set=ConvertFrom-WareProTreeEvidence $v.treeAfterUpgrade;$set.Add($extra.path,$extra);$v.treeAfterUpgrade=@($set.Values)}
            'changedOwned'{($v.treeAfterUpgrade|Where-Object path -ceq 'WarePro.exe').sha256='4'*64}
            'removedModifiedObsolete'{$drop='Microsoft.VisualBasic.Forms.dll';$v.treeAfterUpgrade=@($v.treeAfterUpgrade|Where-Object path -cne $drop)}
            'droppedHistoricalAnchor'{$v.historicalTreeSha256='2'*64}
            'wrongPriorSchema'{$v.databaseRelease.schema=13}
            'dbStillMigrated'{$v.databaseRelease.appliedBy='1.2.1'}
            'wrongMinClient'{$v.databaseRelease.minimumClient='1.2.1'}
            'staleJournal'{$v.databaseRelease.completedStamp='2026-12-24T01:09:59'}
            'readOnly'{$v.databaseRelease.updateability='READ_ONLY'}
            'restricted'{$v.databaseRelease.accessMode='RESTRICTED_USER'}
            'wrongArp'{$v.arp.valuesSha256='a'*64}
            'unboundRollback'{$v.databaseRollbackCommand='rollback-database'}; 'pendingBinary'{$v.noPendingCutover=$false}
            'successNotFinalized'{$v.databaseRelease.journal='Prepared'}
            'successWrongArp'{$v.arp.version='1.2.0'}
            'uninstallLeftArp'{$v.arp.present=$true}
            'uninstallRemovedSentinel'{$v.PSObject.Properties.Remove('unmanagedSentinelSha256')}
            'uninstallAclChanged'{$v.config.aclSha256='d'*64}
        }
        $json=$v|ConvertTo-Json -Depth 10
        if($mutation -eq 'duplicateField'){$json=$json -replace '"cutoverExit"\s*:\s*7','"cutoverExit":7,"cutoverExit":7'}
        [IO.File]::WriteAllText($file,$json);$ref.sha256=(Get-FileHash -LiteralPath $file).Hash.ToLowerInvariant()
        Reject {Assert-WareProVmEvidence $bad $commit '1.2.1' $hash $oldHash $vmId 123 99 NotSigned -EvidenceRoot $vmFixture} "rollback/cutover $mutation"
    }finally{[IO.File]::WriteAllBytes($file,$original)}
}
$bad=Copy-Object $vm;$bad.tests.forcedUpgradeRollback=$false;Reject {Assert-WareProVmEvidence $bad $commit '1.2.1' $hash  $oldHash $vmId 123 99 NotSigned -EvidenceRoot $vmFixture} 'rollback absent'
$bad=Copy-Object $vm;$bad.checkpointRestored=$false;Reject {Assert-WareProVmEvidence $bad $commit '1.2.1' $hash  $oldHash $vmId 123 99 NotSigned -EvidenceRoot $vmFixture} 'checkpoint not restored'
$bad=Copy-Object $vm;$bad.checkpointName='WarePro-QA-Clean';Reject {Assert-WareProVmEvidence $bad $commit '1.2.1' $hash $oldHash $vmId 123 99 NotSigned -EvidenceRoot $vmFixture} 'insecure historical snapshot name rejected'
Reject {& "$PSScriptRoot/Publish-WareProRelease.ps1" -ReceiptPath 'does-not-exist' -ExpectedGitHubLogin qa -ConfirmRepository 'TheGiver262/WareHousePro'} 'publication not approved'
$baseline=[pscustomobject]@{kind='UnsignedBootstrapBaseline';status='Passed';sourceCommit=$commit;sourceClean=$true;version='1.2.0';artifactSha256=$oldHash;devOnly=$true;published=$false;artifactBytes=99;artifactFile='WarePro-Setup-BOOTSTRAP-QA-1.2.0.exe';compilerVersion='6.5.4';sdkVersion='8.0.419';locks=@('WarePro.Core.packages.lock.json','WarePro.Desktop.packages.lock.json','WarePro.SetupHelper.packages.lock.json'|ForEach-Object{[pscustomobject]@{file=$_;sha256=('e'*64)}})}
Assert-WareProBootstrapBaseline $baseline $commit $oldHash $oldHash '1.2.0'
Reject {Assert-WareProBootstrapBaseline $baseline $commit $oldHash ('d'*64) '1.2.0'} 'bootstrap baseline hash mismatch'
$boot=Copy-Object $vm;$boot.bootstrap=$true;$boot.previousBaselineCommit=$commit
$boot.runId=[guid]::NewGuid().ToString('N');$boot.evidenceDirectory='vm-evidence-'+$boot.runId;$boot.steps=@()
$bootEvidence=Join-Path $vmFixture $boot.evidenceDirectory;$null=[IO.Directory]::CreateDirectory($bootEvidence)
$fixturePayload=Join-Path $vmFixture 'synthetic-helper-input';$null=[IO.Directory]::CreateDirectory($fixturePayload)
$fakeHelper=Join-Path $fixturePayload 'WarePro.SetupHelper.exe';[IO.File]::WriteAllText($fakeHelper,'Synthetic data, never executable')
$fakeHash=(Get-FileHash -LiteralPath $fakeHelper).Hash.ToLowerInvariant();$fakeSize=(Get-Item -LiteralPath $fakeHelper).Length
$compiler=Join-Path $bootEvidence 'historical-compile-unsigned.log';$assetProfile=Get-Content -LiteralPath (Join-Path $PSScriptRoot '../../WarePro.SetupHelper/Resources/legacy-1.2.0-payload.json') -Raw|ConvertFrom-Json
$fixtureApp=@($assetProfile.files|Where-Object {!$_.path.StartsWith('Setup/',[StringComparison]::Ordinal)}|ForEach-Object {[ordered]@{file=$_.path;bytes=$_.bytes;sha256=$_.sha256;compilerLogInput=$true}})
$fixtureApp|ForEach-Object {'   Compressing: C:\Synthetic\app\'+$_.file.Replace('/','\')}|Set-Content -LiteralPath $compiler
$compilerHash=(Get-FileHash -LiteralPath $compiler).Hash.ToLowerInvariant();$baseline|Add-Member -NotePropertyName evidence -NotePropertyValue @([pscustomobject]@{file='compile-unsigned.log';sha256=$compilerHash})
$baselinePath=Join-Path $vmFixture 'bootstrap-baseline-receipt.json';$baseline|ConvertTo-Json -Depth 9|Set-Content -LiteralPath $baselinePath
Copy-Item -LiteralPath $baselinePath -Destination (Join-Path $bootEvidence 'historical-baseline-receipt.json')
$fakeManifest=Join-Path $bootEvidence 'historical-helper-manifest.json';[ordered]@{app=@{count=$fixtureApp.Count;bytes=[long](($fixtureApp|ForEach-Object {$_.bytes}|Measure-Object -Sum).Sum);missingCompilerInput=@();files=$fixtureApp};helper=@{count=1;bytes=$fakeSize;missingCompilerInput=@();files=@(@{file='WarePro.SetupHelper.exe';bytes=$fakeSize;sha256=$fakeHash;compilerLogInput=$true})}}|ConvertTo-Json -Depth 8|Set-Content -LiteralPath $fakeManifest
$fakeZip=Join-Path $bootEvidence 'historical-helper.zip';[IO.Compression.ZipFile]::CreateFromDirectory($fixturePayload,$fakeZip)
$boot|Add-Member -NotePropertyName historicalProvisioning -NotePropertyValue 'verified-historical-helper-plus-actual-client'
$boot|Add-Member -NotePropertyName historicalEvidence -NotePropertyValue ([pscustomobject]@{receiptSha256=(Get-FileHash $baselinePath).Hash.ToLowerInvariant();manifestSha256=(Get-FileHash $fakeManifest).Hash.ToLowerInvariant();compilerLogSha256=$compilerHash;archiveSha256=(Get-FileHash $fakeZip).Hash.ToLowerInvariant();archiveBytes=(Get-Item $fakeZip).Length;helperFileCount=1;helperBytes=$fakeSize;setupHelperSha256=$fakeHash})
$bootNames=@('Identity','FreshStandalone','InteractiveReady','ResumeStandalone','Uninstall','Client','CaptureBoot','RebootProof','Identity','BootstrapSql','SqlBootstrapAfter','InteractiveReady','FreshServer','Identity','BootstrapSql','SqlBootstrapAfter','InteractiveReady','HistoricalPrepare','HistoricalClient','ForceRollback','Upgrade','Uninstall','RestoredIdentity')
Write-SyntheticVmSteps $boot $bootEvidence $bootNames
Write-SyntheticFinalClean $boot $bootEvidence
Assert-WareProVmEvidence $boot $commit '1.2.1' $hash $oldHash $vmId 123 99 NotSigned -EvidenceRoot $vmFixture -FirstReleaseBootstrap -PreviousBaselineCommit $commit
# Validate immutable historical provenance independently of the large positive bootstrap lifecycle fixture.
$originalCompilerManifest=Get-Content -LiteralPath $fakeManifest -Raw|ConvertFrom-Json
Assert-WareProHistoricalCompilerApp $originalCompilerManifest $compiler
foreach($mutation in 'wrongOriginalPE','replacedOriginalRuntime','droppedOriginalApp','wrongCompilerPath'){
    $bad=Copy-Object $originalCompilerManifest
    switch($mutation){
        'wrongOriginalPE'{($bad.app.files|Where-Object file -ceq 'WarePro.exe').sha256='1'*64}
        'replacedOriginalRuntime'{($bad.app.files|Where-Object file -ceq 'coreclr.dll').sha256='4'*64}
        'droppedOriginalApp'{$bad.app.files=@($bad.app.files|Select-Object -Skip 1);$bad.app.count=$bad.app.files.Count}
        'wrongCompilerPath'{$bad.app.files[0].file='invented-original.dll'}
    }
    Reject {Assert-WareProHistoricalCompilerApp $bad $compiler} "immutable original source $mutation"
}
# Synthetic auto-mode proof must cover each actual SQL 3010 reboot and bind cleanup to full InteractiveReady boot.
$auto=Copy-Object $boot;$auto.qaAutologonAllowed=$true;$auto.autologonChecks=@()
foreach($stage in 'FreshStandalone','ServerSqlBootstrap','HistoricalSqlBootstrap'){
 $nonce=[guid]::NewGuid().ToString('N');$arm=[ordered]@{status='Armed';runId=$auto.runId;nonce=$nonce;commit=$commit;guestUuid=$vmId;guest='WAREPRO-QA';offline=$true;bootUtc='2026-12-24T01:00:00.0000000Z';completedAtUtc='2026-12-24T01:00:30.0000000Z';autoLogonCount=1;lsaProtected=$true;plaintextRegistryAbsent=$true;transportDeleted=$true};$clear=[ordered]@{status='Cleared';runId=$auto.runId;nonce=$nonce;commit=$commit;guestUuid=$vmId;guest='WAREPRO-QA';offline=$true;bootUtc='2026-12-24T01:01:00.0000000Z';completedAtUtc='2026-12-24T01:01:30.0000000Z';priorBootUtc='2026-12-24T01:00:00.0000000Z';rebooted=$true;interactiveUserPresent=$true;lsaSecretAbsent=$true;plaintextRegistryAbsent=$true;autoLogonDisabled=$true;transportDeleted=$true;stateDeleted=$true}
 $armName="autologon-arm-$nonce.json";$clearName="autologon-clear-$nonce.json";$armPath=Join-Path $bootEvidence $armName;$clearPath=Join-Path $bootEvidence $clearName;$arm|ConvertTo-Json|Set-Content -LiteralPath $armPath;$clear|ConvertTo-Json|Set-Content -LiteralPath $clearPath
 $auto.autologonChecks+=@([pscustomobject]@{stage=$stage;nonce=$nonce;armReceipt=$armName;armSha256=(Get-FileHash -LiteralPath $armPath).Hash.ToLowerInvariant();clearReceipt=$clearName;clearSha256=(Get-FileHash -LiteralPath $clearPath).Hash.ToLowerInvariant()})
}
function AssertSyntheticAuto($proof){Assert-WareProVmEvidence $proof $commit '1.2.1' $hash $oldHash $vmId 123 99 NotSigned -EvidenceRoot $vmFixture -FirstReleaseBootstrap -PreviousBaselineCommit $commit -AllowDisposableQaAutologon}
AssertSyntheticAuto $auto
Reject {Assert-WareProVmEvidence $auto $commit '1.2.1' $hash $oldHash $vmId 123 99 NotSigned -EvidenceRoot $vmFixture -FirstReleaseBootstrap -PreviousBaselineCommit $commit} 'autologon mode not explicitly approved'
$bad=Copy-Object $auto;$bad.autologonChecks=@($bad.autologonChecks|Select-Object -First 2);Reject {AssertSyntheticAuto $bad} 'missing actual autologon reboot cleanup'
$bad=Copy-Object $auto;$bad.autologonChecks[1].stage='FreshStandalone';Reject {AssertSyntheticAuto $bad} 'autologon wrong reboot stage'
$bad=Copy-Object $auto;$bad.autologonChecks[0].clearReceipt='../other.json';Reject {AssertSyntheticAuto $bad} 'autologon receipt path escape'
$bad=Copy-Object $auto;$bad.autologonChecks[0].clearSha256='0'*64;Reject {AssertSyntheticAuto $bad} 'autologon receipt hash mismatch'
foreach($case in @(@('arm','autoLogonCount',2),@('arm','lsaProtected',$false),@('clear','lsaSecretAbsent','true'),@('clear','stateDeleted',$false),@('clear','bootUtc','2026-12-24T01:02:00.0000000Z'),@('clear','nonce','0'*32))){
 $bad=Copy-Object $auto;$rec=$bad.autologonChecks[0];$kind=$case[0];$file=Join-Path $bootEvidence $rec.($kind+'Receipt');$original=[IO.File]::ReadAllText($file)
 try{$v=$original|ConvertFrom-Json;$v.($case[1])=$case[2];$v|ConvertTo-Json|Set-Content -LiteralPath $file;$rec.($kind+'Sha256')=(Get-FileHash -LiteralPath $file).Hash.ToLowerInvariant();Reject {AssertSyntheticAuto $bad} "autologon altered $($case[1])"}finally{[IO.File]::WriteAllText($file,$original,[Text.UTF8Encoding]::new($false))}
}
$bad=Copy-Object $boot;$bad.historicalEvidence.archiveSha256='0'*64;Reject {Assert-WareProVmEvidence $bad $commit '1.2.1' $hash $oldHash $vmId 123 99 NotSigned -EvidenceRoot $vmFixture -FirstReleaseBootstrap -PreviousBaselineCommit $commit} 'historical archive digest mismatch'
Reject {Assert-WareProVmEvidence $vm $commit '1.2.1' $hash  $oldHash $vmId 123 99 NotSigned -EvidenceRoot $vmFixture -FirstReleaseBootstrap -PreviousBaselineCommit $commit} 'standard proof cannot count as bootstrap'
Assert-WareProFeedVersion @() '1.2.1' -FirstReleaseBootstrap
Reject {Assert-WareProFeedVersion @([pscustomobject]@{tagName='v1.2.0';isDraft=$false;isPrerelease=$false}) '1.2.1' -FirstReleaseBootstrap} 'public feed prohibits bootstrap'
$bad=Copy-Object $r;$bad.manifestSigningRequired=$false;Reject {Assert-WareProPublishReceipt $bad $commit '1.2.1' $pin $hash 123} 'manifest signature policy absent'
$bad=Copy-Object $r;$bad.manifestPublicKeySha256='0'*64;Reject {Assert-WareProPublishReceipt $bad $commit '1.2.1' $pin $hash 123} 'wrong embedded pin'
$bad=Copy-Object $r;$bad.artifact.signed=$true;Reject {Assert-WareProPublishReceipt $bad $commit '1.2.1' $pin $hash 123} 'unsigned EXE falsely marked signed'
$bad=Copy-Object $vm;$bad.installerAuthenticode='Valid';Reject {Assert-WareProVmEvidence $bad $commit '1.2.1' $hash $oldHash $vmId 123 99 NotSigned -EvidenceRoot $vmFixture} 'false VM Authenticode claim'
$bad=Copy-Object $vm;$bad.artifactBytes=122;Reject {Assert-WareProVmEvidence $bad $commit '1.2.1' $hash $oldHash $vmId 123 99 NotSigned -EvidenceRoot $vmFixture} 'VM artifact byte mismatch'
# Alter a synthetic guest receipt while updating its digest; typed caller evidence must still be rejected.
$bad=Copy-Object $vm;$step=$bad.steps[1];$path=Join-Path $vmEvidence $step.receipt;$original=[IO.File]::ReadAllText($path)
try{$v=$original|ConvertFrom-Json;$v.callerSecretFileUnchanged='true';$v|ConvertTo-Json -Depth 8|Set-Content -LiteralPath $path;$step.sha256=(Get-FileHash $path).Hash.ToLowerInvariant();Reject {Assert-WareProVmEvidence $bad $commit '1.2.1' $hash $oldHash $vmId 123 99 NotSigned -EvidenceRoot $vmFixture} 'nonboolean caller input preservation'}finally{[IO.File]::WriteAllText($path,$original,[Text.UTF8Encoding]::new($false))}
$bad=Copy-Object $vm;$bad.additionalChecks.bootstrapLogin=$false;Reject {Assert-WareProVmEvidence $bad $commit '1.2.1' $hash $oldHash $vmId 123 99 NotSigned -EvidenceRoot $vmFixture} 'bootstrap actual login absent'
$bad=Copy-Object $vm;$bad.steps[3].sha256='0'*64;Reject {Assert-WareProVmEvidence $bad $commit '1.2.1' $hash $oldHash $vmId 123 99 NotSigned -EvidenceRoot $vmFixture} 'tampered guest step hash'
$bad=Copy-Object $vm;$bad.steps[1].step='Historical';Reject {Assert-WareProVmEvidence $bad $commit '1.2.1' $hash $oldHash $vmId 123 99 NotSigned -EvidenceRoot $vmFixture} 'VM step sequence mismatch'
$bad=Copy-Object $vm;$bad.evidenceDirectory='..';Reject {Assert-WareProVmEvidence $bad $commit '1.2.1' $hash $oldHash $vmId 123 99 NotSigned -EvidenceRoot $vmFixture} 'VM evidence path escape'
$bad=Copy-Object $vm;$bad.additionalChecks.finalCleanNoResidue=$false;Reject {Assert-WareProVmEvidence $bad $commit '1.2.1' $hash $oldHash $vmId 123 99 NotSigned -EvidenceRoot $vmFixture} 'final clean no-residue gate absent'
$bad=Copy-Object $vm;$bad.additionalChecks.finalCleanNoResidue='true';Reject {Assert-WareProVmEvidence $bad $commit '1.2.1' $hash $oldHash $vmId 123 99 NotSigned -EvidenceRoot $vmFixture} 'final clean flag nonboolean'
$bad=Copy-Object $vm;$bad.finalCleanVerification.receipt='../final-clean-verification.json';Reject {Assert-WareProVmEvidence $bad $commit '1.2.1' $hash $oldHash $vmId 123 99 NotSigned -EvidenceRoot $vmFixture} 'final clean evidence path escape'
$bad=Copy-Object $vm;$bad.finalCleanVerification.sha256='0'*64;Reject {Assert-WareProVmEvidence $bad $commit '1.2.1' $hash $oldHash $vmId 123 99 NotSigned -EvidenceRoot $vmFixture} 'final clean digest mismatch'
$bad=Copy-Object $vm;$bad.finalCleanVerification|Add-Member -NotePropertyName extra -NotePropertyValue 'unexpected';Reject {Assert-WareProVmEvidence $bad $commit '1.2.1' $hash $oldHash $vmId 123 99 NotSigned -EvidenceRoot $vmFixture} 'unknown final clean evidence reference'
$finalPath=Join-Path $vmEvidence 'final-clean-verification.json';$originalFinal=[IO.File]::ReadAllText($finalPath)
foreach($case in @(@('runId','0'*32),@('commit','0'*40),@('artifactSha256','0'*64),@('vmId',[guid]::NewGuid().ToString()),@('mechanism','simulation'),@('status','Pending'),@('nicDisconnected',$false),@('noAutologonConfiguration',$false),@('noAutologonLsaSecret',$false),@('noStagedQaArtifacts','true'),@('completedAtUtc','not-a-time'),@('completedAtUtc','2026-12-24T00:59:00.0000000Z'),@('completedAtUtc','2026-12-24T01:11:00.0000000Z'),@('completedAtUtc','2026-12-24T01:09:59.0000000+07:00'))){
    try{$bad=Copy-Object $vm;$v=$originalFinal|ConvertFrom-Json;$v.($case[0])=$case[1];$v|ConvertTo-Json -Depth 6|Set-Content -LiteralPath $finalPath;$bad.finalCleanVerification.sha256=(Get-FileHash -LiteralPath $finalPath).Hash.ToLowerInvariant();Reject {Assert-WareProVmEvidence $bad $commit '1.2.1' $hash $oldHash $vmId 123 99 NotSigned -EvidenceRoot $vmFixture} "altered final clean $($case[0])"}finally{[IO.File]::WriteAllText($finalPath,$originalFinal,[Text.UTF8Encoding]::new($false))}
}
foreach($mutation in 'unknown','duplicate','missing'){
    try{$bad=Copy-Object $vm;$v=$originalFinal|ConvertFrom-Json;switch($mutation){'unknown'{$v|Add-Member -NotePropertyName unexpected -NotePropertyValue $true;$json=$v|ConvertTo-Json -Depth 6};'duplicate'{$json=$originalFinal -replace '"identityVerified"\s*:\s*true','"identityVerified": true, "identityVerified": true'};'missing'{$v.PSObject.Properties.Remove('noSqlExpress');$json=$v|ConvertTo-Json -Depth 6}};$json|Set-Content -LiteralPath $finalPath;$bad.finalCleanVerification.sha256=(Get-FileHash -LiteralPath $finalPath).Hash.ToLowerInvariant();Reject {Assert-WareProVmEvidence $bad $commit '1.2.1' $hash $oldHash $vmId 123 99 NotSigned -EvidenceRoot $vmFixture} "$mutation final clean field"}finally{[IO.File]::WriteAllText($finalPath,$originalFinal,[Text.UTF8Encoding]::new($false))}
}
if($IsWindows){
    $bad=Copy-Object $vm;$bad.runId=[guid]::NewGuid().ToString('N');$bad.evidenceDirectory='vm-evidence-'+$bad.runId;$junction=Join-Path $vmFixture $bad.evidenceDirectory
    $null=New-Item -ItemType Junction -Path $junction -Target $vmEvidence -ErrorAction Stop
    try{Reject {Assert-WareProVmEvidence $bad $commit '1.2.1' $hash $oldHash $vmId 123 99 NotSigned -EvidenceRoot $vmFixture} 'reparse point final VM evidence directory'}finally{Remove-Item -LiteralPath $junction -Force}
}
# An actual Windows reboot alone is insufficient: original helper and existing target readiness must both be proven.
foreach($mutation in 'service-stopped','target-recovering','master-unready','target-query-unready','wrong-version','bad-timeout','wrong-boot','helper-failure','observations-mismatch'){
 $bad=Copy-Object $vm;$step=@($bad.steps|Where-Object step -ceq 'RebootProof')[0];$file=Join-Path $vmEvidence $step.receipt;$original=[IO.File]::ReadAllText($file)
 try{$v=$original|ConvertFrom-Json;switch($mutation){
  'service-stopped'{$v.rebootSqlReadiness.final.serviceState='Stopped'}
  'target-recovering'{$v.rebootSqlReadiness.final.targetState='RECOVERING'}
  'master-unready'{$v.rebootSqlReadiness.final.masterReady='true'}
  'target-query-unready'{$v.rebootSqlReadiness.final.targetReady=$false}
  'wrong-version'{$v.rebootSqlReadiness.final.sqlVersion='15.0 Express Edition'}
  'bad-timeout'{$v.rebootSqlReadiness.elapsedSeconds=481}
  'wrong-boot'{$v.bootUtc=$v.priorBootUtc}
  'helper-failure'{$v.installedHelperConnectionExit=22}
  'observations-mismatch'{$v.rebootSqlReadiness.attemptCount=2}
 };$v|ConvertTo-Json -Depth 10|Set-Content -LiteralPath $file;$step.sha256=(Get-FileHash -LiteralPath $file).Hash.ToLowerInvariant();Reject {Assert-WareProVmEvidence $bad $commit '1.2.1' $hash $oldHash $vmId 123 99 NotSigned -EvidenceRoot $vmFixture} "reboot SQL readiness $mutation"}finally{[IO.File]::WriteAllText($file,$original,[Text.UTF8Encoding]::new($false))}
}
$resolvedFixture=(Resolve-Path -LiteralPath $vmFixture).Path
if([IO.Path]::GetFileName($resolvedFixture) -match '^warepro-vm-fixture-[a-f0-9]{32}$' -and $resolvedFixture.StartsWith([IO.Path]::GetFullPath($env:TEMP).TrimEnd('\')+'\',[StringComparison]::OrdinalIgnoreCase)){Remove-Item -LiteralPath $resolvedFixture -Recurse -Force}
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
