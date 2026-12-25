Set-StrictMode -Version Latest
. "$PSScriptRoot/ManifestSigning.ps1"
. "$PSScriptRoot/VmQaAutologon.ps1"
. "$PSScriptRoot/VmSqlReadiness.ps1"
. "$PSScriptRoot/WareProPayloadTree.ps1"
. "$PSScriptRoot/RollbackEvidence.ps1"

# Query the actual engine. Official Inno 6.7.3 ISCC can report PE FileVersion 0.0.0.0.
# Reject untrusted executable components before executing ISCC.
function Get-WareProInnoEngineVersion {
    param([Parameter(Mandatory)][string]$Output)
    $matches=[regex]::Matches($Output,'(?m)^Compiler engine version: Inno Setup (?<version>\d+\.\d+\.\d+(?:\.\d+)?)\s*$')
    if($matches.Count -ne 1){throw 'Cannot determine the Inno Setup compiler engine version.'}
    $value=[version]$matches[0].Groups['version'].Value
    if($value -lt [version]'6.5.0'){throw 'Inno Setup compiler engine 6.5 or newer is required.'}
    return $value
}
function Test-WareProInnoCompiler {
    param([Parameter(Mandatory)][string]$IsccPath,[Parameter(Mandatory)][string]$EvidenceDirectory)
    $iscc=(Resolve-Path -LiteralPath $IsccPath).Path
    if([IO.Path]::GetFileName($iscc) -ine 'ISCC.exe'){throw 'Expected ISCC.exe.'}
    $dir=[IO.Path]::GetDirectoryName($iscc)
    $binaries=@()
    $compilerPublisher=$null
    foreach($name in 'ISCC.exe','ISCmplr.dll','ISPP.dll'){
        $path=Join-Path $dir $name
        if(!(Test-Path -LiteralPath $path -PathType Leaf)){throw "Inno Setup component absent: $name"}
        $signature=Get-AuthenticodeSignature -LiteralPath $path
        if($signature.Status -ne 'Valid' -or !$signature.SignerCertificate){throw "Inno Setup component signature did not verify: $name"}
        $publisher=$signature.SignerCertificate.GetNameInfo([Security.Cryptography.X509Certificates.X509NameType]::SimpleName,$false)
        if($publisher -notin @('Pyrsys B.V.','Jordan Russell')){throw "Unexpected Inno Setup publisher: $publisher"}
        if($null -eq $compilerPublisher){$compilerPublisher=$publisher}
        elseif($publisher -cne $compilerPublisher){throw 'Inno Setup components do not have the same publisher.'}
        $binaries+=@([ordered]@{file=$name;publisher=$publisher;sha256=(Get-FileHash -LiteralPath $path -Algorithm SHA256).Hash.ToLowerInvariant()})
    }
    [IO.Directory]::CreateDirectory($EvidenceDirectory)|Out-Null
    $probe=Join-Path $EvidenceDirectory 'inno-compiler-probe.iss'
    $log=Join-Path $EvidenceDirectory 'inno-compiler-probe.log'
    @('#if VER < EncodeVer(6,5,0,0)',
      '  #error Inno Setup 6.5 or newer is required.',
      '#endif',
      '[Setup]',
      'AppName=WarePro compiler probe',
      'AppVersion=1',
      'DefaultDirName={tmp}\WareProCompilerProbe',
      'PrivilegesRequired=lowest',
      'Output=no'
    ) | Set-Content -LiteralPath $probe -Encoding utf8
    $output=@(& $iscc /O- $probe 2>&1)
    $exit=$LASTEXITCODE
    $text=$output -join [Environment]::NewLine
    $text|Set-Content -LiteralPath $log -Encoding utf8
    if($exit -ne 0){throw "Inno Setup compiler probe failed (exit=$exit). See inno-compiler-probe.log."}
    if($text -notmatch '(?m)Output was disabled\.'){throw 'The Inno Setup probe did not verify that output was disabled.'}
    $version=Get-WareProInnoEngineVersion $text
    return [ordered]@{compilerVersion=$version.ToString();publisher=$compilerPublisher;signature='Valid';binaries=$binaries;probeLog=[IO.Path]::GetFileName($log);probeLogSha256=(Get-FileHash -LiteralPath $log).Hash.ToLowerInvariant();nonCommercialLabel=($text -match '(?m)^Non-commercial use only\s*$')}
}

function Save-WareProReceipt {
    param([System.Collections.IDictionary]$Receipt,[string]$Path)
    $tmp="$Path.new"
    $Receipt | ConvertTo-Json -Depth 16 | Set-Content -LiteralPath $tmp -Encoding utf8
    Move-Item -LiteralPath $tmp -Destination $Path -Force
}
function Stop-WareProBlocked { param([string]$Reason) throw [System.InvalidOperationException]::new("BLOCKED: $Reason") }
function Invoke-WareProStages {
    param([System.Collections.IDictionary]$Actions,[System.Collections.IDictionary]$Receipt,[string]$ReceiptPath,[string]$Through='G5')
    $halt=$false
    foreach($name in @('G0','G1','G2','G3','G4','G5')){
        $step=[ordered]@{status='NotRun';durationSeconds=0;reason=$null;evidence=@()}
        $Receipt.stages[$name]=$step
        if($halt){$step.reason='Previous stage did not complete, or requested stop';continue}
        $sw=[Diagnostics.Stopwatch]::StartNew()
        try {
            if(!$Actions.Contains($name)){ Stop-WareProBlocked "Stage action is not configured." }
            & $Actions[$name] | ForEach-Object { $step.evidence+=@($_) }
            $step.status='Passed'
        } catch {
            $message=$_.Exception.Message
            if($message.StartsWith('BLOCKED: ')){ $step.status='Blocked';$step.reason=$message.Substring(9) }
            else {$step.status='Failed';$step.reason='See stage-specific evidence/log. '+$message}
            $halt=$true
        } finally {
            $sw.Stop(); $step.durationSeconds=[math]::Round($sw.Elapsed.TotalSeconds,3)
            Save-WareProReceipt $Receipt $ReceiptPath
        }
        if($name -eq $Through){$halt=$true}
    }
    $Receipt.complete=(@($Receipt.stages.Values | Where-Object status -ne 'Passed').Count -eq 0)
    # Even all gates passing never publishes a product. Separate owner approval is mandatory.
    $Receipt.published=$false
    Save-WareProReceipt $Receipt $ReceiptPath
    return $Receipt
}
function Read-WareProTrx {
    param([string]$Path,[int]$Minimum,[switch]$PermitSkips)
    if(!(Test-Path -LiteralPath $Path)){throw "Missing TRX: $([IO.Path]::GetFileName($Path))"}
    [xml]$doc=Get-Content -LiteralPath $Path -Raw
    $c=$doc.TestRun.ResultSummary.Counters
    $total=[int]$c.total; $passed=[int]$c.passed; $failed=[int]$c.failed; $skipped=$total-$passed-$failed
    if($total -lt $Minimum -or $passed -lt $Minimum -or $failed -ne 0 -or (!$PermitSkips -and $skipped -ne 0)){throw "Unexpected TRX totals: total=$total passed=$passed failed=$failed skipped=$skipped"}
    return [ordered]@{log=[IO.Path]::GetFileName($Path);total=$total;passed=$passed;failed=$failed;skipped=$skipped;sha256=(Get-FileHash -LiteralPath $Path).Hash.ToLowerInvariant()}
}
function Get-WareProAssemblyPublisherPin {
    param([string]$Path)
    if(!('WareProReleaseMetadata' -as [type])){
        Add-Type -TypeDefinition @"
using System;
using System.IO;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
public static class WareProReleaseMetadata {
    public static string PublisherPin(string path) {
        using (var stream = File.OpenRead(path))
        using (var pe = new PEReader(stream)) {
            var reader = pe.GetMetadataReader();
            string pin = null; int found = 0;
            foreach (var handle in reader.GetAssemblyDefinition().GetCustomAttributes()) {
                var attr=reader.GetCustomAttribute(handle);
                if (attr.Constructor.Kind != HandleKind.MemberReference) continue;
                var member=reader.GetMemberReference((MemberReferenceHandle)attr.Constructor);
                if (member.Parent.Kind != HandleKind.TypeReference) continue;
                var type=reader.GetTypeReference((TypeReferenceHandle)member.Parent);
                if(reader.GetString(type.Namespace)!="System.Reflection" || reader.GetString(type.Name)!="AssemblyMetadataAttribute") continue;
                var blob=reader.GetBlobReader(attr.Value);
                if(blob.ReadUInt16()!=1) throw new InvalidDataException("Invalid assembly metadata.");
                var key=blob.ReadSerializedString(); var value=blob.ReadSerializedString();
                if(key=="WareProPublisherThumbprint"){found++;pin=value;}
            }
            if(found!=1 || pin==null) throw new InvalidDataException("Publisher pin metadata absent or duplicated.");
            return pin;
        }
    }
}
"@
    }
    return [WareProReleaseMetadata]::PublisherPin((Resolve-Path -LiteralPath $Path).Path)
}
function Assert-WareProHistoricalFixtureEvidence {
    param($Proof,[string]$Directory,[string]$EvidenceRoot,[string]$PreviousBaselineCommit,[string]$PreviousHash,[long]$PreviousArtifactBytes)
    if($Proof.historicalProvisioning -cne 'verified-historical-helper-plus-actual-client'){throw 'Historical app-only fixture provenance missing.'}
    $h=$Proof.historicalEvidence
    $files=[ordered]@{'historical-baseline-receipt.json'=$h.receiptSha256;'historical-helper-manifest.json'=$h.manifestSha256;'historical-compile-unsigned.log'=$h.compilerLogSha256;'historical-helper.zip'=$h.archiveSha256}
    foreach($pair in $files.GetEnumerator()){
        $path=Join-Path $Directory $pair.Key
        if($pair.Value -cnotmatch '^[a-f0-9]{64}$' -or !(Test-Path -LiteralPath $path -PathType Leaf) -or ((Get-Item -LiteralPath $path).Attributes -band [IO.FileAttributes]::ReparsePoint) -or (Get-FileHash -LiteralPath $path).Hash.ToLowerInvariant() -cne $pair.Value){throw "Historical evidence hash invalid: $($pair.Key)"}
    }
    $baselinePath=Join-Path $EvidenceRoot 'bootstrap-baseline-receipt.json'
    if((Get-FileHash -LiteralPath $baselinePath).Hash.ToLowerInvariant() -cne $h.receiptSha256){throw 'Historical receipt differs from approved baseline receipt.'}
    $old=Get-Content -LiteralPath $baselinePath -Raw|ConvertFrom-Json
    if($old.sourceCommit -cne $PreviousBaselineCommit -or $old.artifactSha256 -cne $PreviousHash -or $old.artifactBytes -ne $PreviousArtifactBytes -or $old.version -cne '1.2.0'){throw 'Historical fixture baseline identity mismatch.'}
    $log=@($old.evidence | Where-Object {$_.PSObject.Properties['file'] -and $_.file -ceq 'compile-unsigned.log'})
    if($log.Count -ne 1 -or $log[0].sha256 -cne $h.compilerLogSha256){throw 'Historical compiler log not bound to original baseline receipt.'}
    $manifest=Get-Content -LiteralPath (Join-Path $Directory 'historical-helper-manifest.json') -Raw|ConvertFrom-Json
    $rows=@($manifest.helper.files)
    if($rows.Count -le 0 -or $manifest.helper.count -ne $rows.Count -or $rows.Count -ne $h.helperFileCount -or $manifest.helper.bytes -ne $h.helperBytes -or @($manifest.helper.missingCompilerInput).Count){throw 'Historical helper manifest count/bytes invalid.'}
    $archivePath=Join-Path $Directory 'historical-helper.zip'
    if((Get-Item -LiteralPath $archivePath).Length -ne $h.archiveBytes){throw 'Historical helper archive length differs.'}
    $zip=[IO.Compression.ZipFile]::OpenRead($archivePath)
    try{
        $entries=@{};foreach($entry in $zip.Entries){if(!$entry.Name){continue};$entryName=$entry.FullName.Replace('\','/');if($entryName -match '(^/|(^|/)\.\.(/|$)|:)' -or $entries.ContainsKey($entryName)){throw 'Unsafe or duplicate historical archive path.'};$entries[$entryName]=$entry}
        if($entries.Count -ne $rows.Count){throw 'Historical archive file count differs.'}
        $sum=[long]0;$seen=@{};$helperFound=$false
        foreach($row in $rows){
            $name=([string]$row.file).Replace('\','/')
            if(!$name -or $name -match '(^/|(^|/)\.\.(/|$)|:)' -or $seen.ContainsKey($name) -or !$entries.ContainsKey($name) -or $row.compilerLogInput -isnot [bool] -or !$row.compilerLogInput -or $row.sha256 -cnotmatch '^[a-f0-9]{64}$'){throw 'Invalid historical manifest/archive input.'}
            $seen[$name]=$true;$entry=$entries[$name];if($entry.Length -ne [long]$row.bytes){throw 'Historical archive entry length differs.'};$sum += $entry.Length
            $stream=$entry.Open();try{$actual=[Convert]::ToHexString([Security.Cryptography.SHA256]::HashData($stream)).ToLowerInvariant()}finally{$stream.Dispose()}
            if($actual -cne $row.sha256){throw 'Historical archive content differs.'}
            if($name -ceq 'WarePro.SetupHelper.exe'){$helperFound=$actual -ceq $h.setupHelperSha256}
        }
        if(!$helperFound -or $sum -ne $h.helperBytes){throw 'Historical helper identity or size differs.'}
    }finally{$zip.Dispose()}
    return $h
}
function Convert-WareProUtcProofTimestamp($Value,[string]$Label) {
    if($Value -is [datetime]){if($Value.Kind -ne [DateTimeKind]::Utc){throw "$Label must be UTC."};return [datetimeoffset]$Value}
    if($Value -is [datetimeoffset]){if($Value.Offset -ne [timespan]::Zero){throw "$Label must be UTC."};return $Value}
    $stamp=[datetimeoffset]::MinValue
    if($Value -isnot [string] -or ![datetimeoffset]::TryParseExact($Value,'o',[Globalization.CultureInfo]::InvariantCulture,[Globalization.DateTimeStyles]::None,[ref]$stamp) -or $stamp.Offset -ne [timespan]::Zero){throw "$Label must be an exact UTC proof timestamp."}
    return $stamp
}
function Assert-WareProFinalCleanEvidence($Proof,[string]$Directory,[string]$Commit,[string]$Hash,[string]$VmId) {
    if($Proof.additionalChecks.finalCleanNoResidue -isnot [bool] -or !$Proof.additionalChecks.finalCleanNoResidue){throw 'Actual final clean/no-residue check missing.'}
    $ref=$Proof.finalCleanVerification;$name='final-clean-verification.json'
    if($null -eq $ref -or $ref -isnot [pscustomobject] -or @($ref.PSObject.Properties).Count -ne 2 -or @($ref.PSObject.Properties.Name) -cnotcontains 'receipt' -or @($ref.PSObject.Properties.Name) -cnotcontains 'sha256' -or $ref.receipt -isnot [string] -or $ref.receipt -cne $name -or $ref.sha256 -isnot [string] -or $ref.sha256 -cnotmatch '^[a-f0-9]{64}$'){throw 'Final clean evidence reference invalid.'}
    $root=(Resolve-Path -LiteralPath $Directory).Path
    if((Get-Item -LiteralPath $root).Attributes -band [IO.FileAttributes]::ReparsePoint){throw 'Final clean evidence directory must not be a reparse point.'}
    $file=Join-Path $root $name
    if(!(Test-Path -LiteralPath $file -PathType Leaf) -or ((Get-Item -LiteralPath $file).Attributes -band [IO.FileAttributes]::ReparsePoint) -or (Get-FileHash -LiteralPath $file).Hash.ToLowerInvariant() -cne $ref.sha256){throw 'Final clean evidence missing, redirected, or digest mismatch.'}
    # Parse the exact known JSON schema without coercing timestamps/booleans or silently accepting duplicate keys.
    $knownStrings=@('status','runId','commit','artifactSha256','vmId','mechanism','completedAtUtc')
    $knownBooleans=@('identityVerified','nicDisconnected','noWareProApp','noWareProConfig','noSqlExpress','noStagedQaArtifacts','noPendingInstaller','noAutologonConfiguration','noAutologonLsaSecret')
    $fields=[Collections.Generic.Dictionary[string,object]]::new([StringComparer]::Ordinal);$doc=$null
    try{
        $doc=[System.Text.Json.JsonDocument]::Parse([IO.File]::ReadAllText($file))
        if($doc.RootElement.ValueKind -ne [System.Text.Json.JsonValueKind]::Object){throw 'Expected final clean object.'}
        foreach($p in $doc.RootElement.EnumerateObject()){
            if($fields.ContainsKey($p.Name)){throw 'Duplicate final clean field.'}
            if($p.Name -cin $knownStrings){if($p.Value.ValueKind -ne [System.Text.Json.JsonValueKind]::String){throw 'Final clean string type invalid.'};$fields.Add($p.Name,$p.Value.GetString())}
            elseif($p.Name -cin $knownBooleans){if($p.Value.ValueKind -ne [System.Text.Json.JsonValueKind]::True){throw 'Final clean typed true proof required.'};$fields.Add($p.Name,$true)}
            else{throw 'Unknown final clean evidence field.'}
        }
    }finally{if($doc){$doc.Dispose()}}
    if($fields.Count -ne ($knownStrings.Count+$knownBooleans.Count) -or $fields['status'] -cne 'Passed' -or $fields['runId'] -cne $Proof.runId -or $fields['commit'] -cne $Commit -or $fields['artifactSha256'] -cne $Hash -or $fields['vmId'] -ine $VmId -or $fields['mechanism'] -cne 'authenticated-read-only-guest-exit-code'){throw 'Final clean guest receipt identity differs.'}
    $start=Convert-WareProUtcProofTimestamp $Proof.startedAtUtc 'VM proof start';$finish=Convert-WareProUtcProofTimestamp $Proof.completedAtUtc 'VM proof finish';$actual=Convert-WareProUtcProofTimestamp $fields['completedAtUtc'] 'Final clean receipt completion'
    if($finish -lt $start -or $actual -lt $start -or $actual -gt $finish){throw 'Final clean evidence timestamp outside this VM run.'}
}
function Assert-WareProVmAutologonEvidence($Proof,[string]$Directory,$Expected,[string]$VmId,[string]$AltGuid,[string]$Commit,[switch]$AllowDisposableQaAutologon){
 if($Proof.qaAutologonAllowed -isnot [bool] -or $Proof.qaAutologonAllowed -ne [bool]$AllowDisposableQaAutologon){throw 'QA autologon evidence mode does not match explicit opt-in.'}
 $records=@($Proof.autologonChecks)
 if(!$AllowDisposableQaAutologon){if($records.Count -ne 0){throw 'Unapproved QA autologon evidence.'};return}
 if($records.Count -ne $Expected.Count){throw 'QA autologon evidence count does not match actual reboot requirements.'}
 $seen=[Collections.Generic.HashSet[string]]::new([StringComparer]::Ordinal)
 for($i=0;$i -lt $Expected.Count;$i++){
  $record=$records[$i];$want=$Expected[$i];$keys=@('stage','nonce','armReceipt','armSha256','clearReceipt','clearSha256')
  if($record -isnot [pscustomobject] -or @($record.PSObject.Properties.Name).Count -ne $keys.Count -or @($record.PSObject.Properties.Name|Where-Object {$_ -cnotin $keys}).Count -or $record.stage -cne $want.stage -or $record.nonce -isnot [string] -or $record.nonce -cnotmatch '^[a-f0-9]{32}$' -or !$seen.Add($record.nonce)){throw 'QA autologon stage/nonce evidence invalid.'}
  $receipts=@{};foreach($kind in 'arm','clear'){
   $name="autologon-$kind-$($record.nonce).json";$nameField=$kind+'Receipt';$hashField=$kind+'Sha256';$file=Join-Path $Directory $name
   if($record.$nameField -cne $name -or $record.$hashField -isnot [string] -or $record.$hashField -cnotmatch '^[a-f0-9]{64}$' -or !(Test-Path -LiteralPath $file -PathType Leaf) -or ((Get-Item -LiteralPath $file).Attributes -band [IO.FileAttributes]::ReparsePoint) -or (Get-FileHash -LiteralPath $file).Hash.ToLowerInvariant() -cne $record.$hashField){throw 'QA autologon receipt path or digest invalid.'}
   # Reject duplicate JSON fields before PowerShell property coercion.
   $text=[IO.File]::ReadAllText($file);$doc=[System.Text.Json.JsonDocument]::Parse($text);try{$fields=[Collections.Generic.HashSet[string]]::new([StringComparer]::Ordinal);if($doc.RootElement.ValueKind -ne [System.Text.Json.JsonValueKind]::Object){throw 'Invalid QA autologon evidence JSON'};foreach($prop in $doc.RootElement.EnumerateObject()){if(!$fields.Add($prop.Name)){throw 'Duplicate QA autologon evidence field'}}}finally{$doc.Dispose()}
   $receipts[$kind]=$text|ConvertFrom-Json
  }
  Assert-WareProQaAutologonArm $receipts.arm $record.nonce $Proof.runId $Commit $VmId $AltGuid
  Assert-WareProQaAutologonClear $receipts.clear $receipts.arm $record.nonce $Proof.runId $Commit $VmId $AltGuid
  if([datetimeoffset]$receipts.clear.bootUtc -ne [datetimeoffset]$want.bootUtc){throw 'QA autologon cleanup does not match full InteractiveReady actual boot.'}
  $start=Convert-WareProUtcProofTimestamp $Proof.startedAtUtc 'VM proof start';$finish=Convert-WareProUtcProofTimestamp $Proof.completedAtUtc 'VM proof finish';$armed=Convert-WareProUtcProofTimestamp $receipts.arm.completedAtUtc 'QA armed receipt';$cleared=Convert-WareProUtcProofTimestamp $receipts.clear.completedAtUtc 'QA cleared receipt';if($armed -lt $start -or $cleared -lt $armed -or $cleared -gt $finish){throw 'QA autologon receipts outside this VM run.'}
 }
}
function Assert-WareProRebootSqlReadiness($Receipt){
    $r=$Receipt.rebootSqlReadiness
    if($null -eq $r -or $r.status -cne 'Passed' -or $r.reason -isnot [string] -or [string]::IsNullOrWhiteSpace($r.reason) -or $r.timeoutSeconds -ne 480 -or ($r.elapsedSeconds -isnot [long] -and $r.elapsedSeconds -isnot [int]) -or $r.elapsedSeconds -lt 0 -or $r.elapsedSeconds -gt 480 -or ($r.attemptCount -isnot [long] -and $r.attemptCount -isnot [int]) -or $r.attemptCount -lt 1 -or @($r.observations).Count -ne $r.attemptCount){throw 'Bounded post-reboot SQL readiness receipt missing or invalid.'}
    if(($Receipt.installedHelperConnectionExit -isnot [int] -and $Receipt.installedHelperConnectionExit -isnot [long]) -or $Receipt.installedHelperConnectionExit -ne 0){throw 'Exact installed app-only helper connection not proven after SQL readiness.'}
    $previous=Convert-WareProUtcProofTimestamp $Receipt.priorBootUtc 'Previous VM boot';$boot=Convert-WareProUtcProofTimestamp $Receipt.bootUtc 'Actual reboot';$start=Convert-WareProUtcProofTimestamp $r.startedAtUtc 'SQL readiness start';$finish=Convert-WareProUtcProofTimestamp $r.completedAtUtc 'SQL readiness finish';$receiptFinish=Convert-WareProUtcProofTimestamp $Receipt.completedAtUtc 'Reboot proof finish'
    if($boot -le $previous -or $start -lt $boot -or $finish -lt $start -or $receiptFinish -lt $finish){throw 'Post-reboot SQL readiness timestamps invalid.'}
    $last=$null;$lastTime=$start
    for($i=0;$i -lt $r.attemptCount;$i++){
        $o=$r.observations[$i];$a=Convert-WareProUtcProofTimestamp $o.startedAtUtc 'SQL readiness observation start';$b=Convert-WareProUtcProofTimestamp $o.completedAtUtc 'SQL readiness observation finish';if($a -lt $lastTime -or $b -lt $a -or $b -gt $finish){throw 'SQL readiness observation timestamp invalid.'};$lastTime=$b
        if($i -lt $r.attemptCount-1 -and $o.status -cne 'Pending'){throw 'Earlier SQL readiness observation must be pending.'};$last=$o
    }
    if(!(Test-WareProExistingDatabaseReady $last) -or !(Test-WareProExistingDatabaseReady $r.final) -or ($last|ConvertTo-Json -Depth 8 -Compress) -cne ($r.final|ConvertTo-Json -Depth 8 -Compress)){throw 'Actual existing SQL service/version/master/ONLINE target/catalog readiness not proven.'}
}
function Assert-WareProVmEvidence {
    param($Proof,[string]$Commit,[string]$Version,[string]$Hash,[string]$PreviousHash,[string]$VmId,[long]$ArtifactBytes,[long]$PreviousArtifactBytes,[string]$InstallerAuthenticode,[switch]$FirstReleaseBootstrap,[string]$PreviousBaselineCommit,[switch]$AllowDisposableQaAutologon,[Parameter(Mandatory)][string]$EvidenceRoot,[ValidateRange(1,65535)][int]$PreviousSchema=12)
    if($Proof.status -cne 'Passed' -or $Proof.commit -cne $Commit -or $Proof.version -cne $Version -or
       $Proof.artifactSha256 -cne $Hash -or $Proof.previousInstallerSha256 -cne $PreviousHash -or
       $Proof.vmId -ine $VmId -or $Proof.artifactBytes -ne $ArtifactBytes -or $Proof.previousInstallerBytes -ne $PreviousArtifactBytes -or
       $Proof.checkpointName -cne 'WarePro-QA-Clean-NoAutologon' -or $Proof.installerAuthenticode -cne $InstallerAuthenticode -or ($Proof.actualWindowsGuest -isnot [bool] -or !$Proof.actualWindowsGuest) -or ($Proof.checkpointRestored -isnot [bool] -or !$Proof.checkpointRestored)){
        throw 'VM evidence identity, isolation or rollback checkpoint does not match candidate.'
    }
    if($Proof.bootstrap -isnot [bool] -or $Proof.bootstrap -ne [bool]$FirstReleaseBootstrap){throw 'VM proof bootstrap mode mismatch.'}
    if($FirstReleaseBootstrap -and $Proof.previousBaselineCommit -cne $PreviousBaselineCommit){throw 'VM proof does not match approved bootstrap source commit.'}
    foreach($name in 'freshFull','serverRole','standaloneRole','reboot','appOnly','upgradeFromPrevious','forcedUpgradeRollback','uninstall','databaseIntegrity','artifactIntegrityAndVersion','credentialsNotLeaked'){
        if($Proof.tests.$name -isnot [bool] -or !$Proof.tests.$name){throw "Missing passed Windows VM test: $name"}
    }
    if($Proof.additionalChecks.bootstrapLogin -isnot [bool] -or !$Proof.additionalChecks.bootstrapLogin){throw 'Actual bootstrap authentication challenge not proven.'}
    # Every claimed lifecycle step is backed by a distinct hash-bound guest receipt.
    if($Proof.runId -cnotmatch '^[a-f0-9]{32}$' -or $Proof.evidenceDirectory -cne ('vm-evidence-'+$Proof.runId)){throw 'Missing safe VM evidence directory.'}
    $evidenceRootPath=(Resolve-Path -LiteralPath $EvidenceRoot).Path
    if((Get-Item -LiteralPath $evidenceRootPath).Attributes -band [IO.FileAttributes]::ReparsePoint){throw 'VM evidence root must not be a reparse point.'}
    $directory=Join-Path $evidenceRootPath $Proof.evidenceDirectory
    if(!(Test-Path -LiteralPath $directory -PathType Container)){throw 'VM evidence directory missing.'}
    if((Get-Item -LiteralPath $directory).Attributes -band [IO.FileAttributes]::ReparsePoint){throw 'VM evidence directory must not be a reparse point.'}
    Assert-WareProFinalCleanEvidence $Proof $directory $Commit $Hash $VmId
    $historicalProof=$null
    if($FirstReleaseBootstrap){$historicalProof=Assert-WareProHistoricalFixtureEvidence $Proof $directory $EvidenceRoot $PreviousBaselineCommit $PreviousHash $PreviousArtifactBytes}
    $steps=@($Proof.steps)
    $expected=[Collections.Generic.List[string]]::new()
    function AppendSteps([string[]]$names){foreach($n in $names){$expected.Add($n)}}
    function NextIs([string]$name){$steps.Count -gt $expected.Count -and $steps[$expected.Count].step -ceq $name}
    AppendSteps @('Identity','FreshStandalone')
    $hasResume=NextIs 'InteractiveReady'
    if($hasResume){AppendSteps @('InteractiveReady','ResumeStandalone')}
    AppendSteps @('Uninstall','Client','CaptureBoot','RebootProof','Identity','BootstrapSql')
    if(NextIs 'SqlBootstrapAfter'){AppendSteps @('SqlBootstrapAfter')}
    AppendSteps @('InteractiveReady','FreshServer','Identity','BootstrapSql')
    if(NextIs 'SqlBootstrapAfter'){AppendSteps @('SqlBootstrapAfter')}
    AppendSteps @('InteractiveReady')
    if($FirstReleaseBootstrap){AppendSteps @('HistoricalPrepare','HistoricalClient')}else{AppendSteps @('Historical')}
    AppendSteps @('ForceRollback','Upgrade','Uninstall','RestoredIdentity')
    if($steps.Count -ne $expected.Count){throw 'VM lifecycle step count differs.'}
    $actualGuid=[guid]$VmId
    $hex=[Convert]::ToHexString($actualGuid.ToByteArray()).ToLowerInvariant()
    $altGuid=$hex.Substring(0,8)+'-'+$hex.Substring(8,4)+'-'+$hex.Substring(12,4)+'-'+$hex.Substring(16,4)+'-'+$hex.Substring(20,12)
    if($Proof.vmAlternativeId -ine $altGuid -or ($Proof.guestUuid -ine $VmId -and $Proof.guestUuid -ine $altGuid)){throw 'VM UUID representation differs.'}
    $candidateSchema=[int](Get-Content -LiteralPath (Join-Path $PSScriptRoot '../release-policy.json') -Raw|ConvertFrom-Json).maximumSchemaVersion
    $verifiedUpgrade=$null
    $oldInstalled=$null;$treeAnchor=$null;$unknownHash=$null;$legacyTree=$null
    $g4Input=Get-WareProG4PayloadEvidence $EvidenceRoot $Version
    if($historicalProof){
        $legacyFile=Join-Path $directory 'historical-helper-manifest.json';Assert-WareProStrictEvidenceJson $legacyFile
        $legacyTree=Get-Content -LiteralPath $legacyFile -Raw|ConvertFrom-Json
        Assert-WareProHistoricalCompilerApp $legacyTree (Join-Path $directory 'historical-compile-unsigned.log')
    }
    $expectedAutologon=[Collections.Generic.List[object]]::new();$offlineBootstrapNumber=0
    for($i=0;$i -lt $expected.Count;$i++){
        $step=$steps[$i];$name=$expected[$i];if($name -ceq 'BootstrapSql'){$offlineBootstrapNumber++};$guestStep=if($name -ceq 'RestoredIdentity'){'Identity'}else{$name}
        $filename='{0:D2}-{1}.json' -f ($i+1),$guestStep
        if($step.step -cne $name -or $step.guestStep -cne $guestStep -or $step.receipt -cne $filename -or $step.sha256 -cnotmatch '^[a-f0-9]{64}$'){throw "VM step mismatch: $name"}
        $path=Join-Path $directory $filename
        if(!(Test-Path -LiteralPath $path -PathType Leaf) -or ((Get-Item -LiteralPath $path).Attributes -band [IO.FileAttributes]::ReparsePoint) -or (Get-FileHash -LiteralPath $path).Hash.ToLowerInvariant() -cne $step.sha256){throw "VM step digest mismatch: $name"}
        if($name -in @('Historical','HistoricalClient','ForceRollback','Upgrade','Uninstall')){Assert-WareProStrictEvidenceJson $path}
        $r=Get-Content -LiteralPath $path -Raw|ConvertFrom-Json
        $status=if(($hasResume -and $name -ceq 'FreshStandalone') -or ($name -ceq 'BootstrapSql' -and $i+1 -lt $expected.Count -and $expected[$i+1] -ceq 'SqlBootstrapAfter')){'RestartRequired'}else{'Passed'}
        if($r.step -cne $guestStep -or $r.status -cne $status -or $r.runId -cne $Proof.runId -or $r.commit -cne $Commit -or $r.previousInstallerSha256 -cne $PreviousHash -or $r.artifactBytes -ne $ArtifactBytes -or $r.previousInstallerBytes -ne $PreviousArtifactBytes -or $r.artifactSha256 -cne $Hash -or $r.guest -cne 'WAREPRO-QA' -or ($r.guestUuid -ine $VmId -and $r.guestUuid -ine $altGuid) -or $r.guestOs -notmatch 'Windows Server|Windows 1[01]'){throw "VM guest identity or result differs: $name"}
        if($name -in @('FreshStandalone','ResumeStandalone','FreshServer') -and ($r.callerSecretFileUnchanged -isnot [bool] -or !$r.callerSecretFileUnchanged)){throw 'Caller-owned bootstrap input preservation not proven.'}
        if($status -ceq 'RestartRequired'){
            if($name -ceq 'BootstrapSql'){if($r.sqlInstallerExit -ne 3010 -or $r.sqlBootstrapRestartRequired -isnot [bool] -or !$r.sqlBootstrapRestartRequired){throw 'Missing actual offline SQL 3010 evidence.'}}
            elseif($r.pendingFullResume -isnot [bool] -or !$r.pendingFullResume){throw 'Missing actual restart pending evidence.'}
            continue
        }
        if($name -ceq 'InteractiveReady'){
            if($r.consoleInteractiveVerified -isnot [bool] -or !$r.consoleInteractiveVerified -or $r.interactiveUserPresent -isnot [bool] -or !$r.interactiveUserPresent){throw 'Guest interactive desktop not proven.'}
            $bootTime=Convert-WareProUtcProofTimestamp $r.bootUtc 'Actual InteractiveReady boot';$stage=if($i -gt 0 -and $expected[$i-1] -ceq 'FreshStandalone'){'FreshStandalone'}elseif($i -gt 0 -and $expected[$i-1] -ceq 'SqlBootstrapAfter'){if($offlineBootstrapNumber -eq 1){'ServerSqlBootstrap'}elseif($offlineBootstrapNumber -eq 2){'HistoricalSqlBootstrap'}else{throw 'Unexpected offline SQL bootstrap count'}}else{$null}
            if($stage){$expectedAutologon.Add([pscustomobject]@{stage=$stage;bootUtc=$bootTime})};continue
        }
        if($name -ceq 'SqlBootstrapAfter'){if($r.rebooted -isnot [bool] -or !$r.rebooted -or $r.sqlService -cne 'Running' -or $r.sqlVersion -notmatch '^16\.' -or [datetimeoffset]$r.bootUtc -le [datetimeoffset]$r.priorBootUtc){throw 'Offline SQL 3010 reboot/ready evidence invalid.'};continue}
        if($name -in @('Identity','RestoredIdentity')){if($r.identityVerified -isnot [bool] -or !$r.identityVerified){throw 'Clean guest identity not proven.'};continue}
        if($name -ceq 'BootstrapSql'){if($r.sqlInstallerExit -ne 0 -or $r.sqlService -cne 'Running' -or $r.sqlVersion -notmatch '^16\.'){throw 'Actual SQL Server 2022 fixture not proven.'};continue}
        if($r.databaseIntegrity -isnot [bool] -or !$r.databaseIntegrity){throw "Database integrity not proven: $name"}
        if($name -in @('FreshStandalone','ResumeStandalone','FreshServer','Client','Upgrade','RebootProof')){
            if($r.installedVersion -cne ($Version+'+'+$Commit)){throw "Installed candidate version not proven: $name"}
        }
        if($name -in @('FreshStandalone','ResumeStandalone','FreshServer','Historical','HistoricalPrepare','HistoricalClient')){
            if($r.credentialsNotLeaked -isnot [bool] -or !$r.credentialsNotLeaked){throw "Synthetic credential check missing: $name"}
        }
        if($name -ceq 'HistoricalPrepare'){
            if(!$historicalProof -or $r.historicalProvisioning -cne $Proof.historicalProvisioning -or $r.historicalHelperManifestSha256 -cne $historicalProof.manifestSha256 -or $r.historicalHelperArchiveSha256 -cne $historicalProof.archiveSha256 -or $r.historicalCompilerLogSha256 -cne $historicalProof.compilerLogSha256 -or $r.historicalSetupHelperSha256 -cne $historicalProof.setupHelperSha256 -or $r.historicalSchemaVersion -ne 12 -or $r.historicalAppliedByVersion -cne '1.2.0'){throw 'Historical helper provisioning evidence invalid.'}
        }
        if($name -ceq 'HistoricalClient'){
            if(!$historicalProof -or $r.historicalProvisioning -cne $Proof.historicalProvisioning -or $r.historicalInstalledHelperTreeVerified -isnot [bool] -or !$r.historicalInstalledHelperTreeVerified -or $r.historicalInstalledHelperSha256 -cne $historicalProof.setupHelperSha256 -or $r.installedVersion -cne ('1.2.0+'+$PreviousBaselineCommit)){throw 'Actual historical client provenance invalid.'}
        }
        if($name -in @('FreshStandalone','ResumeStandalone','FreshServer') -and ($r.bootstrapAuthChallenge -isnot [bool] -or !$r.bootstrapAuthChallenge)){throw 'Installed bootstrap authentication not proven.'}
        $expectedRole=switch($name){'FreshStandalone'{'standalone'} 'ResumeStandalone'{'standalone'} 'FreshServer'{'server'} 'Client'{'client'} 'Historical'{'historical'} 'HistoricalClient'{'historical-client'} default{$null}}
        if($expectedRole -and $r.installerRole -cne $expectedRole){throw "Installed role mismatch: $name"}
        if($name -in @('FreshStandalone','ResumeStandalone','FreshServer','Client','Historical','HistoricalClient','ForceRollback','Upgrade') -and ($r.windowCreated -isnot [bool] -or !$r.windowCreated)){throw "Actual WPF launch not proven: $name"}
        if($name -in @('Historical','HistoricalClient')){$oldInstalled=$r.installedVersion;if($oldInstalled -notmatch '^\d+\.\d+\.\d+(?:\+[a-fA-F0-9]{40,64})?$' -or [version]($oldInstalled.Split('+')[0]) -ge [version]$Version){throw 'Historical installed version invalid.'}}
        if($name -in @('Historical','HistoricalClient','ForceRollback','Upgrade','Uninstall')){
            $expectedDbVersion=if($name -in 'Upgrade','Uninstall'){$Version}else{$oldInstalled.Split('+')[0]}
            $schema=if($name -in 'Upgrade','Uninstall'){$candidateSchema}else{$PreviousSchema}
            Assert-WareProReleaseDbState $r.databaseRelease $expectedDbVersion $schema
            Assert-WareProArpConfigState $r $expectedDbVersion ($name -ceq 'Uninstall')
        }
        if($name -ceq 'Upgrade'){
            Assert-WareProOrderedPhasePositions $r.logSequence 5
            if($r.noPendingCutover -isnot [bool] -or !$r.noPendingCutover -or $r.config.fileSha256 -cne $treeAnchor.config.fileSha256 -or $r.config.aclSha256 -cne $treeAnchor.config.aclSha256){throw 'Upgrade left pending state or changed preserved configuration/ACL.'}
            $verifiedUpgrade=$r
        }
        if($name -ceq 'Uninstall' -and $verifiedUpgrade){
            if($r.unmanagedSentinelSha256 -cne $unknownHash -or $r.config.fileSha256 -cne $verifiedUpgrade.config.fileSha256 -or $r.config.aclSha256 -cne $verifiedUpgrade.config.aclSha256){throw 'Uninstall removed unmanaged data or altered configuration/ACL.'}
            Assert-WareProPreservedDbState $verifiedUpgrade.databaseRelease $r.databaseRelease
        }
        if($name -in @('Historical','HistoricalClient')){
            if($r.historicalBootstrapLogin -isnot [bool] -or !$r.historicalBootstrapLogin -or $r.bootstrapAuthChallenge -isnot [bool] -or !$r.bootstrapAuthChallenge -or $r.historicalTreeSha256 -cnotmatch '^[a-f0-9]{64}$' -or ($r.historicalTreeCount -isnot [int] -and $r.historicalTreeCount -isnot [long]) -or $r.historicalTreeCount -lt 1){throw 'Historical WPF auth and independent tree anchor required.'}
            $treeAnchor=$r
        }
        if($name -ceq 'ForceRollback'){$rollbackEvidence=Assert-WareProHistoricalRollback $r $treeAnchor $Proof.runId $legacyTree;$unknownHash=$rollbackEvidence.sentinelSha256}
        if($name -ceq 'Upgrade' -and ($r.verifiedPayloadManifestSha256 -cne $g4Input.sha256 -or ($r.verifiedPayloadFiles -isnot [int] -and $r.verifiedPayloadFiles -isnot [long]) -or $r.verifiedPayloadFiles -ne $g4Input.files -or $r.unmanagedSentinelSha256 -cne $unknownHash)){throw 'Installed G4 payload/unmanaged file not verified across upgrade.'}
        if($name -ceq 'Upgrade'){Assert-WareProUpgradedTree $r $treeAnchor $rollbackEvidence $g4Input $Proof.runId ([bool]$FirstReleaseBootstrap)}
        if($name -ceq 'ForceRollback' -and ($r.historicalFingerprintsRestored -isnot [bool] -or !$r.historicalFingerprintsRestored -or $r.historicalCoreSha256 -cnotmatch '^[a-f0-9]{64}$' -or $r.historicalAppSha256 -cnotmatch '^[a-f0-9]{64}$')){throw 'Historical executable fingerprint restoration not proven.'}
        if($name -ceq 'ForceRollback' -and (($r.realRollback -isnot [bool] -or !$r.realRollback) -or $r.installedVersion -cne $oldInstalled)){throw 'Actual rollback to installed historical version not proven.'}
        if($name -ceq 'RebootProof'){if($r.rebooted -isnot [bool] -or !$r.rebooted){throw 'Actual reboot not proven.'};Assert-WareProRebootSqlReadiness $r}
        if($name -ceq 'ResumeStandalone' -and ($r.resumedFull -isnot [bool] -or !$r.resumedFull)){throw 'Actual SQL restart resume not proven.'}
    }
    Assert-WareProVmAutologonEvidence $Proof $directory $expectedAutologon $VmId $altGuid $Commit -AllowDisposableQaAutologon:$AllowDisposableQaAutologon
}
function New-WareProPublicationManifest {
    param($Draft,[datetimeoffset]$PublishedAt)
    if($Draft.state -cne 'draft-not-for-updater' -or $null -ne $Draft.publishedAtUtc -or $Draft.schemaVersion -ne 1 -or
       $Draft.version -notmatch '^(0|[1-9]\d*)\.(0|[1-9]\d*)\.(0|[1-9]\d*)$' -or
       $Draft.minimumClientVersion -notmatch '^(0|[1-9]\d*)\.(0|[1-9]\d*)\.(0|[1-9]\d*)$' -or
       [version]$Draft.minimumClientVersion -gt [version]$Draft.version -or $Draft.minimumSchemaVersion -lt 1 -or
       $Draft.maximumSchemaVersion -lt $Draft.minimumSchemaVersion -or $Draft.installerAssetName -cne 'WarePro-Setup.exe' -or
       $Draft.installerSize -le 0 -or $Draft.installerSize -gt 1GB -or $Draft.sha256 -cnotmatch '^[0-9a-f]{64}$' -or
       $Draft.mandatory -isnot [bool] -or $Draft.backupRequired -ne $true -or
       [string]::IsNullOrWhiteSpace($Draft.releaseNotes) -or $Draft.releaseNotes.Length -gt 8000){throw 'Manifest draft invalid for the stable updater schema.'}
    return [ordered]@{
        schemaVersion=1;version=$Draft.version;minimumClientVersion=$Draft.minimumClientVersion
        minimumSchemaVersion=$Draft.minimumSchemaVersion;maximumSchemaVersion=$Draft.maximumSchemaVersion
        installerAssetName='WarePro-Setup.exe';installerSize=$Draft.installerSize;sha256=$Draft.sha256
        mandatory=$Draft.mandatory;backupRequired=$true;publishedAtUtc=$PublishedAt.UtcDateTime.ToString('o');releaseNotes=$Draft.releaseNotes
    }
}
function Assert-WareProPublishReceipt {
    param($Receipt,[string]$Commit,[string]$Version,[string]$Pin,[string]$ArtifactHash,[long]$ArtifactBytes)
    foreach($flag in 'complete','publishAllowed','published','dirty','nugetLocked','nugetAudited','sqlCleanup'){if($Receipt.$flag -isnot [bool]){throw "Receipt flag must be boolean: $flag"}}
    if($Receipt.mode -cne 'ReleasePrep' -or $Receipt.complete -ne $true -or $Receipt.publishAllowed -ne $true -or
       $Receipt.published -ne $false -or $Receipt.dirty -ne $false -or $Receipt.nugetLocked -ne $true -or
       $Receipt.nugetAudited -ne $true -or $Receipt.sqlCleanup -ne $true -or
       $Receipt.sourceCommit -cne $Commit -or $Receipt.version -cne $Version){throw 'Receipt is not a fully passed release preflight for this clean source commit.'}
    foreach($name in 'G0','G1','G2','G3','G4','G5'){
        if($Receipt.stages.$name.status -cne 'Passed'){throw "Release stage $name did not pass."}
    }
    if($Receipt.manifestSigningRequired -isnot [bool] -or !$Receipt.manifestSigningRequired -or
       $Receipt.manifestPublicKeySha256 -cne $script:WareProApprovedSpkiDerSha256 -or
       $Receipt.manifestSignatureStatus -cne 'PendingPublication'){throw 'Signed-manifest release policy is missing or invalid.'}
    $a=$Receipt.artifact
    if($a.signed -isnot [bool] -or $a.devOnly -isnot [bool] -or $a.file -cne 'WarePro-Setup.exe' -or $a.version -cne $Version -or $a.devOnly -ne $false -or
       $a.sha256 -cne $ArtifactHash -or $a.bytes -ne $ArtifactBytes){throw 'Artifact does not match the tested receipt.'}
    if($Pin){
        if($Pin -notmatch '^[a-fA-F0-9]{40}$' -or !$a.signed -or $a.authenticode -cne 'Valid' -or $a.publisherThumbprint -ine $Pin -or !$a.timestampThumbprint){throw 'Optional Authenticode proof does not match approved publisher.'}
    }elseif($a.signed -or $a.authenticode -cne 'NotSigned' -or $a.publisherThumbprint -or $a.timestampThumbprint){
        throw 'Manifest-only release must be accurately recorded as unsigned Authenticode.'
    }
    if($Receipt.manifest.sha256 -cne $ArtifactHash -or $Receipt.manifest.installerSize -ne $ArtifactBytes -or
       $Receipt.manifest.version -cne $Version){throw 'Manifest and artifact mismatch.'}
}
function Assert-WareProBootstrapBaseline {
    param($Baseline,[string]$ExpectedCommit,[string]$ExpectedHash,[string]$ActualHash,[string]$Version)
    if($ExpectedCommit -cnotmatch '^[a-f0-9]{40}$' -or $ExpectedHash -cnotmatch '^[a-f0-9]{64}$' -or
       $Baseline.kind -cne 'UnsignedBootstrapBaseline' -or $Baseline.status -cne 'Passed' -or
       $Baseline.sourceCommit -cne $ExpectedCommit -or $Baseline.sourceClean -ne $true -or
       $Baseline.version -cne $Version -or $Baseline.artifactSha256 -cne $ExpectedHash -or
       $ActualHash -cne $ExpectedHash -or $Baseline.devOnly -ne $true -or $Baseline.published -ne $false){
        throw 'Bootstrap prior installer has no matching clean, approved immutable QA build receipt.'
    }
    if($Baseline.artifactBytes -le 0 -or $Baseline.artifactFile -cne "WarePro-Setup-BOOTSTRAP-QA-$Version.exe" -or !$Baseline.compilerVersion -or !$Baseline.sdkVersion){throw 'Incomplete baseline artifact/toolchain receipt.'}
    $locks=@($Baseline.locks)
    foreach($name in 'WarePro.Core.packages.lock.json','WarePro.Desktop.packages.lock.json','WarePro.SetupHelper.packages.lock.json'){
        $match=@($locks|Where-Object file -ceq $name)
        if($match.Count -ne 1 -or $match[0].sha256 -cnotmatch '^[0-9a-f]{64}$'){throw 'Missing exact bootstrap dependency lock digest.'}
    }
    foreach($name in 'sourceClean','devOnly','published'){if($Baseline.$name -isnot [bool]){throw 'Invalid baseline receipt flag.'}}
}
function Assert-WareProFeedVersion {
    param([object[]]$Releases,[string]$Version,[switch]$FirstReleaseBootstrap)
    $tag="v$Version"
    foreach($r in $Releases){
        if($null -eq $r){continue}
        if($r.tagName -ceq $tag){throw 'Release version already exists. Never overwrite it.'}
        if($FirstReleaseBootstrap -and !$r.isDraft){throw 'First-release bootstrap refused: a public release already exists.'}
        if(!$r.isDraft -and !$r.isPrerelease -and $r.tagName -match '^v?(\d+\.\d+\.\d+)$' -and [version]$Matches[1] -ge [version]$Version){throw 'Release must be newer than every current stable feed version.'}
    }
}
function Get-WareProRequiredDesktopSqlTests {
    $prefix='QuanLyHangHoa.Tests.Infrastructure.'
    foreach($name in @(
        'SqlServerTestDatabaseTests.InitializeAsync_CreatesUniqueDatabaseThatAcceptsConnections',
        'SqlServerSchema6Tests.Schema_6_runs_twice_and_validates_database_state',
        'SqlServerModelSchemaParityTests.Replaying_upgrade_on_v12_restores_missing_optional_serial_list_and_all_EF_columns_exist',
        'SqlServerDemoSeedTests.Fresh_migrated_database_accepts_full_sanitized_workbook',
        'SqlServerAuthenticationSecurityTests.Authenticate_rejects_sql_injection_payloads_on_sql_server',
        'FinanceAuditSqlTests.Persisted_invoice_money_balances_and_dashboard_respects_periods_and_fractional_units',
        'InvoiceImportMoneySqlTests.Rounded_line_totals_and_paid_amount_remain_consistent_for_excel_sales_and_purchase_import',
        'SqlServerBusinessCycleTests.Stock_count_accepts_real_positive_and_negative_corrections_once_and_rejects_unknown_purposes',
        'SqlServerBusinessCycleTests.Purchase_transfer_sell_collect_and_warranty_reconcile_to_the_same_serial'
    )){"$prefix$name"}
}
function Assert-WareProDesktopSqlCoverage {
    param([string]$Path)
    $null=Read-WareProTrx $Path 9
    [xml]$doc=Get-Content -LiteralPath $Path -Raw
    $results=@($doc.TestRun.Results.UnitTestResult)
    $required=@(Get-WareProRequiredDesktopSqlTests)
    foreach($name in $required){
        $matches=@($results|Where-Object { $_.testName -ceq $name -and $_.outcome -ceq 'Passed' })
        if($matches.Count -ne 1){throw "Required SQL Server coverage missing, failed or duplicated: $name"}
    }
    [ordered]@{requiredDesktopSqlTests=$required.Count;coverage='Passed'}
}
