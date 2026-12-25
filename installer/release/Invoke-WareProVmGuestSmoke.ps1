
[CmdletBinding()]
param(
 [Parameter(Mandatory)][ValidateSet('Identity','BootstrapSql','SqlBootstrapAfter','InteractiveReady','FreshStandalone','ResumeStandalone','FreshServer','HistoricalPrepare','HistoricalClient','Historical','CaptureBoot','Client','Upgrade','ForceRollback','Uninstall','RebootProof')][string]$Step,
 [Parameter(Mandatory)][string]$ContextPath
)
Set-StrictMode -Version Latest
$ErrorActionPreference='Stop'
$ctx=Get-Content -LiteralPath $ContextPath -Raw | ConvertFrom-Json
$root=Split-Path -Parent $ContextPath
if($root -notmatch '^C:\\WarePro-QA-G5-[a-f0-9]{32}$'){throw 'Invalid disposable guest working directory'}
$runId=[IO.Path]::GetFileName($root).Substring('WarePro-QA-G5-'.Length);if($runId -cne $ctx.runId -or $ctx.commit -cnotmatch '^[a-f0-9]{40}$'){throw 'Guest runId/source commit mismatch'};$proof=[ordered]@{runId=$runId;commit=$ctx.commit;previousInstallerSha256=$ctx.previousInstallerSha256;artifactBytes=[long]$ctx.artifactBytes;previousInstallerBytes=[long]$ctx.previousInstallerBytes;step=$Step;status='Failed';startedAtUtc=[DateTime]::UtcNow.ToString('o');error=$null;artifactSha256=$null;installedVersion=$null;databaseIntegrity=$false;credentialsNotLeaked=$false}
$report=Join-Path $root ("proof-"+$Step+".json")
$log=Join-Path $root ("installer-"+$Step+".log")
$machine=Get-CimInstance Win32_ComputerSystem
$os=Get-CimInstance Win32_OperatingSystem
$uuid=(Get-CimInstance Win32_ComputerSystemProduct).UUID
if($env:COMPUTERNAME -ne 'WAREPRO-QA' -or $machine.Manufacturer -notmatch 'VMware' -or ($uuid -ine $ctx.vmId -and $uuid -ine $ctx.vmAlternativeId) -or $os.Caption -notmatch 'Windows Server|Windows 1[01]'){throw 'Guest identity mismatch'}
$proof.guest=$env:COMPUTERNAME;$proof.guestUuid=$uuid;$proof.guestOs=$os.Caption;$proof.interactiveUserPresent=([string]$machine.UserName -match '^WAREPRO-QA\\Administrator$');if($Step -in @('FreshStandalone','ResumeStandalone','FreshServer','HistoricalClient','Historical','Client','ForceRollback','Upgrade') -and !$proof.interactiveUserPresent){throw 'Interactive QA Administrator desktop unavailable; safe manual guest login required'}
$networkUp=@(Get-NetAdapter -Physical -ErrorAction Stop|Where-Object Status -eq 'Up').Count
if($Step -in @('FreshStandalone','ResumeStandalone') -and $ctx.allowOnlineSql){if($networkUp -ne 1){throw 'Expected exactly one temporary guest NAT adapter for Microsoft SQL bootstrap'}}
elseif($networkUp -ne 0){throw 'Guest NIC must be disconnected outside explicitly approved Full bootstrap'}
$base=Join-Path $env:ProgramFiles 'WarePro'
$app=Join-Path $base 'WarePro.exe'
$settings=Join-Path $env:ProgramData 'WarePro\Config\warepro.settings.json'
$setupLog=Join-Path $env:ProgramData 'WarePro\InstallerLogs\setup-helper.log'
$sql='MSSQL$SQLEXPRESS'
$markerPath=Join-Path $root 'marker.txt'
. (Join-Path $root 'payload-tree.ps1')
$sentinelLeaf="warepro-qa-unmanaged-$runId.txt"
$sentinel=Join-Path $base $sentinelLeaf
$credfile=Join-Path $root 'historical-auth.dpapi.xml'
function Save-HistoricalQaCredential([string]$Secret){
 if(Test-Path -LiteralPath $credfile){throw 'Unexpected existing historical QA credential.'}
 $credential=[pscredential]::new('admin',(ConvertTo-SecureString $Secret -AsPlainText -Force))
 $credential|Export-Clixml -LiteralPath $credfile
 $acl2=Get-Acl -LiteralPath $credfile;$acl2.SetAccessRuleProtection($true,$false)
 foreach($sid in @([Security.Principal.WindowsIdentity]::GetCurrent().User,[Security.Principal.SecurityIdentifier]::new('S-1-5-18'))){$acl2.SetAccessRule([Security.AccessControl.FileSystemAccessRule]::new($sid,'FullControl','Allow'))}
 Set-Acl -LiteralPath $credfile -AclObject $acl2
}
function Confirm-HistoricalQaLogin {
 if(!(Test-Path -LiteralPath $credfile -PathType Leaf)){throw 'Synthetic historical authentication input missing.'}
 $credential=Import-Clixml -LiteralPath $credfile
 try{
  $pw=$credential.GetNetworkCredential().Password
  VerifyBootstrapAuthentication $pw;AssertCredentialNoLeak $pw
  if($proof.bootstrapAuthChallenge -ne $true){throw 'Historical installed authentication challenge not proven.'}
  $proof.historicalBootstrapLogin=$true
 }finally{$pw=$null;$credential=$null}
}
function ConvertTo-QaDigest([byte[]]$Bytes){
 $s=[Security.Cryptography.SHA256]::Create()
 try{return [BitConverter]::ToString($s.ComputeHash($Bytes)).Replace('-','').ToLowerInvariant()}finally{$s.Dispose()}
}
function Confirm-NoPendingCutover {
 $dir=Join-Path $env:ProgramData 'WarePro\BinaryCutover'
 foreach($part in 'journal.json','backup'){
  if(Test-Path -LiteralPath (Join-Path $dir $part)){throw 'A pending binary recovery journal or backup remains; do not mark release ready.'}
 }
 $key='HKLM:\SOFTWARE\WarePro\Installer'
 if(Test-Path -LiteralPath $key){$pending=(Get-ItemProperty -LiteralPath $key).PSObject.Properties['Pending'];if($pending -and $pending.Value -ne 0){throw 'Incomplete setup/reboot remains pending.'}}
 $proof.noPendingCutover=$true
}
function Get-QaConfigEvidence {
 return [ordered]@{fileSha256=(FileHash $settings);aclSha256=(ConvertTo-QaDigest ([Text.Encoding]::UTF8.GetBytes((Get-Acl -LiteralPath $settings).Sddl)))}
}
function Get-QaArpEvidence([string]$ExpectedVersion,[switch]$Absent){
 $reg=[Microsoft.Win32.RegistryKey]::OpenBaseKey([Microsoft.Win32.RegistryHive]::LocalMachine,[Microsoft.Win32.RegistryView]::Registry64)
 try{
  $sub='SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\{47F3016C-70E3-4BEE-A4AF-6934F7CB7626}_is1'
  $key=$reg.OpenSubKey($sub,$false)
  if($Absent){if($key){$key.Dispose();throw 'WarePro Apps & Features registration remains after uninstall.'};return [ordered]@{present=$false}}
  if(!$key){throw 'Correct 64-bit WarePro uninstall registration missing.'}
  try{
    $version=[string]$key.GetValue('DisplayVersion');$install=[string]$key.GetValue('InstallLocation');$command=[string]$key.GetValue('UninstallString')
    if($version -cne $ExpectedVersion -or $install.TrimEnd('\') -ine $base.TrimEnd('\') -or $command.Trim('"') -ine (Join-Path $base 'unins000.exe') -or [string]$key.GetValue('Publisher') -cne 'WarePro'){throw 'Apps & Features entry does not target the installed WarePro version.'}
    $buffer=[IO.MemoryStream]::new();$writer=[IO.BinaryWriter]::new($buffer,[Text.UTF8Encoding]::new($false),$true)
    try{
      [string[]]$names=$key.GetValueNames();[Array]::Sort($names,[StringComparer]::Ordinal)
      foreach($n in $names){
       $writer.Write($n);$kind=$key.GetValueKind($n);$writer.Write([int]$kind)
       $v=$key.GetValue($n,$null,[Microsoft.Win32.RegistryValueOptions]::DoNotExpandEnvironmentNames)
       if($v -is [byte[]]){$writer.Write([int]$v.Length);$writer.Write([byte[]]$v)}
       elseif($v -is [string[]]){$writer.Write([int]$v.Length);foreach($s in $v){$writer.Write([string]$s)}}
       elseif($v -is [int]){$writer.Write([int]$v)}elseif($v -is [long]){$writer.Write([long]$v)}
       elseif($v -is [string]){$writer.Write([string]$v)}else{throw 'Unexpected uninstall registry value kind.'}
      }
      $writer.Flush();$fingerprint=ConvertTo-QaDigest $buffer.ToArray()
    }finally{$writer.Dispose();$buffer.Dispose()}
    return [ordered]@{present=$true;version=$version;uninstallTargetVerified=$true;valuesSha256=$fingerprint}
  }finally{$key.Dispose()}
 }finally{$reg.Dispose()}
}
function Get-QaReleaseDatabaseEvidence([string]$Version,[int]$Schema){
 $c=OpenDb
 try{
  $cmd=$c.CreateCommand();$cmd.CommandTimeout=30
  $cmd.CommandText="SELECT s.Version,s.MinimumClientVersion,s.AppliedByAppVersion,CONVERT(varchar(33),s.UpdatedAt,126),j.Status,j.ExpectedSchema,j.PreparedByVersion,CONVERT(varchar(33),j.PreparedAtUtc,126),CONVERT(varchar(33),j.CompletedAtUtc,126),CONVERT(nvarchar(32),DATABASEPROPERTYEX(DB_NAME(),'Status')),CONVERT(nvarchar(32),DATABASEPROPERTYEX(DB_NAME(),'UserAccess')),CONVERT(nvarchar(32),DATABASEPROPERTYEX(DB_NAME(),'Updateability')) FROM dbo.__WareProSchemaVersion s CROSS JOIN dbo.__WareProUpgradeCutover j WHERE s.Id=1 AND j.Id=1"
  $r=$cmd.ExecuteReader()
  try{
   if(!$r.Read()){throw 'Missing schema or installer journal record.'}
   $v=[ordered]@{schema=[int]$r[0];minimumClient=[string]$r[1];appliedBy=[string]$r[2];schemaStamp=[string]$r[3];journal=[string]$r[4];journalSchema=[int]$r[5];preparedBy=[string]$r[6];preparedStamp=[string]$r[7];completedStamp=[string]$r[8];dbStatus=[string]$r[9];accessMode=[string]$r[10];updateability=[string]$r[11]}
   if($r.Read() -or $v.schema -ne $Schema -or $v.journalSchema -ne $Schema -or $v.minimumClient -cne $Version -or $v.appliedBy -cne $Version -or $v.preparedBy -cne $Version -or $v.journal -cne 'Finalized' -or !$v.schemaStamp -or !$v.preparedStamp -or !$v.completedStamp -or $v.dbStatus -cne 'ONLINE' -or $v.accessMode -cne 'MULTI_USER' -or $v.updateability -cne 'READ_WRITE'){throw 'Installed DB metadata, write access or finalized release journal differs from expected release.'}
   return $v
  }finally{$r.Dispose()}
 }finally{$c.Dispose()}
}
function Save-HistoricalTreeAnchor {
 if(Test-Path -LiteralPath $sentinel){throw 'Unexpected preexisting QA sentinel.'}
 [IO.File]::WriteAllText($sentinel,[guid]::NewGuid().ToString('N'))
 $tree=Get-WareProFileTree $base
 $proof.arp=Get-QaArpEvidence $ctx.previousVersion;$proof.config=Get-QaConfigEvidence
 $proof.databaseRelease=Get-QaReleaseDatabaseEvidence $ctx.previousVersion $ctx.previousSchema
 $proof.historicalTreeSha256=Get-WareProTreeFingerprint $tree;$proof.historicalTreeCount=$tree.Count
 $owned=Join-Path $base 'warepro-payload.json'
 if($ctx.previousVersion -ne '1.2.0'){
   if(!(Test-Path -LiteralPath $owned -PathType Leaf)){throw 'Missing prior installed product ownership manifest.'}
   $prior=Get-Content -LiteralPath $owned -Raw|ConvertFrom-Json
   if($prior.schemaVersion -ne 1 -or $prior.appVersion -cne $ctx.previousVersion){throw 'Invalid prior ownership metadata.'}
   $priorMap=ConvertFrom-WareProTreeEvidence $prior.files
   foreach($p in $priorMap.Keys){if(!$tree.ContainsKey($p) -or $tree[$p].bytes -ne $priorMap[$p].bytes -or $tree[$p].sha256 -cne $priorMap[$p].sha256){throw 'Prior QA installer payload differs from pristine ownership manifest.'}}
   $proof.priorOwnedFiles=@($priorMap.Values)
 }
}
function Confirm-CandidatePayload {
 $path=Join-Path $base 'warepro-payload.json'
 if((FileHash $path) -cne $ctx.payloadManifestSha256){throw 'Installed manifest differs from exact G4 compiler input.'}
 $m=Get-Content -LiteralPath $path -Raw|ConvertFrom-Json
 if($m.schemaVersion -ne 1 -or $m.appVersion -cne $ctx.version){throw 'Installed manifest schema/version mismatch.'}
 $expected=ConvertFrom-WareProTreeEvidence $m.files
 $actual=Get-WareProFileTree $base
 foreach($p in $expected.Keys){
  if(!$actual.ContainsKey($p) -or $actual[$p].sha256 -cne $expected[$p].sha256 -or $actual[$p].bytes -ne $expected[$p].bytes){throw "Installed candidate input differs from G4: $p"}
 }
 $proof.verifiedPayloadManifestSha256=$ctx.payloadManifestSha256;$proof.verifiedPayloadFiles=$expected.Count
 $proof.treeAfterUpgrade=@($actual.Values)
}
function FileHash([string]$path){(Get-FileHash -LiteralPath $path -Algorithm SHA256).Hash.ToLowerInvariant()}
function AssertArtifact($path,$hash,$bytes){
 if(!(Test-Path -LiteralPath $path -PathType Leaf) -or (Get-Item -LiteralPath $path).Length -ne [long]$bytes -or (FileHash $path) -cne $hash){throw 'Guest artifact digest/size mismatch'}
}
function InvokeBounded([string]$path,[string[]]$argsList,[int]$seconds=1200){
 $p=Start-Process -FilePath $path -WorkingDirectory (Split-Path $path -Parent) -ArgumentList $argsList -WindowStyle Hidden -PassThru
 if(!$p.WaitForExit($seconds*1000)){try{Stop-Process -Id $p.Id -Force -ErrorAction Stop}catch{};throw 'Guest installer/SQL process timed out'}
 return $p.ExitCode
}
function OpenDb($catalog='ProductManagementDb'){
 $c=New-Object System.Data.SqlClient.SqlConnection("Data Source=.\SQLEXPRESS;Initial Catalog=$catalog;Integrated Security=SSPI;Encrypt=False;Connect Timeout=15;")
 $c.Open();return ,$c
}
function WaitSqlVersion {
 $deadline=[DateTime]::UtcNow.AddMinutes(7);$reason='SQL service not ready'
 while([DateTime]::UtcNow -lt $deadline){
  $svc=Get-Service -Name $sql -ErrorAction SilentlyContinue
  if($svc -and $svc.Status -eq 'Running'){
   try{$c=OpenDb 'master';try{$cmd=$c.CreateCommand();$cmd.CommandText="SELECT CAST(SERVERPROPERTY('ProductVersion') AS nvarchar(40)) + ' ' + CAST(SERVERPROPERTY('Edition') AS nvarchar(100))";$version=[string]$cmd.ExecuteScalar();if($version -notmatch '^16\.' -or $version -notmatch 'Express Edition'){throw 'Expected SQL Server 2022 Express'};$proof.sqlVersion=$version;$proof.sqlService='Running';return}finally{$c.Dispose()}}catch{$reason=$_.Exception.Message}
  }
  Start-Sleep -Seconds 10
 }
 throw "Actual SQL engine not ready after bounded wait: $reason"
}
function Get-QaExistingSqlReadiness([int]$BudgetSeconds){
 $watch=[Diagnostics.Stopwatch]::StartNew();$obs=[ordered]@{status='Pending';reason='SQL startup not ready';startedAtUtc=[DateTime]::UtcNow.ToString('o');completedAtUtc=$null;phase='service';serviceExists=$false;serviceState='Unknown';startMode='Unknown';sqlProcessCount=0;networkDisconnected=($networkUp -eq 0);sqlVersion=$null;masterReady=$false;targetExists=$null;targetState=$null;targetReady=$false;sqlErrorNumber=$null}
 function ProbeSeconds { $remaining=[Math]::Floor($BudgetSeconds-$watch.Elapsed.TotalSeconds);if($remaining -lt 2){throw [TimeoutException]::new('Read-only SQL probe attempt budget expired')};return [int][Math]::Min(5,$remaining-1) }
 $master=$null;$target=$null
 try{
  if(!$obs.networkDisconnected){$obs.status='Terminal';$obs.reason='Guest NIC unexpectedly connected';return $obs}
  $services=@(Get-CimInstance Win32_Service -Filter "Name='MSSQL`$SQLEXPRESS'" -OperationTimeoutSec (ProbeSeconds) -ErrorAction Stop)
  if($services.Count -ne 1){$obs.status='Terminal';$obs.reason='Expected existing SQL Express service missing or ambiguous';return $obs}
  $obs.serviceExists=$true;$obs.serviceState=[string]$services[0].State;$obs.startMode=[string]$services[0].StartMode;$obs.sqlProcessCount=@(Get-Process sqlservr -ErrorAction SilentlyContinue).Count
  if($obs.startMode -cne 'Auto'){$obs.status='Terminal';$obs.reason='Expected existing SQL service is not configured automatic';return $obs}
  if($obs.serviceState -cne 'Running'){if($obs.serviceState -cin @('Stopped','Start Pending')){$obs.reason='Automatic SQL service has not started yet'}else{$obs.status='Terminal';$obs.reason='Unexpected existing SQL service state'};return $obs}
  $obs.phase='master';$timeout=ProbeSeconds;$master=New-Object System.Data.SqlClient.SqlConnection("Data Source=.\SQLEXPRESS;Initial Catalog=master;Integrated Security=SSPI;Encrypt=False;Connect Timeout=$timeout;");$master.Open();$obs.masterReady=$true
  $obs.phase='version';$cmd=$master.CreateCommand();$cmd.CommandTimeout=ProbeSeconds;$cmd.CommandText="SELECT CAST(SERVERPROPERTY('ProductVersion') AS nvarchar(40)) + ' ' + CAST(SERVERPROPERTY('Edition') AS nvarchar(100))";$obs.sqlVersion=[string]$cmd.ExecuteScalar()
  if($obs.sqlVersion -notmatch '^16\.' -or $obs.sqlVersion -notmatch 'Express Edition'){$obs.status='Terminal';$obs.reason='Expected SQL Server 2022 Express version not present';return $obs}
  $obs.phase='target-state';$cmd.CommandTimeout=ProbeSeconds;$cmd.CommandText="SELECT state_desc FROM sys.databases WHERE name=N'ProductManagementDb'";$value=$cmd.ExecuteScalar();$obs.targetExists=($null -ne $value -and $value -isnot [DBNull])
  if(!$obs.targetExists){$obs.status='Terminal';$obs.reason='Expected persisted synthetic database missing';return $obs}
  $obs.targetState=[string]$value
  if($obs.targetState -ceq 'RECOVERING'){$obs.reason='Existing synthetic database recovering';return $obs}
  if($obs.targetState -cne 'ONLINE'){$obs.status='Terminal';$obs.reason='Existing synthetic database has unexpected non-ONLINE state';return $obs}
  $obs.phase='target-query';$timeout=ProbeSeconds;$target=New-Object System.Data.SqlClient.SqlConnection("Data Source=.\SQLEXPRESS;Initial Catalog=ProductManagementDb;Integrated Security=SSPI;Encrypt=False;Connect Timeout=$timeout;");$target.Open();$query=$target.CreateCommand();$query.CommandTimeout=ProbeSeconds;$query.CommandText='SELECT TOP (1) 1 FROM sys.tables';$null=$query.ExecuteScalar();$obs.targetReady=$true;$obs.status='Ready';$obs.reason='Actual SQL service, version, master, ONLINE existing target and target query ready';return $obs
 }catch{
  $ex=$_.Exception;$number=$null;$budgetExpired=$false
  for($i=0;$i -lt 5 -and $null -ne $ex;$i++){if($ex -is [TimeoutException]){$budgetExpired=$true};if($ex -is [System.Data.SqlClient.SqlException]){$number=$ex.Number;break};$ex=$ex.InnerException}
  $obs.sqlErrorNumber=$number
  if($budgetExpired -or ($null -ne $number -and $number -in @(-2,233,258,10053,10054,10060,10061,17142))){$obs.status='Pending';$obs.reason='Bounded transient SQL readiness/transport timeout'}
  else{$obs.status='Terminal';$obs.reason='Read-only SQL readiness probe failed with non-transient error'}
  return $obs
 }finally{if($target){$target.Dispose()};if($master){$master.Dispose()};$obs.completedAtUtc=[DateTime]::UtcNow.ToString('o')}
}
function Get-QaSqlStartupEventSummary {
 # Do not put raw event messages or connection details into receipts. Only known SCM SQL-related event metadata.
 try{$events=@(Get-WinEvent -FilterHashtable @{LogName='System';ProviderName='Service Control Manager';StartTime=$os.LastBootUpTime;Id=@(7000,7001,7009,7011,7023,7024,7031,7034,7036)} -MaxEvents 100 -ErrorAction Stop);$rows=@($events|Where-Object {$_.Message -match '(?i)MSSQL\$SQLEXPRESS|SQL Server \(SQLEXPRESS\)'}|Select-Object -First 20|ForEach-Object {[ordered]@{eventId=$_.Id;recordId=$_.RecordId;timeUtc=$_.TimeCreated.ToUniversalTime().ToString('o')}});return [ordered]@{available=$true;events=$rows}}
 catch{return [ordered]@{available=$false;events=@()}}
}
function CheckDb([switch]$CreateMarker){
 $c=OpenDb
 try{
  $cmd=$c.CreateCommand();$cmd.CommandTimeout=180
  $cmd.CommandText="SELECT COUNT(*) FROM dbo.AppUser WHERE Username=N'admin' AND IsActive=1 AND PasswordHash IS NOT NULL"
  if([int]$cmd.ExecuteScalar() -ne 1){throw 'Synthetic provisioned admin missing'}
  if($CreateMarker){
   if(Test-Path -LiteralPath $markerPath){throw 'Marker exists before fresh test'}
   $marker=[guid]::NewGuid().ToString('N')
   $cmd.CommandText="CREATE TABLE dbo.WareProQaGuard(Id int PRIMARY KEY,Marker nvarchar(64) NOT NULL); INSERT dbo.WareProQaGuard VALUES(1,@m);"
   [void]$cmd.Parameters.Add('@m',[Data.SqlDbType]::NVarChar,64);$cmd.Parameters['@m'].Value=$marker;[void]$cmd.ExecuteNonQuery()
   [IO.File]::WriteAllText($markerPath,$marker)
   $cmd.Parameters.Clear()
  }
  $marker=[IO.File]::ReadAllText($markerPath)
  $cmd.CommandText='SELECT Marker FROM dbo.WareProQaGuard WHERE Id=1'
  if(([string]$cmd.ExecuteScalar()) -cne $marker){throw 'Synthetic upgrade/rollback marker lost'}
  $cmd.CommandText="DBCC CHECKDB (N'ProductManagementDb') WITH NO_INFOMSGS,ALL_ERRORMSGS"
  $reader=$cmd.ExecuteReader();try{if($reader.Read()){throw 'DBCC CHECKDB returned errors'}}finally{$reader.Dispose()}
  $proof.databaseIntegrity=$true
 }finally{$c.Dispose()}
}
function AssertFresh([switch]$SqlAllowed){
 if((Test-Path -LiteralPath $base) -or (Test-Path -LiteralPath (Join-Path $env:ProgramData 'WarePro'))){throw 'Clean snapshot contains WarePro app/config or residue'}
 $svc=Get-Service -Name $sql -ErrorAction SilentlyContinue
 if(!$SqlAllowed -and $svc){throw 'Expected clean guest without SQL Express'}
 if($svc){
  $c=OpenDb 'master';try{$cmd=$c.CreateCommand();$cmd.CommandText="SELECT DB_ID(N'ProductManagementDb')";if($cmd.ExecuteScalar() -isnot [DBNull]){throw 'Clean SQL snapshot contains existing WarePro database'}}finally{$c.Dispose()}
 }
}
function AssertRuntime([string]$expected,[switch]$Window){
 if(!(Test-Path -LiteralPath $app -PathType Leaf)){throw 'Installed WarePro missing'}
 $v=(Get-Item -LiteralPath $app).VersionInfo
 $stable=([version]$expected).ToString(3)
 if($v.ProductVersion -cnotmatch ('^'+[regex]::Escape($stable)+'(?:\+[a-fA-F0-9]{40,64})?$') -or ([version]$v.FileVersion).ToString(3) -cne $stable -or ([version]$v.FileVersion).Revision -gt 0){throw 'Installed version mismatch'}
 if($expected -ceq $ctx.version -and $v.ProductVersion -cne ($ctx.version+'+'+$ctx.commit)){throw 'Installed product version/embedded full source commit must match candidate exactly'};$proof.installedVersion=$v.ProductVersion
 $raw=Get-Content -LiteralPath $settings -Raw;$cfg=$raw|ConvertFrom-Json
 if($cfg.schemaVersion -ne 1 -or $cfg.database.authentication -ne 'Windows' -or $cfg.database.encrypt -ne $false -or $raw -match '(?i)(?:"(?:Password|Pwd)"\s*:|(?:Password|Pwd)\s*[:=])'){throw 'Installed configuration invalid/secret field'}
 if(Test-Path -LiteralPath (Join-Path $base 'warepro.settings.json')){throw 'Configuration incorrectly stored in Program Files'}
 $helper=Join-Path $base 'Setup\WarePro.SetupHelper.exe'
 $helperLog=Join-Path $root ("probe-"+$Step+".log")
 $helperExit=InvokeBounded $helper @('test-connection','--config',('"' + $settings + '"'),'--mode','app-only','--log',('"'+$helperLog+'"')) 180
 $proof.installedHelperConnectionExit=$helperExit
 if($helperExit -ne 0){throw 'Installed helper database connection failed'}
 if($Window){
  $p=Start-Process -FilePath $app -PassThru
  try{$end=[DateTime]::UtcNow.AddSeconds(120);do{Start-Sleep -Seconds 1;$p.Refresh();if($p.HasExited){throw 'App exited during launch'}}while($p.MainWindowHandle -eq [IntPtr]::Zero -and [DateTime]::UtcNow -lt $end);if($p.MainWindowHandle -eq [IntPtr]::Zero){throw 'No actual WPF window after install'};$proof.windowCreated=$true}
  finally{if(!$p.HasExited){[void]$p.CloseMainWindow();if(!$p.WaitForExit(5000)){Stop-Process -Id $p.Id -Force}}}
 }
}
function VerifyBootstrapAuthentication([string]$secret){
 Add-Type -AssemblyName UIAutomationClient;Add-Type -AssemblyName UIAutomationTypes;Add-Type -AssemblyName System.Windows.Forms
 $ae=[Windows.Automation.AutomationElement];$ts=[Windows.Automation.TreeScope];$ct=[Windows.Automation.ControlType]
 $p=Start-Process -FilePath $app -WorkingDirectory $base -PassThru
 try{
  $end=[DateTime]::UtcNow.AddSeconds(180);$userEdit=$null;$passEdit=$null;$login=$null
  do{
   Start-Sleep -Seconds 1;$p.Refresh();if($p.HasExited){throw 'App exited before synthetic bootstrap login'}
   if($p.MainWindowHandle -eq [IntPtr]::Zero){continue}
   $rootElement=$ae::FromHandle($p.MainWindowHandle)
   if(!$rootElement){continue}
   foreach($el in $rootElement.FindAll($ts::Descendants,[Windows.Automation.Condition]::TrueCondition)){
    try{
     $c=$el.Current
     if($c.ControlType -eq $ct::Edit){if($c.IsPassword){$passEdit=$el}else{$userEdit=$el}}
     if($c.ControlType -eq $ct::Button){$norm=($c.Name.Normalize([Text.NormalizationForm]::FormD) -replace '\p{Mn}','').Replace([char]0x0110,'D').Replace([char]0x0111,'d');if($norm -match '^(?i:sign in|log in|dang nhap)$' -and $c.IsEnabled){$login=$el}}
    }catch{}
   }
  }while((!$userEdit -or !$passEdit -or !$login) -and [DateTime]::UtcNow -lt $end)
  if(!$userEdit -or !$passEdit -or !$login){throw 'Actual WPF login controls not found/enabled in guest'}
  $userEdit.GetCurrentPattern([Windows.Automation.ValuePattern]::Pattern).SetValue('admin')
  # Password remains confined to synthetic guest, never clipboard, file or log.
  $passEdit.SetFocus()
  $focused=$ae::FocusedElement.Current
  if($focused.ProcessId -ne $p.Id -or !$focused.IsPassword){throw 'Refuse to type synthetic secret into wrong control'}
  [Windows.Forms.SendKeys]::SendWait($secret)
  $login.GetCurrentPattern([Windows.Automation.InvokePattern]::Pattern).Invoke()
  $cond=[Windows.Automation.PropertyCondition]::new($ae::ProcessIdProperty,$p.Id)
  $end=[DateTime]::UtcNow.AddSeconds(90);$found=$false
  do{
   Start-Sleep -Seconds 1;$p.Refresh();if($p.HasExited){throw 'App exited during synthetic bootstrap login'}
   foreach($win in $ae::RootElement.FindAll($ts::Children,$cond)){
    $ids=@($win.FindAll($ts::Descendants,[Windows.Automation.Condition]::TrueCondition)|ForEach-Object {try{$_.Current.AutomationId}catch{}})
    if($ids -contains 'CurrentPasswordBox' -and $ids -contains 'NewPasswordBox' -and $ids -contains 'ConfirmPasswordBox'){$found=$true;break}
   }
  }while(!$found -and [DateTime]::UtcNow -lt $end)
  if(!$found){throw 'Successful synthetic bootstrap login did not reach mandatory password-change dialog'}
  $proof.bootstrapAuthChallenge=$true
 }finally{if(!$p.HasExited){[void]$p.CloseMainWindow();if(!$p.WaitForExit(5000)){Stop-Process -Id $p.Id -Force}}}
}
function AssertCredentialNoLeak([string]$secret){
 foreach($folder in @($root,(Split-Path $settings -Parent),(Split-Path $setupLog -Parent),(Join-Path $env:LOCALAPPDATA 'WarePro'))){
  if(Test-Path -LiteralPath $folder){
   foreach($f in @(Get-ChildItem -LiteralPath $folder -File -Recurse | Where-Object Extension -in '.log','.txt','.json')){
    if(Select-String -LiteralPath $f.FullName -SimpleMatch $secret -Quiet){throw 'Synthetic credential leaked to config/log'}
   }
  }
 }
 $proof.credentialsNotLeaked=$true
}
function VerifyHistoricalHelperTree([string]$directory){
 if(!$ctx.firstReleaseBootstrap -or $ctx.previousBaselineCommit -cnotmatch '^[a-f0-9]{40}$'){throw 'Historical helper fixture is first-release-only'}
 $manifestPath=Join-Path $root 'historical-helper-manifest.json'
 if((FileHash $manifestPath) -cne $ctx.historicalHelperManifestSha256){throw 'Historical helper manifest digest mismatch'}
 $manifest=Get-Content -LiteralPath $manifestPath -Raw|ConvertFrom-Json
 $rows=@($manifest.helper.files)
 if($rows.Count -ne $ctx.historicalHelperFileCount -or $manifest.helper.count -ne $rows.Count -or @($manifest.helper.missingCompilerInput).Count){throw 'Historical helper manifest mismatch'}
 $seen=@{};$total=[long]0
 foreach($row in $rows){
  if($row.compilerLogInput -ne $true -or [IO.Path]::IsPathRooted($row.file) -or $row.file -match '(^|[\\/])\.\.([\\/]|$)' -or $seen.ContainsKey($row.file)){throw 'Unsafe historical helper manifest entry'}
  $seen[$row.file]=$true;$target=[IO.Path]::GetFullPath((Join-Path $directory $row.file));if(!$target.StartsWith($directory+'\',[StringComparison]::OrdinalIgnoreCase)){throw 'Historical helper path escape'}
  AssertArtifact $target $row.sha256 $row.bytes;$total+=[long]$row.bytes
 }
 if($total -ne $ctx.historicalHelperBytes -or @(Get-ChildItem -LiteralPath $directory -Recurse -File).Count -ne $rows.Count){throw 'Historical helper tree has missing/extra files'}
 return (FileHash (Join-Path $directory 'WarePro.SetupHelper.exe'))
}
function ProvisionHistoricalDatabase {
 if(!$ctx.firstReleaseBootstrap -or $ctx.previousVersion -ne '1.2.0'){throw 'Only approved historical v1.2 fixture allowed'}
 AssertFresh -SqlAllowed
 $archive=Join-Path $root 'historical-helper.zip';AssertArtifact $archive $ctx.historicalHelperArchiveSha256 $ctx.historicalHelperArchiveBytes
 $folder=Join-Path $root 'historical-helper';if(Test-Path -LiteralPath $folder){throw 'Historical fixture already present'}
 Expand-Archive -LiteralPath $archive -DestinationPath $folder
 $hash=VerifyHistoricalHelperTree $folder;if($hash -cne $ctx.historicalSetupHelperSha256){throw 'Historical helper executable digest mismatch'}
 $helper=Join-Path $folder 'WarePro.SetupHelper.exe';$config=Join-Path $root 'historical.settings.json';$hlog=Join-Path $root 'historical-helper.log'
 $common=@('--config',('"'+$config+'"'),'--log',('"'+$hlog+'"'))
 if((InvokeBounded $helper (@('write-config','--server','.\SQLEXPRESS','--database','ProductManagementDb','--auth','Windows','--role','Standalone','--initial-data','None','--encrypt','false')+$common) 180) -ne 0){throw 'Historical exact helper write-config failed'}
 $rng=[Security.Cryptography.RandomNumberGenerator]::Create();try{$b=New-Object byte[] 24;$rng.GetBytes($b);$password='Qa8!'+[BitConverter]::ToString($b).Replace('-','')}finally{$rng.Dispose()}
 $secretPath=Join-Path $root ('old-helper-secret-'+[guid]::NewGuid().ToString('N'));[IO.File]::WriteAllBytes($secretPath,[byte[]]@())
 try{
  $acl=Get-Acl -LiteralPath $secretPath;$acl.SetAccessRuleProtection($true,$false);foreach($sid in @([Security.Principal.WindowsIdentity]::GetCurrent().User,[Security.Principal.SecurityIdentifier]::new('S-1-5-18'),[Security.Principal.SecurityIdentifier]::new('S-1-5-32-544'))){$acl.SetAccessRule([Security.AccessControl.FileSystemAccessRule]::new($sid,'FullControl','Allow'))};Set-Acl -LiteralPath $secretPath -AclObject $acl
  [IO.File]::WriteAllText($secretPath,$password,(New-Object Text.UTF8Encoding($false)))
  if((InvokeBounded $helper (@('prepare-database','--app-version','1.2.0','--expected-schema','12','--bootstrap-secret-file',('"'+$secretPath+'"'))+$common) 300) -ne 0){throw 'Historical exact helper prepare schema12 failed'}
  if(Test-Path -LiteralPath $secretPath){throw 'Historical direct helper did not consume private staging secret'}
  if((InvokeBounded $helper (@('finalize-database','--app-version','1.2.0','--expected-schema','12')+$common) 300) -ne 0){throw 'Historical exact helper finalize failed'}
  $c=OpenDb;try{$cmd=$c.CreateCommand();$cmd.CommandText="SELECT CAST(Version AS nvarchar(10))+':'+AppliedByAppVersion FROM dbo.__WareProSchemaVersion WHERE Id=1";$schema=[string]$cmd.ExecuteScalar();if($schema -cne '12:1.2.0'){throw 'Historical schema/version mismatch'}}finally{$c.Dispose()}
  CheckDb -CreateMarker;AssertCredentialNoLeak $password
  Save-HistoricalQaCredential $password
  $proof.historicalProvisioning='verified-historical-helper-plus-actual-client';$proof.historicalHelperManifestSha256=$ctx.historicalHelperManifestSha256;$proof.historicalHelperArchiveSha256=$ctx.historicalHelperArchiveSha256;$proof.historicalCompilerLogSha256=$ctx.historicalCompilerLogSha256;$proof.historicalSetupHelperSha256=$hash;$proof.historicalSchemaVersion=12;$proof.historicalAppliedByVersion='1.2.0'
 }finally{if(Test-Path -LiteralPath $secretPath){Remove-Item -LiteralPath $secretPath -Force};$password=$null}
}
function RunFull([string]$installer,[bool]$historical,[string]$role,[switch]$AllowRestart){
 $rng=[Security.Cryptography.RandomNumberGenerator]::Create();try{$b=New-Object byte[] 24;$rng.GetBytes($b);$secret='Qa8!'+([BitConverter]::ToString($b).Replace('-',''))}finally{$rng.Dispose()}
 $secretFile=Join-Path $root ('bootstrap-'+[guid]::NewGuid().ToString('N')+'.secret')
 [IO.File]::WriteAllBytes($secretFile,[byte[]]@())
 try{
  $acl=Get-Acl -LiteralPath $secretFile;$acl.SetAccessRuleProtection($true,$false)
  foreach($sid in @([Security.Principal.WindowsIdentity]::GetCurrent().User,[Security.Principal.SecurityIdentifier]::new('S-1-5-18'),[Security.Principal.SecurityIdentifier]::new('S-1-5-32-544'))){$acl.SetAccessRule([Security.AccessControl.FileSystemAccessRule]::new($sid,'FullControl','Allow'))}
  Set-Acl -LiteralPath $secretFile -AclObject $acl
  [IO.File]::WriteAllText($secretFile,$secret,(New-Object Text.UTF8Encoding($false)))
  $callerInputHash=FileHash $secretFile;$callerInputAcl=(Get-Acl -LiteralPath $secretFile).Sddl
  $type=if($historical -and $ctx.legacyRoles){'full'}else{$role}
  $code=InvokeBounded $installer @('/VERYSILENT','/SUPPRESSMSGBOXES','/NORESTART','/RESTARTEXITCODE=3010',("/TYPE="+$type),'/WAREPROLAN=false',('/WAREPROBOOTSTRAPSECRETFILE="'+$secretFile+'"'),('/LOG="'+$log+'"')) 2400
  if(!(Test-Path -LiteralPath $secretFile) -or (FileHash $secretFile) -cne $callerInputHash -or (Get-Acl -LiteralPath $secretFile).Sddl -cne $callerInputAcl){throw 'Installer changed or consumed caller-owned bootstrap input'};$proof.callerSecretFileUnchanged=$true
  if($code -eq 3010){if(!$AllowRestart){throw 'Full installer requires reboot/resume; do not mark Passed without resume'};$properties=Get-ItemProperty -LiteralPath 'HKLM:\SOFTWARE\WarePro\Installer' -ErrorAction Stop;if($properties.Pending -ne 1){throw 'Expected pending Full installer resume flag'};$proof.status='RestartRequired';$proof.pendingFullResume=$true;[IO.File]::WriteAllText((Join-Path $root 'resume-boot-before.txt'),$os.LastBootUpTime.ToUniversalTime().ToString('o'));return}
  if($code -ne 0){throw "Full installer failed exit $code"}
  AssertRuntime $(if($historical){$ctx.previousVersion}else{$ctx.version}) -Window
  if(!$historical -or !$ctx.legacyRoles){$actual=(Get-Content -LiteralPath $settings -Raw|ConvertFrom-Json).deploymentRole;if($actual -ine $role){throw 'Installer actual deployment role differs from requested role'}}
  CheckDb -CreateMarker
  if(!$historical){VerifyBootstrapAuthentication $secret;if($proof.bootstrapAuthChallenge -ne $true){throw 'Actual bootstrap login mandatory password-change challenge not proven'}}
  if($historical){Save-HistoricalQaCredential $secret;Confirm-HistoricalQaLogin;Save-HistoricalTreeAnchor}
  AssertCredentialNoLeak $secret
 }finally{if(Test-Path -LiteralPath $secretFile){Remove-Item -LiteralPath $secretFile -Force}}
}
$candidate=Join-Path $root 'candidate.exe';$previous=Join-Path $root 'previous.exe'
try{
 AssertArtifact $candidate $ctx.artifactSha256 $ctx.artifactBytes
 AssertArtifact $previous $ctx.previousInstallerSha256 $ctx.previousInstallerBytes
 $proof.artifactSha256=$ctx.artifactSha256
 switch($Step){
  Identity {AssertFresh;$proof.identityVerified=$true}
  BootstrapSql {
   AssertFresh
   $media=Join-Path $root 'sql-express.exe';AssertArtifact $media $ctx.sqlMediaSha256 $ctx.sqlMediaBytes
   $extract=Join-Path $root 'sql-media';New-Item -ItemType Directory -Path $extract|Out-Null; if((InvokeBounded $media @(('/X:'+$extract),'/QS') 600) -ne 0){throw 'Offline SQL media extraction failed'}; $setup=Join-Path $extract 'setup.exe';if(!(Test-Path -LiteralPath $setup -PathType Leaf)){throw 'Extracted official SQL setup.exe missing'};$sig=Get-AuthenticodeSignature -LiteralPath $setup;if($sig.Status -ne 'Valid' -or $sig.SignerCertificate.Subject -notmatch 'O=Microsoft Corporation'){throw 'Extracted SQL setup.exe signature is not valid Microsoft'}; $code=InvokeBounded $setup @('/Q','/ACTION=Install','/FEATURES=SQLEngine','/INSTANCENAME=SQLEXPRESS','/ADDCURRENTUSERASSQLADMIN=True','/SQLSVCACCOUNT="NT AUTHORITY\NETWORK SERVICE"','/SQLSVCSTARTUPTYPE=Automatic','/TCPENABLED=0','/NPENABLED=0','/UpdateEnabled=False','/SUPPRESSPRIVACYSTATEMENTNOTICE=True','/IACCEPTSQLSERVERLICENSETERMS') 1800
   $proof.sqlInstallerExit=$code
   if($code -eq 3010){[IO.File]::WriteAllText((Join-Path $root 'offline-sql-boot-before.txt'),$os.LastBootUpTime.ToUniversalTime().ToString('o'));$proof.status='RestartRequired';$proof.sqlBootstrapRestartRequired=$true;break}
   if($code -ne 0){throw "Offline SQL fixture installer returned $code"}
   WaitSqlVersion
  }
  SqlBootstrapAfter {
   $before=[DateTime]::Parse([IO.File]::ReadAllText((Join-Path $root 'offline-sql-boot-before.txt'))).ToUniversalTime()
   if($os.LastBootUpTime.ToUniversalTime() -le $before){throw 'Offline SQL 3010 guest reboot did not occur'}
   $proof.priorBootUtc=$before.ToString('o');$proof.bootUtc=$os.LastBootUpTime.ToUniversalTime().ToString('o');$proof.rebooted=$true
   WaitSqlVersion
   AssertFresh -SqlAllowed
  }
  InteractiveReady {
   if(!$proof.interactiveUserPresent){throw 'Guest console Administrator must log in interactively after reboot; no autologon or bypass'}
   $proof.consoleInteractiveVerified=$true;$proof.bootUtc=$os.LastBootUpTime.ToUniversalTime().ToString('o')
  }
  FreshStandalone {AssertFresh;RunFull $candidate $false 'standalone' -AllowRestart;$proof.installerRole='standalone'}
  ResumeStandalone { $pending=Get-ItemProperty -LiteralPath 'HKLM:\SOFTWARE\WarePro\Installer' -ErrorAction Stop;if($pending.Pending -ne 1){throw 'No actual pending Full install to resume'};$before=[DateTime]::Parse([IO.File]::ReadAllText((Join-Path $root 'resume-boot-before.txt'))).ToUniversalTime();if($os.LastBootUpTime.ToUniversalTime() -le $before){throw 'SQL restart prerequisite not actually completed'};$c=OpenDb 'master';try{$cmd=$c.CreateCommand();$cmd.CommandText="SELECT DB_ID(N'ProductManagementDb')";if($cmd.ExecuteScalar() -isnot [DBNull]){throw 'Pending SQL restart unexpectedly already provisioned WarePro DB'}}finally{$c.Dispose()};$offset=if(Test-Path -LiteralPath $setupLog){(Get-Content -LiteralPath $setupLog -Raw).Length}else{0};RunFull $candidate $false 'standalone';if(Test-Path -LiteralPath 'HKLM:\SOFTWARE\WarePro\Installer'){$prop=(Get-ItemProperty -LiteralPath 'HKLM:\SOFTWARE\WarePro\Installer' -ErrorAction Stop).PSObject.Properties['Pending'];if($prop -and $prop.Value -eq 1){throw 'Full resume still pending'}};$after=Get-Content -LiteralPath $setupLog -Raw;if($after.Length -lt $offset){throw 'Full resume log rotated'};$delta=$after.Substring($offset);$prepared=$delta.IndexOf('command=prepare-database exit=0');$finalized=$delta.IndexOf('command=finalize-database exit=0');if($prepared -lt 0 -or $finalized -le $prepared){throw 'Actual resume prepare/finalize sequence missing'};$proof.installerRole='standalone';$proof.resumedFull=$true }
  FreshServer {AssertFresh -SqlAllowed;RunFull $candidate $false 'server';$proof.installerRole='server'}
  HistoricalPrepare {ProvisionHistoricalDatabase}
  HistoricalClient {
   if(!$ctx.firstReleaseBootstrap -or $ctx.previousVersion -ne '1.2.0' -or (Test-Path -LiteralPath $base) -or (Test-Path -LiteralPath $settings)){throw 'Expected clean historical app install target with helper-provisioned DB only'}
   CheckDb
   $code=InvokeBounded $previous @('/VERYSILENT','/SUPPRESSMSGBOXES','/NORESTART','/RESTARTEXITCODE=3010','/TYPE=app-only','/WAREPROSERVER=".\SQLEXPRESS"','/WAREPRODATABASE=ProductManagementDb','/WAREPROAUTH=Windows',('/LOG="'+$log+'"'))
   if($code -ne 0){throw "Actual historical AppOnly installer exit $code"}
   AssertRuntime $ctx.previousVersion -Window;if($proof.installedVersion -cne ('1.2.0+'+$ctx.previousBaselineCommit)){throw 'Historical installed PE source commit mismatch'}
   $installedHelperHash=VerifyHistoricalHelperTree (Join-Path $base 'Setup');if($installedHelperHash -cne $ctx.historicalSetupHelperSha256){throw 'Installed historical helper differs from original manifest-proven helper'}
   CheckDb;$proof.historicalProvisioning='verified-historical-helper-plus-actual-client';$proof.historicalInstalledHelperSha256=$installedHelperHash;$proof.historicalInstalledHelperTreeVerified=$true;$proof.installerRole='historical-client'
   Confirm-HistoricalQaLogin;Save-HistoricalTreeAnchor
  }
  Historical {AssertFresh -SqlAllowed;RunFull $previous $true 'standalone';$proof.installerRole='historical'}
  CaptureBoot { [IO.File]::WriteAllText((Join-Path $root 'boot-before.txt'),$os.LastBootUpTime.ToUniversalTime().ToString('o'));CheckDb }
  Client {
   if(Test-Path -LiteralPath $app){throw 'Client test must follow complete uninstallation'}
   $before=Get-Content -LiteralPath $settings -Raw|ConvertFrom-Json
   $code=InvokeBounded $candidate @('/VERYSILENT','/SUPPRESSMSGBOXES','/NORESTART','/RESTARTEXITCODE=3010','/TYPE=client','/WAREPROSERVER=".\SQLEXPRESS"','/WAREPRODATABASE=ProductManagementDb','/WAREPROAUTH=Windows',('/LOG="'+$log+'"'))
   if($code -ne 0){throw "Client installer failed exit $code"}
   AssertRuntime $ctx.version -Window;CheckDb;$after=Get-Content -LiteralPath $settings -Raw|ConvertFrom-Json;if($after.deploymentRole -cne 'Client' -or $after.initialDataProfile -cne 'None' -or ($after.database|ConvertTo-Json -Compress) -cne ($before.database|ConvertTo-Json -Compress) -or ($after.updates|ConvertTo-Json -Compress) -cne ($before.updates|ConvertTo-Json -Compress)){throw 'Client role must change role only without losing database/updates config'};$proof.installerRole='client'
  }
  ForceRollback {
   AssertRuntime $ctx.previousVersion
   CheckDb
   $before=FileHash $settings
   $locked=Join-Path $base 'WarePro.Core.dll'
   if(!(Test-Path -LiteralPath $locked)){throw 'Cannot create actual controlled file-lock fault'}
   $oldCore=FileHash $locked;$oldApp=FileHash $app
   $oldAcl=(Get-Acl -LiteralPath $settings).Sddl
   $oldTree=Get-WareProFileTree $base
   if(!$oldTree.ContainsKey($sentinelLeaf)){throw 'Historical unmanaged sentinel missing before rollback.'}
   $offset=if(Test-Path -LiteralPath $setupLog){(Get-Content -LiteralPath $setupLog -Raw).Length}else{0}
   $fh=[IO.File]::Open($locked,'Open','Read','Read')
   try{$code=InvokeBounded $candidate @('/VERYSILENT','/SUPPRESSMSGBOXES','/NOCLOSEAPPLICATIONS','/NORESTART','/RESTARTEXITCODE=3010','/TYPE=client','/WAREPROMODE=upgrade',('/LOG="'+$log+'"')) 900}finally{$fh.Dispose()}
   if($code -in @(0,3010)){throw 'Fault injection did not force installer failure'}
   $after=Get-Content -LiteralPath $setupLog -Raw
   if($after.Length -lt $offset){throw 'Setup log rotated unexpectedly'}
   $delta=$after.Substring($offset)
   $prepared=$delta.IndexOf('command=prepare-database exit=0')
   if($delta.Contains('command=rollback-database exit=')){throw 'Upgrade invoked unbound database rollback.'};$rolled=$delta.IndexOf('command=rollback-database-bound exit=0')
   if($prepared -lt 0 -or $rolled -le $prepared){throw 'Real post-prepare rollback not proven in fresh helper log'}
   $binaryPrep=$delta.IndexOf('command=prepare-binary-cutover exit=0')
   $binaryRollback=$delta.IndexOf('command=rollback-binary-cutover exit=0')
   if($binaryPrep -lt 0 -or $binaryPrep -ge $prepared -or $binaryRollback -le $rolled){throw 'Actual binary + database rollback sequence missing.'}
   $proof.databaseRollbackCommand='rollback-database-bound';$proof.cutoverExit=[int]$code;$proof.logSequence=@($binaryPrep,$prepared,$rolled,$binaryRollback)
   if((FileHash $settings) -cne $before -or (Get-Acl -LiteralPath $settings).Sddl -cne $oldAcl){throw 'Failed upgrade modified settings or its ACL.'}
   Confirm-NoPendingCutover
   $proof.settingsAclPreserved=$true;$proof.arp=Get-QaArpEvidence $ctx.previousVersion;$proof.config=Get-QaConfigEvidence
   $proof.databaseRelease=Get-QaReleaseDatabaseEvidence $ctx.previousVersion $ctx.previousSchema
   $newTree=Get-WareProFileTree $base
   Assert-WareProFileTreeEqual $oldTree $newTree
   $proof.treeBefore=@($oldTree.Values);$proof.treeAfter=@($newTree.Values)
   if((FileHash $locked) -cne $oldCore -or (FileHash $app) -cne $oldApp){throw 'Failed upgrade failed to restore exact historical app/Core files'};$proof.historicalCoreSha256=$oldCore;$proof.historicalAppSha256=$oldApp;$proof.historicalFingerprintsRestored=$true
   AssertRuntime $ctx.previousVersion -Window;CheckDb
   try{Confirm-HistoricalQaLogin}finally{if(Test-Path -LiteralPath $credfile){Remove-Item -LiteralPath $credfile -Force}}
   $proof.realRollback=$true
  }
  Upgrade {
   AssertRuntime $ctx.previousVersion
   $before=FileHash $settings;$offset=(Get-Content -LiteralPath $setupLog -Raw).Length
   $code=InvokeBounded $candidate @('/VERYSILENT','/SUPPRESSMSGBOXES','/CLOSEAPPLICATIONS','/NORESTART','/RESTARTEXITCODE=3010','/TYPE=client','/WAREPROMODE=upgrade',('/LOG="'+$log+'"'))
   if($code -ne 0){throw "Upgrade failed exit $code"}
   if((FileHash $settings) -cne $before){throw 'Upgrade modified settings'}
   $newLog=Get-Content -LiteralPath $setupLog -Raw;if($newLog.Length -le $offset){throw 'No fresh positive-cutover log.'}
   $delta=$newLog.Substring($offset);$last=-1;$positions=@()
   foreach($command in 'prepare-binary-cutover','prepare-database','verify-binary-cutover','finalize-database','finalize-binary-cutover'){
    $pos=$delta.IndexOf("command=$command exit=0");if($pos -le $last){throw "Missing or unordered successful cutover phase: $command"};$positions+=$pos;$last=$pos
   }
   $proof.logSequence=$positions;Confirm-NoPendingCutover
   AssertRuntime $ctx.version -Window;CheckDb;Confirm-CandidatePayload
   $proof.arp=Get-QaArpEvidence $ctx.version;$proof.config=Get-QaConfigEvidence
   $proof.databaseRelease=Get-QaReleaseDatabaseEvidence $ctx.version $ctx.candidateSchema
   if(!(Test-Path -LiteralPath $sentinel -PathType Leaf)){throw 'Upgrade removed unmanaged data.'};$proof.unmanagedSentinelSha256=FileHash $sentinel
  }
  Uninstall {
   $uninstaller=Join-Path $base 'unins000.exe';if(!(Test-Path -LiteralPath $uninstaller)){throw 'Actual uninstaller absent'}
   $before=Get-QaConfigEvidence;$hadSentinel=Test-Path -LiteralPath $sentinel -PathType Leaf
   $null=Get-QaArpEvidence $ctx.version
   $code=InvokeBounded $uninstaller @('/VERYSILENT','/SUPPRESSMSGBOXES','/NORESTART','/RESTARTEXITCODE=3010',('/LOG="'+$log+'"'))
   $proof.config=Get-QaConfigEvidence;$proof.arp=Get-QaArpEvidence $ctx.version -Absent
   if($code -ne 0 -or (Test-Path -LiteralPath $app) -or $proof.config.fileSha256 -cne $before.fileSha256 -or $proof.config.aclSha256 -cne $before.aclSha256){throw 'Uninstall failed or changed protected configuration/ACL.'}
   if($hadSentinel){$proof.unmanagedSentinelSha256=FileHash $sentinel}
   $proof.databaseRelease=Get-QaReleaseDatabaseEvidence $ctx.version $ctx.candidateSchema
   if((Get-Service -Name $sql).Status -ne 'Running'){throw 'Uninstall removed shared SQL service'}
   CheckDb
  }
  RebootProof {
   $previousBoot=[DateTime]::Parse([IO.File]::ReadAllText((Join-Path $root 'boot-before.txt'))).ToUniversalTime()
   if($os.LastBootUpTime.ToUniversalTime() -le $previousBoot){throw 'Guest did not actually reboot'}
   . (Join-Path $root 'sql-readiness.ps1')
   $proof.priorBootUtc=$previousBoot.ToString('o');$proof.bootUtc=$os.LastBootUpTime.ToUniversalTime().ToString('o')
   $proof.rebootSqlReadiness=Wait-WareProExistingDatabaseReady -Probe {param($seconds) Get-QaExistingSqlReadiness $seconds}
   if($proof.rebootSqlReadiness.status -cne 'Passed'){$proof.sqlStartupEvents=Get-QaSqlStartupEventSummary;throw "Existing SQL database not ready after actual reboot: $($proof.rebootSqlReadiness.reason)"}
   AssertRuntime $ctx.version;CheckDb;$proof.rebooted=$true
  }
 }
 if($proof.status -ne 'RestartRequired'){$proof.status='Passed'}
}catch{$proof.error=$_.Exception.Message;throw}
finally{$proof.completedAtUtc=[DateTime]::UtcNow.ToString('o');$proof|ConvertTo-Json -Depth 6|Set-Content -LiteralPath $report -Encoding UTF8}
