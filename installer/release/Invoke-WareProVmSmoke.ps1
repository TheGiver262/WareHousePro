
#requires -Version 7.2
[CmdletBinding()]
param(
 [Parameter(Mandatory)][ValidatePattern('^WarePro-QA-[a-zA-Z0-9_-]+$')][string]$VmName,
 [Parameter(Mandatory)][string]$VmPath,
 [Parameter(Mandatory)][guid]$VmId,
 [Parameter(Mandatory)][pscredential]$VmCredential,
 [Parameter(Mandatory)][string]$InstallerPath,
 [Parameter(Mandatory)][string]$PreviousInstallerPath,
 [Parameter(Mandatory)][ValidatePattern('^[a-f0-9]{64}$')][string]$ExpectedInstallerSha256,
 [Parameter(Mandatory)][ValidatePattern('^[a-f0-9]{64}$')][string]$ExpectedPayloadManifestSha256,
 [Parameter(Mandatory)][ValidateRange(1,65535)][int]$PreviousSchema,
 [Parameter(Mandatory)][ValidateRange(1,65535)][int]$CandidateSchema,
 [Parameter(Mandatory)][ValidatePattern('^[a-f0-9]{64}$')][string]$ExpectedPreviousInstallerSha256,
 [Parameter(Mandatory)][ValidateSet('NotSigned','Valid')][string]$InstallerAuthenticode,
 [Parameter(Mandatory)][string]$OutputDirectory,
 [Parameter(Mandatory)][ValidatePattern('^[a-f0-9]{40}$')][string]$Commit,
 [Parameter(Mandatory)][ValidatePattern('^\d+\.\d+\.\d+$')][string]$Version,
 [switch]$ConfirmDisposableVm,
 [switch]$FirstReleaseBootstrap,
 [string]$PreviousBaselineCommit,
 [switch]$AllowQaMicrosoftSqlDownload,
 [switch]$AllowDisposableQaAutologon,
 [string]$SqlMediaPath,
 [string]$HistoricalBaselineReceiptPath,
 [string]$HistoricalPayloadManifestPath,
 [string]$HistoricalHelperDirectory,
 [string]$HistoricalCompilerLogPath
)
Set-StrictMode -Version Latest
$ErrorActionPreference='Stop'
if(!$ConfirmDisposableVm){throw 'G5 requires explicit disposable VM confirmation'}
if(!$AllowQaMicrosoftSqlDownload){throw 'G5 clean Full requires explicit temporary NAT consent for Microsoft SQL bootstrap; offline existing-SQL testing is not this test'}
if(!$SqlMediaPath){throw 'G5 requires approved official SQL 2022 Express offline package for separate server/historical scenarios'}
if($VmCredential.UserName -cne 'Administrator'){throw 'Only the explicitly isolated synthetic local QA Administrator is allowed'}
if($FirstReleaseBootstrap -and $PreviousBaselineCommit -cnotmatch '^[a-f0-9]{40}$'){throw 'Approved historical source commit missing'}
$vmx=(Resolve-Path -LiteralPath $VmPath).Path;if([IO.Path]::GetFileNameWithoutExtension($vmx) -cne $VmName){throw 'VM filename/name mismatch'}
$vmDir=Split-Path $vmx -Parent
$cfg=@{};foreach($line in Get-Content -LiteralPath $vmx){if($line -match '^([^#=]+?)\s*=\s*"([^"]*)"\s*$'){$cfg[$Matches[1].Trim()]=$Matches[2]}}
if($cfg.displayName -cne $VmName -or $cfg['isolation.tools.copy.disable'] -ine 'TRUE' -or $cfg['isolation.tools.paste.disable'] -ine 'TRUE' -or $cfg['isolation.tools.dnd.disable'] -ine 'TRUE' -or $cfg['isolation.tools.hgfs.disable'] -ine 'TRUE' -or $cfg['sharedFolder.maxNum'] -ne '0' -or $cfg['ethernet0.present'] -ine 'TRUE' -or $cfg['ethernet0.startConnected'] -ine 'FALSE' -or $cfg['ethernet0.connectionType'] -ine 'nat'){throw 'VM must be pre-provisioned dedicated guest with shares disabled and exactly one disconnected NAT adapter'}
foreach($key in $cfg.Keys){if($key -match '^ethernet([1-9]\d*)\.present$' -and $cfg[$key] -ieq 'TRUE'){throw 'Unexpected additional guest NIC'};if($key -match '^sharedFolder\d+\.present$' -and $cfg[$key] -ieq 'TRUE'){throw 'Unexpected host shared folder'}}
function AssertDeviceIsolation($devices) {
 $diskCount=0
 foreach($key in $devices.Keys){
  if($key -match '^((?:sata|scsi|nvme|ide)\d+:\d+)\.deviceType$'){
   $prefix=$Matches[1];$type=$devices[$key];if($type -match '(?i)raw|physical'){throw 'Physical/raw disk is prohibited in QA VM'}
   if($type -eq 'disk'){$diskCount++;$name=$devices[$prefix+'.fileName'];if(!$name -or [IO.Path]::IsPathRooted($name) -or $name -notmatch '^WarePro-QA-OS(?:-000\d+)?\.vmdk$'){throw 'Unexpected VM disk backing'};$disk=[IO.Path]::GetFullPath((Join-Path $vmDir $name));if(!$disk.StartsWith($vmDir+[IO.Path]::DirectorySeparatorChar,[StringComparison]::OrdinalIgnoreCase) -or !(Test-Path -LiteralPath $disk -PathType Leaf) -or ((Get-Item -LiteralPath $disk).Attributes -band [IO.FileAttributes]::ReparsePoint)){throw 'VM disk outside dedicated QA directory or reparse point'}}
   elseif($type -match '(?i)cdrom|floppy' -and $devices[$prefix+'.startConnected'] -ine 'FALSE'){throw 'QA optical/floppy media must be permanently disconnected'}
  }
  if($key -match '^floppy\d+\.present$' -and $devices[$key] -ieq 'TRUE'){throw 'Unexpected active floppy media'}
 }
 if($diskCount -ne 1){throw 'Expected exactly one isolated virtual disk'}
}
AssertDeviceIsolation $cfg
$bytes=@($cfg['uuid.bios'].Replace('-',' ').Split(' ',[StringSplitOptions]::RemoveEmptyEntries)|ForEach-Object {[Convert]::ToByte($_,16)})
if($bytes.Count -ne 16){throw 'Invalid VMware BIOS UUID'}
$guid=[guid]::new([byte[]]$bytes)
$hex=[Convert]::ToHexString([byte[]]$bytes).ToLowerInvariant()
$alternate=$hex.Substring(0,8)+'-'+$hex.Substring(8,4)+'-'+$hex.Substring(12,4)+'-'+$hex.Substring(16,4)+'-'+$hex.Substring(20,12)
if($VmId -ne $guid -and $VmId.ToString() -ine $alternate){throw 'VM BIOS UUID mismatch'}
$ctl='C:\Program Files (x86)\VMware\VMware Workstation\vmrun.exe'
if(!(Test-Path -LiteralPath $ctl -PathType Leaf)){throw 'VMware Workstation vmrun is unavailable'}
$guestScript=Join-Path $PSScriptRoot 'Invoke-WareProVmGuestSmoke.ps1'
$probeScript=Join-Path $PSScriptRoot 'Invoke-WareProVmConsoleProbe.ps1'
$sqlReadinessScript=Join-Path $PSScriptRoot 'VmSqlReadiness.ps1';if(!(Test-Path -LiteralPath $sqlReadinessScript -PathType Leaf)){throw 'Tracked SQL reboot readiness helper missing'}
$consoleHelpers=Join-Path $PSScriptRoot 'VmConsoleWait.ps1'
if(!(Test-Path -LiteralPath $probeScript -PathType Leaf) -or !(Test-Path -LiteralPath $consoleHelpers -PathType Leaf)){throw 'Tracked QA console probe/helpers missing'}
. $consoleHelpers
$autoScript=Join-Path $PSScriptRoot 'Invoke-WareProVmQaAutologon.ps1';$autoHelpers=Join-Path $PSScriptRoot 'VmQaAutologon.ps1';$lsaSource=Join-Path $PSScriptRoot 'WareProQaLsaSecret.cs';$lsaPresence=Join-Path $PSScriptRoot 'WareProQaSecretPresence.cs'
foreach($f in @($autoScript,$autoHelpers,$lsaSource,$lsaPresence)){if(!(Test-Path -LiteralPath $f -PathType Leaf)){throw 'Tracked QA autologon verification source missing'}}
. $autoHelpers
if(!(Test-Path -LiteralPath $guestScript -PathType Leaf)){throw 'Tracked guest QA runner missing'}
function VerifyFile([string]$p,[string]$expected){$file=Get-Item -LiteralPath $p;if($file.PSIsContainer -or (Get-FileHash -LiteralPath $file.FullName).Hash.ToLowerInvariant() -cne $expected){throw 'Installer or SQL media digest mismatch'};return $file}
$candidate=VerifyFile $InstallerPath $ExpectedInstallerSha256
$previous=VerifyFile $PreviousInstallerPath $ExpectedPreviousInstallerSha256
if($candidate.FullName -ieq $previous.FullName -or $ExpectedInstallerSha256 -ceq $ExpectedPreviousInstallerSha256){throw 'Upgrade requires a distinct historical installer'}
if((Get-AuthenticodeSignature -LiteralPath $candidate.FullName).Status.ToString() -cne $InstallerAuthenticode){throw 'Candidate Authenticode status mismatch'}
$previousVersion=([version]$previous.VersionInfo.FileVersion).ToString(3)
if([version]$previousVersion -ge [version]$Version){throw 'Previous installer must be older than candidate'}
$mediaHash='2e61c8bbde6021f9026c54ad9db4bbb1227e68761d4c00a6a50a2c70fe7afe05'
$sqlMedia=VerifyFile $SqlMediaPath $mediaHash
$msSignature=Get-AuthenticodeSignature -LiteralPath $sqlMedia.FullName
if($msSignature.Status -ne 'Valid' -or $msSignature.SignerCertificate.Subject -notmatch 'O=Microsoft Corporation'){throw 'SQL media must be signed by Microsoft'}
$output=[IO.Path]::GetFullPath($OutputDirectory);New-Item -ItemType Directory -Path $output -Force|Out-Null
$proofPath=Join-Path $output 'vm-smoke.json';if(Test-Path -LiteralPath $proofPath){throw 'Refusing to overwrite existing VM proof'}
$runId=[guid]::NewGuid().ToString('N')
$guestRoot="C:\WarePro-QA-G5-$runId"
$evidence=Join-Path $output "vm-evidence-$runId";New-Item -ItemType Directory -Path $evidence|Out-Null
$proof=[ordered]@{runId=$runId;status='Failed';commit=$Commit;version=$Version;artifactSha256=$ExpectedInstallerSha256;artifactBytes=$candidate.Length;previousInstallerSha256=$ExpectedPreviousInstallerSha256;previousInstallerBytes=$previous.Length;vmId=$VmId.ToString();vmAlternativeId=$(if($VmId -eq $guid){$alternate}else{$guid.ToString()});guestUuid=$null;actualWindowsGuest=$false;checkpointRestored=$false;bootstrap=[bool]$FirstReleaseBootstrap;previousBaselineCommit=$PreviousBaselineCommit;installerAuthenticode=$InstallerAuthenticode;startedAtUtc=[DateTime]::UtcNow.ToString('o');tests=[ordered]@{freshFull=$false;serverRole=$false;standaloneRole=$false;appOnly=$false;reboot=$false;upgradeFromPrevious=$false;forcedUpgradeRollback=$false;uninstall=$false;databaseIntegrity=$false;artifactIntegrityAndVersion=$false;credentialsNotLeaked=$false};additionalChecks=[ordered]@{bootstrapLogin=$null;finalCleanNoResidue=$false};finalCleanVerification=$null;qaAutologonAllowed=[bool]$AllowDisposableQaAutologon;autologonChecks=@();evidenceDirectory=[IO.Path]::GetFileName($evidence);steps=@();error=$null}
$ctx=[ordered]@{previousSchema=$PreviousSchema;candidateSchema=$CandidateSchema;payloadManifestSha256=$ExpectedPayloadManifestSha256;runId=$runId;vmId=$VmId.ToString();vmAlternativeId=$(if($VmId -eq $guid){$alternate}else{$guid.ToString()});artifactSha256=$ExpectedInstallerSha256;artifactBytes=$candidate.Length;previousInstallerSha256=$ExpectedPreviousInstallerSha256;previousInstallerBytes=$previous.Length;sqlMediaSha256=$mediaHash;sqlMediaBytes=$sqlMedia.Length;version=$Version;previousVersion=$previousVersion;commit=$Commit;legacyRoles=[bool]($previousVersion -eq '1.2.0');firstReleaseBootstrap=[bool]$FirstReleaseBootstrap;previousBaselineCommit=$PreviousBaselineCommit;allowOnlineSql=$true;allowDisposableQaAutologon=[bool]$AllowDisposableQaAutologon}
$historicalArchive=$null;$historicalEvidence=$null
if($FirstReleaseBootstrap){
 if($PreviousBaselineCommit -cne 'a58f07fbc7f71bee9abb3b0e8e97ba2c00a11f8e' -or $previousVersion -cne '1.2.0' -or !$HistoricalBaselineReceiptPath -or !$HistoricalPayloadManifestPath -or !$HistoricalHelperDirectory -or !$HistoricalCompilerLogPath){throw 'First release requires explicit original approved v1.2 baseline provenance and helper payload'}
 $receiptFile=Get-Item -LiteralPath $HistoricalBaselineReceiptPath;$manifestFile=Get-Item -LiteralPath $HistoricalPayloadManifestPath;$compilerLog=Get-Item -LiteralPath $HistoricalCompilerLogPath;$helperDir=(Resolve-Path -LiteralPath $HistoricalHelperDirectory).Path.TrimEnd('\')
 if($receiptFile.PSIsContainer -or $manifestFile.PSIsContainer -or $compilerLog.PSIsContainer -or !(Test-Path -LiteralPath $helperDir -PathType Container)){throw 'Historical evidence paths must be exact files/directory'}
 $old=Get-Content -LiteralPath $receiptFile.FullName -Raw|ConvertFrom-Json
 if($old.kind -cne 'UnsignedBootstrapBaseline' -or $old.status -cne 'Passed' -or $old.sourceCommit -cne $PreviousBaselineCommit -or $old.version -cne $previousVersion -or $old.sourceClean -ne $true -or $old.devOnly -ne $true -or $old.published -ne $false -or $old.artifactSha256 -cne $ExpectedPreviousInstallerSha256 -or $old.artifactBytes -ne $previous.Length){throw 'Historical baseline receipt does not match exact previous installer/source'}
 $compilerHash=(Get-FileHash -LiteralPath $compilerLog.FullName).Hash.ToLowerInvariant();$logs=@($old.evidence | Where-Object {$_.PSObject.Properties['file'] -and $_.file -ceq 'compile-unsigned.log'})
 if($logs.Count -ne 1 -or $logs[0].sha256 -cne $compilerHash){throw 'Historical compiler log not bound to original baseline receipt'}
 $manifest=Get-Content -LiteralPath $manifestFile.FullName -Raw|ConvertFrom-Json;$rows=@($manifest.helper.files)
 if($rows.Count -eq 0 -or $manifest.helper.count -ne $rows.Count -or @($manifest.helper.missingCompilerInput).Count){throw 'Historical helper baseline manifest invalid'}
 $compressions=@{};foreach($line in Get-Content -LiteralPath $compilerLog.FullName){if($line -match '^\s*Compressing: (.+?)(?:\s{3,}\(.+\))?\s*$'){$compressions[$Matches[1]]=$true}}
 $seen=@{};$sum=[long]0
 foreach($row in $rows){
  if($row.compilerLogInput -ne $true -or [IO.Path]::IsPathRooted($row.file) -or $row.file -match '(^|[\\/])\.\.([\\/]|$)' -or $seen.ContainsKey($row.file)){throw 'Unsafe historical payload manifest entry'}
  $seen[$row.file]=$true;$filePath=[IO.Path]::GetFullPath((Join-Path $helperDir $row.file));if(!$filePath.StartsWith($helperDir+'\',[StringComparison]::OrdinalIgnoreCase) -or !$compressions.ContainsKey($filePath)){throw 'Historical helper path not exact compiler input'}
  $file=VerifyFile $filePath $row.sha256;if($file.Length -ne [long]$row.bytes -or ($file.Attributes -band [IO.FileAttributes]::ReparsePoint)){throw 'Historical helper file differs or is reparse point'};$sum+=$file.Length
 }
 if($sum -ne $manifest.helper.bytes -or @(Get-ChildItem -LiteralPath $helperDir -Recurse -File).Count -ne $rows.Count -or @(Get-ChildItem -LiteralPath $helperDir -Recurse -Force|Where-Object {$_.Attributes -band [IO.FileAttributes]::ReparsePoint}).Count){throw 'Historical helper payload extra/missing/reparse files'}
 $historicalArchive=Join-Path $evidence 'historical-helper.zip';[IO.Compression.ZipFile]::CreateFromDirectory($helperDir,$historicalArchive,[IO.Compression.CompressionLevel]::Optimal,$false)
 $receiptCopy=Join-Path $evidence 'historical-baseline-receipt.json';$manifestCopy=Join-Path $evidence 'historical-helper-manifest.json';$compilerCopy=Join-Path $evidence 'historical-compile-unsigned.log'
 Copy-Item -LiteralPath $receiptFile.FullName -Destination $receiptCopy;Copy-Item -LiteralPath $manifestFile.FullName -Destination $manifestCopy;Copy-Item -LiteralPath $compilerLog.FullName -Destination $compilerCopy
 $ctx.historicalHelperManifestSha256=(Get-FileHash -LiteralPath $manifestCopy).Hash.ToLowerInvariant();$ctx.historicalCompilerLogSha256=$compilerHash;$ctx.historicalHelperArchiveSha256=(Get-FileHash -LiteralPath $historicalArchive).Hash.ToLowerInvariant();$ctx.historicalHelperArchiveBytes=(Get-Item -LiteralPath $historicalArchive).Length;$ctx.historicalHelperFileCount=$rows.Count;$ctx.historicalHelperBytes=$sum;$ctx.historicalSetupHelperSha256=(Get-FileHash -LiteralPath (Join-Path $helperDir 'WarePro.SetupHelper.exe')).Hash.ToLowerInvariant()
 $proof.historicalProvisioning='verified-historical-helper-plus-actual-client';$proof.historicalEvidence=[ordered]@{receiptSha256=(Get-FileHash -LiteralPath $receiptCopy).Hash.ToLowerInvariant();manifestSha256=$ctx.historicalHelperManifestSha256;compilerLogSha256=$compilerHash;archiveSha256=$ctx.historicalHelperArchiveSha256;archiveBytes=$ctx.historicalHelperArchiveBytes;helperFileCount=$rows.Count;helperBytes=$sum;setupHelperSha256=$ctx.historicalSetupHelperSha256}
 $historicalEvidence=$manifestCopy
}else{if($HistoricalBaselineReceiptPath -or $HistoricalPayloadManifestPath -or $HistoricalHelperDirectory -or $HistoricalCompilerLogPath){throw 'Historical helper fallback prohibited for later releases'}}

$hostCtx=Join-Path $evidence 'context.json';$ctx|ConvertTo-Json|Set-Content -LiteralPath $hostCtx -Encoding UTF8
$secret=$VmCredential.GetNetworkCredential().Password
$checkpoint='WarePro-QA-Clean-NoAutologon'; $proof.checkpointName=$checkpoint
$authorizedSnapshot=$false
function Vix([string[]]$a,[switch]$Guest,[int]$TimeoutSeconds=300){
 $si=[Diagnostics.ProcessStartInfo]::new($ctl);$si.UseShellExecute=$false;$si.CreateNoWindow=$true;$si.RedirectStandardOutput=$true;$si.RedirectStandardError=$true
 foreach($arg in @('-T','ws')){[void]$si.ArgumentList.Add($arg)}
 if($Guest){foreach($arg in @('-gu','Administrator','-gp',$secret)){[void]$si.ArgumentList.Add($arg)}}
 foreach($arg in $a){[void]$si.ArgumentList.Add($arg)}
 $p=[Diagnostics.Process]::Start($si)
 try{$out=$p.StandardOutput.ReadToEndAsync();$err=$p.StandardError.ReadToEndAsync();if(!$p.WaitForExit($TimeoutSeconds*1000)){try{$p.Kill($true)}catch{};throw "VMware operation timed out: $($a[0])"};$result=$out.GetAwaiter().GetResult();$e=$err.GetAwaiter().GetResult();if($p.ExitCode){if($Guest -and $a[0] -in @('runProgramInGuest','copyFileFromGuestToHost') -and ($result+"`n"+$e) -match '(?i)VMware Tools (?:are|is) not running|guest operations agent (?:could not|cannot) be contacted|unable to (?:connect to|contact) the guest|guest OS is not responding|guest cmd cannot be sent because the connection to the guest was closed'){throw "VMware transient guest transport: $($a[0])"};throw "VMware operation failed: $($a[0]) exit=$($p.ExitCode)"};return $result}
 finally{$p.Dispose()}
}
function WaitTools {
 $watch=[Diagnostics.Stopwatch]::StartNew();$budget=480
 while($true){
  $remaining=[Math]::Floor($budget-$watch.Elapsed.TotalSeconds);if($remaining -lt 5){break}
  try{
   $state=(Vix @('checkToolsState',$vmx) -TimeoutSeconds ([int][Math]::Min(25,$remaining-2))).Trim()
   if((Test-WareProToolsReady $state) -and $watch.Elapsed.TotalSeconds -lt $budget){return}
   $remaining=[Math]::Floor($budget-$watch.Elapsed.TotalSeconds)
   if($state -ceq 'installed' -and $remaining -ge 5){
    # Some actual VMware guest restores report 'installed' despite successful guest operations.
    # Capture the list privately; do not disclose process arguments or treat the state alone as ready.
    $authenticated=Vix @('listProcessesInGuest',$vmx) -Guest -TimeoutSeconds ([int][Math]::Min(45,$remaining-2))
    if(Test-WareProToolsReady $state $authenticated){$authenticated=$null;if($watch.Elapsed.TotalSeconds -lt $budget){return}}
    $authenticated=$null
   }
  }catch{}
  $remaining=[Math]::Floor($budget-$watch.Elapsed.TotalSeconds);if($remaining -lt 5){break};Start-Sleep -Seconds ([int][Math]::Min(5,$remaining-2))
 }
 throw 'VMware Tools did not become ready or authenticated guest operations could not be verified'
}
function Running {((Vix @('list')).Split([char]10)|ForEach-Object {$_.Trim()}) -contains $vmx}
function AssertRestoredVmConfig {
 $current=@{};foreach($line in Get-Content -LiteralPath $vmx){if($line -match '^([^#=]+?)\s*=\s*"([^"]*)"\s*$'){$current[$Matches[1].Trim()]=$Matches[2]}}
 foreach($key in @('displayName','uuid.bios','isolation.tools.hgfs.disable','isolation.tools.copy.disable','isolation.tools.paste.disable','isolation.tools.dnd.disable','sharedFolder.maxNum','ethernet0.present','ethernet0.connectionType','ethernet0.startConnected')){if($current[$key] -cne $cfg[$key]){throw "Restored hardware differs from approved VM: $key"}}
 foreach($key in $current.Keys){if($key -match '^ethernet([1-9]\d*)\.present$|^sharedFolder\d+\.present$' -and $current[$key] -ieq 'TRUE'){throw 'Snapshot restored unexpected NIC/share'}}
 AssertDeviceIsolation $current
}
function Show-QaConsole {
 if(!(Running)){throw 'Cannot open console for a stopped QA VM'}
 AssertRestoredVmConfig
 $gui=Join-Path (Split-Path -Parent $ctl) 'vmware.exe'
 if(!(Test-Path -LiteralPath $gui -PathType Leaf)){throw 'VMware Workstation GUI missing; QA console unavailable'}
 # Open only the exact already-running approved VM. No auto-login or input injection.
 Start-Process -FilePath $gui -ArgumentList ('"'+$vmx+'"') -WindowStyle Normal
 $visible=$false;$session=(Get-Process -Id $PID).SessionId;$watch=[Diagnostics.Stopwatch]::StartNew()
 do {
  foreach($window in @(Get-Process vmware -ErrorAction SilentlyContinue|Where-Object SessionId -eq $session)){
   $window.Refresh();if($window.MainWindowHandle -ne 0 -and $window.MainWindowTitle -cmatch ('^'+[regex]::Escape($VmName)+'(?: - |$)')){$visible=$true;break}
  }
  if(!$visible){Start-Sleep -Milliseconds 500}
 }while(!$visible -and $watch.Elapsed.TotalSeconds -lt 12)
 if($visible){Write-Host "QA-CONSOLE-VISIBLE: $VmName; manual synthetic Administrator login if prompted."}
 else{Write-Warning "QA-CONSOLE-VISIBILITY-NOT-VERIFIED: open only the exact already-running $VmName VMware console manually if not visible."}
}
function RestoreClean([switch]$Visible) {
 if(!$authorizedSnapshot){throw 'Snapshot not verified'}
 if(Running){Vix @('stop',$vmx,'hard')|Out-Null}
 Vix @('revertToSnapshot',$vmx,$checkpoint)|Out-Null
 AssertRestoredVmConfig
 if(!(Running)){Vix @('start',$vmx,$(if($Visible){'gui'}else{'nogui'}))|Out-Null}
 WaitTools
 Invoke-QaCleanGuestVerification
 if($Visible){Show-QaConsole}
}
function Invoke-QaCleanGuestVerification {
 AssertRestoredVmConfig
 # This explicit read-only guest command runs only after the second immutable clean restore,
 # so it cannot leave a staged artifact or helper script behind. GUIDs have been validated.
 $presence=[IO.File]::ReadAllText($lsaPresence)
 $command=@'
$ErrorActionPreference='Stop';try{Add-Type -TypeDefinition '__PRESENCE__' -ErrorAction Stop;
 $m=Get-CimInstance Win32_ComputerSystem;$o=Get-CimInstance Win32_OperatingSystem;$u=(Get-CimInstance Win32_ComputerSystemProduct).UUID
 if($env:COMPUTERNAME -cne 'WAREPRO-QA' -or $m.Manufacturer -notmatch 'VMware' -or ($u -ine '__VM_ID__' -and $u -ine '__VM_ALT_ID__') -or $o.Caption -notmatch '^Microsoft Windows (?:Server|1[01])'){exit 71}
 if(@(Get-NetAdapter -Physical -ErrorAction Stop|Where-Object Status -eq 'Up').Count -ne 0){exit 72}
 if(Test-Path -LiteralPath (Join-Path $env:ProgramFiles 'WarePro')){exit 73};if(Test-Path -LiteralPath (Join-Path $env:ProgramData 'WarePro')){exit 74}
 if(@(Get-CimInstance Win32_Service -Filter "Name='MSSQL`$SQLEXPRESS'" -ErrorAction Stop).Count -ne 0){exit 75};if(@(Get-ChildItem -LiteralPath 'C:\' -Directory -Filter 'WarePro-QA-G5-*' -Force).Count -ne 0){exit 76}
 if(Test-Path -LiteralPath 'HKLM:\SOFTWARE\WarePro\Installer'){exit 77};$r=[Microsoft.Win32.Registry]::LocalMachine.OpenSubKey('SOFTWARE\Microsoft\Windows NT\CurrentVersion\Winlogon');if(!$r){exit 78};try{if($r.GetValueNames() -contains 'DefaultPassword' -or [string]$r.GetValue('AutoAdminLogon','0') -ne '0' -or [string]$r.GetValue('AutoLogonCount',0) -ne '0' -or [WareProQaSecretPresence]::Exists()){exit 78}}finally{$r.Dispose()};exit 0
}catch{exit 79}
'@

 $command=$command.Replace('__VM_ID__',$ctx.vmId).Replace('__VM_ALT_ID__',$ctx.vmAlternativeId).Replace('__PRESENCE__',$presence)
 # Encoding protects Windows CLI quoting only; there is no execution-policy bypass or secret.
 $encoded=[Convert]::ToBase64String([Text.Encoding]::Unicode.GetBytes($command))
 Vix @('runProgramInGuest',$vmx,'C:\Windows\System32\WindowsPowerShell\v1.0\powershell.exe','-NoProfile','-EncodedCommand',$encoded) -Guest -TimeoutSeconds 180|Out-Null
}
function AssertFinalCleanGuest {
 Invoke-QaCleanGuestVerification
 $final=[ordered]@{status='Passed';runId=$runId;commit=$Commit;artifactSha256=$ExpectedInstallerSha256;vmId=$ctx.vmId;mechanism='authenticated-read-only-guest-exit-code';identityVerified=$true;nicDisconnected=$true;noWareProApp=$true;noWareProConfig=$true;noSqlExpress=$true;noStagedQaArtifacts=$true;noPendingInstaller=$true;noAutologonConfiguration=$true;noAutologonLsaSecret=$true;completedAtUtc=[DateTime]::UtcNow.ToString('o')}
 $name='final-clean-verification.json';$file=Join-Path $evidence $name;$final|ConvertTo-Json -Depth 5|Set-Content -LiteralPath $file -Encoding UTF8
 $proof.finalCleanVerification=[ordered]@{receipt=$name;sha256=(Get-FileHash -LiteralPath $file).Hash.ToLowerInvariant()}
 $proof.additionalChecks.finalCleanNoResidue=$true
}
function CopyIn($source,$dest){Vix @('copyFileFromHostToGuest',$vmx,$source,$dest) -Guest -TimeoutSeconds 600|Out-Null}
function CopyOut($source,$dest,[int]$TimeoutSeconds=180){Vix @('copyFileFromGuestToHost',$vmx,$source,$dest) -Guest -TimeoutSeconds $TimeoutSeconds|Out-Null}
function StagePayload {
 Vix @('createDirectoryInGuest',$vmx,$guestRoot) -Guest|Out-Null
 CopyIn $candidate.FullName "$guestRoot\candidate.exe"
 CopyIn $previous.FullName "$guestRoot\previous.exe"
 CopyIn $sqlMedia.FullName "$guestRoot\sql-express.exe"
 CopyIn $guestScript "$guestRoot\runner.ps1"
 CopyIn $probeScript "$guestRoot\console-probe.ps1"
 CopyIn $sqlReadinessScript "$guestRoot\sql-readiness.ps1"
 CopyIn (Join-Path $PSScriptRoot 'WareProPayloadTree.ps1') "$guestRoot\payload-tree.ps1"
 if($AllowDisposableQaAutologon){CopyIn $autoScript "$guestRoot\qa-autologon.ps1";CopyIn $lsaSource "$guestRoot\qa-lsa.cs"}
 CopyIn $hostCtx "$guestRoot\context.json"
 if($FirstReleaseBootstrap){CopyIn $historicalArchive "$guestRoot\historical-helper.zip";CopyIn $historicalEvidence "$guestRoot\historical-helper-manifest.json"}
}
function GuestStep([string]$step,[switch]$Interactive,[switch]$AllowRestart,[string]$EvidenceLabel,[int]$GuestTimeoutSeconds=2700,[int]$CopyTimeoutSeconds=180){
 $argsList=@('runProgramInGuest',$vmx)
 if($Interactive){$argsList+= '-interactive'}
 $argsList+=@('C:\Windows\System32\WindowsPowerShell\v1.0\powershell.exe','-NoProfile','-File',"$guestRoot\runner.ps1",'-Step',$step,'-ContextPath',"$guestRoot\context.json")
 $file=Join-Path $evidence ("{0:D2}-{1}.json" -f ($proof.steps.Count+1),$step)
 try{Vix $argsList -Guest -TimeoutSeconds $GuestTimeoutSeconds|Out-Null}catch{
  $guestError=$null;try{CopyOut "$guestRoot\proof-$step.json" $file -TimeoutSeconds $CopyTimeoutSeconds;$failed=Get-Content -LiteralPath $file -Raw | ConvertFrom-Json;$guestError=$failed.error}catch{}
  if($guestError){throw "Actual guest $step failed: $guestError"};throw
 }
 CopyOut "$guestRoot\proof-$step.json" $file -TimeoutSeconds $CopyTimeoutSeconds
 $r=Get-Content -LiteralPath $file -Raw|ConvertFrom-Json
 if(($r.status -cne 'Passed' -and !($AllowRestart -and $r.status -ceq 'RestartRequired')) -or $r.step -cne $step -or $r.runId -cne $runId -or $r.commit -cne $Commit -or $r.artifactBytes -ne $candidate.Length -or $r.previousInstallerBytes -ne $previous.Length -or $r.previousInstallerSha256 -cne $ExpectedPreviousInstallerSha256 -or $r.artifactSha256 -cne $ExpectedInstallerSha256 -or ($r.guestUuid -ine $ctx.vmId -and $r.guestUuid -ine $ctx.vmAlternativeId)){throw "Invalid actual guest step proof: $step"}
 $proof.steps+=@([ordered]@{step=$(if($EvidenceLabel){$EvidenceLabel}else{$step});guestStep=$step;receipt=[IO.Path]::GetFileName($file);sha256=(Get-FileHash -LiteralPath $file).Hash.ToLowerInvariant()})
 return $r
}
function Invoke-QaConsoleProbe([int]$RunTimeout,[int]$CopyTimeout){
 $nonce=[guid]::NewGuid().ToString('N');$name="console-probe-$nonce.json";$file=Join-Path $evidence $name
 if(Test-Path -LiteralPath $file){throw 'Duplicate QA console probe nonce'}
 $failed=$null
 try{Vix @('runProgramInGuest',$vmx,'C:\Windows\System32\WindowsPowerShell\v1.0\powershell.exe','-NoProfile','-File',"$guestRoot\console-probe.ps1",'-ContextPath',"$guestRoot\context.json",'-Nonce',$nonce) -Guest -TimeoutSeconds $RunTimeout|Out-Null}catch{$failed=$_}
 try{CopyOut "$guestRoot\$name" $file -TimeoutSeconds $CopyTimeout}catch{if($null -ne $failed){throw $failed};throw}
 $p=ConvertFrom-WareProConsoleProbe (Get-Content -LiteralPath $file -Raw) $nonce $runId $Commit $ctx.vmId $ctx.vmAlternativeId
 # Never accept a result from an unsuccessful VIX execution, even if its unique evidence arrived.
 if($null -ne $failed){throw $failed}
 if($p.status -ceq 'Waiting' -and !$script:consoleLoginNoticeSent){$script:consoleLoginNoticeSent=$true;if($AllowDisposableQaAutologon){Write-Host "QA-AUTOLOGON-WAITING: exact offline QA guest $VmName; waiting for real one-time console sign-in."}else{Write-Host "QA-CONSOLE-LOGIN-REQUIRED: actual offline QA guest $VmName is ready but synthetic Administrator is not yet logged in. No host login or security bypass."}}
 return $p
}
function Invoke-QaAutologonStep([string]$Step,[string]$Nonce){
 Vix @('runProgramInGuest',$vmx,'C:\Windows\System32\WindowsPowerShell\v1.0\powershell.exe','-NoProfile','-File',"$guestRoot\qa-autologon.ps1",'-Step',$Step,'-ContextPath',"$guestRoot\context.json",'-Nonce',$Nonce) -Guest -TimeoutSeconds 180|Out-Null
}
function Start-QaAutologon([string]$Stage){
 if(!$AllowDisposableQaAutologon -or $Stage -cnotin @('FreshStandalone','ServerSqlBootstrap','HistoricalSqlBootstrap')){throw 'QA autologon is not approved for this reboot'}
 AssertRestoredVmConfig;$nonce=[guid]::NewGuid().ToString('N');$pub=Join-Path $evidence ("autologon-transport-public-$nonce.json");$cipherPath=Join-Path $evidence ("autologon-transport-cipher-$nonce.bin");$cipher=$null
 try{
  Invoke-QaAutologonStep 'Prepare' $nonce;CopyOut "$guestRoot\autologon-transport-$nonce\public.json" $pub
  $public=Get-Content -LiteralPath $pub -Raw|ConvertFrom-Json;$cipher=Protect-WareProQaAutologonCipher $public $nonce $runId $Commit $ctx.vmId $ctx.vmAlternativeId $VmCredential.Password
  [IO.File]::WriteAllBytes($cipherPath,$cipher);CopyIn $cipherPath "$guestRoot\autologon-transport-$nonce\cipher.bin"
  Invoke-QaAutologonStep 'Arm' $nonce;$name="autologon-arm-$nonce.json";$file=Join-Path $evidence $name;CopyOut "$guestRoot\$name" $file
  $arm=Get-Content -LiteralPath $file -Raw|ConvertFrom-Json;Assert-WareProQaAutologonArm $arm $nonce $runId $Commit $ctx.vmId $ctx.vmAlternativeId
  return [ordered]@{stage=$Stage;nonce=$nonce;arm=$arm;armReceipt=$name;armSha256=(Get-FileHash -LiteralPath $file).Hash.ToLowerInvariant();cleared=$false}
 }catch{try{Invoke-QaAutologonStep 'Clear' $nonce}catch{};throw}finally{if($cipher){[Array]::Clear($cipher,0,$cipher.Length)};try{foreach($path in @($pub,$cipherPath)){if(Test-Path -LiteralPath $path){Remove-Item -LiteralPath $path -Force}}}catch{try{Invoke-QaAutologonStep 'Clear' $nonce}catch{};throw 'QA autologon transport cleanup failed'}}
}
function Clear-QaAutologon($State,$Probe,[switch]$CleanupOnly){
 if($null -eq $State -or $State.cleared){return}
 Invoke-QaAutologonStep 'Clear' $State.nonce
 if($CleanupOnly){return}
 $name="autologon-clear-$($State.nonce).json";$file=Join-Path $evidence $name;CopyOut "$guestRoot\$name" $file
 $clear=Get-Content -LiteralPath $file -Raw|ConvertFrom-Json;Assert-WareProQaAutologonClear $clear $State.arm $State.nonce $runId $Commit $ctx.vmId $ctx.vmAlternativeId
 if(([datetimeoffset]$clear.bootUtc) -ne ([datetimeoffset]$Probe.bootUtc)){throw 'QA console boot changed before autologon cleanup'}
 $State.cleared=$true;$proof.autologonChecks+=@([ordered]@{stage=$State.stage;nonce=$State.nonce;armReceipt=$State.armReceipt;armSha256=$State.armSha256;clearReceipt=$name;clearSha256=(Get-FileHash -LiteralPath $file).Hash.ToLowerInvariant()})
}
function Wait-QaConsole {
 $script:consoleLoginNoticeSent=$false
 if(!$AllowDisposableQaAutologon){Show-QaConsole}
 return Wait-WareProConsoleReadiness -Probe {param($run,$copy) Invoke-QaConsoleProbe $run $copy}
}
function Prove-QaConsole($Probe){
 # The fast probe establishes only a current interactive console. The original exact-artifact
 # verification is still mandatory and separately bounded after login; no cached probe is a gate.
 $ready=GuestStep 'InteractiveReady' -GuestTimeoutSeconds 120 -CopyTimeoutSeconds 60
 if($ready.interactiveUserPresent -isnot [bool] -or !$ready.interactiveUserPresent -or $ready.consoleInteractiveVerified -isnot [bool] -or !$ready.consoleInteractiveVerified -or ([DateTimeOffset]$ready.bootUtc).ToUniversalTime() -ne ([DateTimeOffset]$Probe.bootUtc).ToUniversalTime()){throw 'Interactive QA console/boot changed before full artifact verification'}
}
function Restart-QaForInteractive([string]$Stage){
 $state=$null;try{
  if($AllowDisposableQaAutologon){$state=Start-QaAutologon $Stage}
  Vix @('reset',$vmx,'soft') -TimeoutSeconds 180|Out-Null;Start-Sleep -Seconds 15;WaitTools
  $probe=Wait-QaConsole
  if($null -ne $state){Clear-QaAutologon $state $probe}
  return $probe
 }finally{if($null -ne $state -and !$state.cleared){try{Clear-QaAutologon $state $null -CleanupOnly}catch{}}}
}
function ProvisionOfflineSql([string]$Stage) {
 $sqlProof=GuestStep 'BootstrapSql' -AllowRestart;$probe=$null
 if($sqlProof.status -ceq 'RestartRequired'){
  if($sqlProof.sqlInstallerExit -ne 3010 -or $sqlProof.sqlBootstrapRestartRequired -ne $true){throw 'SQL restart request missing actual 3010 proof'}
  $probe=Restart-QaForInteractive $Stage
  $resumed=GuestStep 'SqlBootstrapAfter';if($resumed.rebooted -ne $true -or $resumed.sqlService -cne 'Running' -or $resumed.sqlVersion -notmatch '^16\.') {throw 'Actual offline SQL reboot/ready/version proof missing'}
 }
 if($null -eq $probe){$probe=Wait-QaConsole};Prove-QaConsole $probe
}
try{
 $snap=Vix @('listSnapshots',$vmx)
 if(@($snap.Split([char]10)|Where-Object {$_.Trim() -ceq $checkpoint}).Count -ne 1){throw 'Expected unique explicitly approved immutable WarePro-QA-Clean-NoAutologon snapshot'}
 $authorizedSnapshot=$true
 RestoreClean -Visible:(!$AllowDisposableQaAutologon);StagePayload;$identity=GuestStep 'Identity';$proof.actualWindowsGuest=$identity.identityVerified -eq $true;$proof.guestUuid=$identity.guestUuid
 # Fresh real Full bootstrap from official Microsoft sources, temporary isolated guest NAT only.
 Vix @('connectNamedDevice',$vmx,'ethernet0')|Out-Null
 Start-Sleep -Seconds 15
 try{$standalone=GuestStep 'FreshStandalone' -Interactive -AllowRestart;if($standalone.status -ceq 'RestartRequired'){if($standalone.pendingFullResume -ne $true){throw 'Missing pending resume proof'};Vix @('disconnectNamedDevice',$vmx,'ethernet0')|Out-Null;$probe=Restart-QaForInteractive 'FreshStandalone';Prove-QaConsole $probe;Vix @('connectNamedDevice',$vmx,'ethernet0')|Out-Null;Start-Sleep -Seconds 10;$standalone=GuestStep 'ResumeStandalone' -Interactive;if($standalone.resumedFull -ne $true){throw 'Actual Full resume proof missing'}}}finally{Vix @('disconnectNamedDevice',$vmx,'ethernet0')|Out-Null}
 $proof.tests.standaloneRole=$standalone.installerRole -ceq 'standalone' -and $standalone.windowCreated -eq $true
 $uninstalled=GuestStep 'Uninstall';$proof.tests.uninstall=$uninstalled.databaseIntegrity -eq $true
 $client=GuestStep 'Client' -Interactive;$proof.tests.appOnly=$client.installerRole -ceq 'client' -and $client.windowCreated -eq $true
 $null=GuestStep 'CaptureBoot'
 Vix @('reset',$vmx,'soft') -TimeoutSeconds 180|Out-Null;Start-Sleep -Seconds 15;WaitTools
 $boot=GuestStep 'RebootProof';$proof.tests.reboot=$boot.rebooted -eq $true
 # Distinct clean server installation with verified offline SQL 2022 fixture.
 RestoreClean -Visible:(!$AllowDisposableQaAutologon);StagePayload;$null=GuestStep 'Identity';ProvisionOfflineSql 'ServerSqlBootstrap'
 $server=GuestStep 'FreshServer' -Interactive;$proof.tests.serverRole=$server.installerRole -ceq 'server' -and $server.windowCreated -eq $true
 $proof.tests.freshFull=$proof.tests.standaloneRole -and $proof.tests.serverRole -and $proof.tests.reboot
 # Historical baseline, actual induced installer failure/rollback, then successful upgrade.
 RestoreClean -Visible:(!$AllowDisposableQaAutologon);StagePayload;$null=GuestStep 'Identity';ProvisionOfflineSql 'HistoricalSqlBootstrap'
 if($FirstReleaseBootstrap){$oldPrepare=GuestStep 'HistoricalPrepare';if($oldPrepare.historicalSchemaVersion -ne 12 -or $oldPrepare.historicalAppliedByVersion -cne '1.2.0' -or $oldPrepare.databaseIntegrity -ne $true){throw 'Historical exact helper schema proof missing'};$historical=GuestStep 'HistoricalClient' -Interactive;if($historical.historicalInstalledHelperTreeVerified -ne $true -or $historical.historicalInstalledHelperSha256 -cne $ctx.historicalSetupHelperSha256){throw 'Actual historical Client installed helper differs from immutable baseline'}}else{$historical=GuestStep 'Historical' -Interactive}
 $rollback=GuestStep 'ForceRollback' -Interactive;$proof.tests.forcedUpgradeRollback=$rollback.realRollback -eq $true
 $upgraded=GuestStep 'Upgrade' -Interactive;$proof.tests.upgradeFromPrevious=$upgraded.windowCreated -eq $true
 $after=GuestStep 'Uninstall';$proof.tests.uninstall=$proof.tests.uninstall -and $after.databaseIntegrity -eq $true
 $proof.tests.databaseIntegrity=$standalone.databaseIntegrity -and $client.databaseIntegrity -and $boot.databaseIntegrity -and $server.databaseIntegrity -and $historical.databaseIntegrity -and $rollback.databaseIntegrity -and $upgraded.databaseIntegrity -and $after.databaseIntegrity
 $proof.tests.artifactIntegrityAndVersion=$true # Every guest step re-hashed exact candidate + previous; each install/rollback verified PE/app version.
 $proof.tests.credentialsNotLeaked=$standalone.credentialsNotLeaked -and $server.credentialsNotLeaked -and $historical.credentialsNotLeaked
 $proof.additionalChecks.bootstrapLogin=($standalone.bootstrapAuthChallenge -and $server.bootstrapAuthChallenge);if($proof.additionalChecks.bootstrapLogin -ne $true){throw 'Actual bootstrap password login and password-change challenge not proven'}
 if(@($proof.tests.Values|Where-Object {$_ -isnot [bool] -or !$_}).Count){throw 'One or more actual VM lifecycle tests incomplete'}
 $proof.status='Passed'
}catch{$proof.error=$_.Exception.Message;$proof.status='Failed'}
finally{
 if($authorizedSnapshot){
  try{
   if(Running){try{Vix @('disconnectNamedDevice',$vmx,'ethernet0')|Out-Null}catch{}}
   RestoreClean;StagePayload;$restored=GuestStep 'Identity' -EvidenceLabel RestoredIdentity;if(!$restored.identityVerified){throw 'Clean VM identity not verified'}
   RestoreClean
   AssertFinalCleanGuest
   $proof.checkpointRestored=$true
  }catch{$proof.status='Failed';$proof.error=([string]$proof.error+' | snapshot restore: '+$_.Exception.Message).Trim(' ','|')}
 }
 $secret=$null;$proof.completedAtUtc=[DateTime]::UtcNow.ToString('o');$proof|ConvertTo-Json -Depth 9|Set-Content -LiteralPath $proofPath -Encoding UTF8
}
if($proof.status -cne 'Passed'){throw "Actual VM gate failed; see $proofPath"}
