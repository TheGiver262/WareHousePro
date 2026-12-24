Set-StrictMode -Version Latest
. "$PSScriptRoot/ManifestSigning.ps1"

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
function Assert-WareProVmEvidence {
    param($Proof,[string]$Commit,[string]$Version,[string]$Hash,[string]$PreviousHash,[string]$VmId,[long]$ArtifactBytes,[long]$PreviousArtifactBytes,[string]$InstallerAuthenticode,[switch]$FirstReleaseBootstrap,[string]$PreviousBaselineCommit)
    if($Proof.status -cne 'Passed' -or $Proof.commit -cne $Commit -or $Proof.version -cne $Version -or
       $Proof.artifactSha256 -cne $Hash -or $Proof.previousInstallerSha256 -cne $PreviousHash -or
       $Proof.vmId -ine $VmId -or $Proof.artifactBytes -ne $ArtifactBytes -or $Proof.previousInstallerBytes -ne $PreviousArtifactBytes -or
       $Proof.installerAuthenticode -cne $InstallerAuthenticode -or ($Proof.actualWindowsGuest -isnot [bool] -or !$Proof.actualWindowsGuest) -or ($Proof.checkpointRestored -isnot [bool] -or !$Proof.checkpointRestored)){
        throw 'VM evidence identity, isolation or rollback checkpoint does not match candidate.'
    }
    if($Proof.bootstrap -isnot [bool] -or $Proof.bootstrap -ne [bool]$FirstReleaseBootstrap){throw 'VM proof bootstrap mode mismatch.'}
    if($FirstReleaseBootstrap -and $Proof.previousBaselineCommit -cne $PreviousBaselineCommit){throw 'VM proof does not match approved bootstrap source commit.'}
    foreach($name in 'freshFull','appOnly','upgradeFromPrevious','forcedUpgradeRollback','uninstall','databaseIntegrity','artifactIntegrityAndVersion','credentialsNotLeaked'){
        if($Proof.tests.$name -isnot [bool] -or !$Proof.tests.$name){throw "Missing passed Windows VM test: $name"}
    }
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
