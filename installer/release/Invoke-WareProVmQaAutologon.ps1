[CmdletBinding()]
param([Parameter(Mandatory)][ValidateSet('Prepare','Arm','Clear')][string]$Step,[Parameter(Mandatory)][string]$ContextPath,[Parameter(Mandatory)][ValidatePattern('^[a-f0-9]{32}$')][string]$Nonce)
Set-StrictMode -Version Latest
$ErrorActionPreference='Stop'
$root=Split-Path -Parent $ContextPath
if($root -notmatch '^C:\\WarePro-QA-G5-[a-f0-9]{32}$'){throw 'Invalid QA autologon working directory'}
$ctx=Get-Content -LiteralPath $ContextPath -Raw|ConvertFrom-Json;$runId=[IO.Path]::GetFileName($root).Substring('WarePro-QA-G5-'.Length)
if($ctx.runId -cne $runId -or $ctx.commit -cnotmatch '^[a-f0-9]{40}$' -or $ctx.allowDisposableQaAutologon -isnot [bool] -or !$ctx.allowDisposableQaAutologon){throw 'QA autologon not explicitly authorized for this run'}
$machine=Get-CimInstance Win32_ComputerSystem;$os=Get-CimInstance Win32_OperatingSystem;$uuid=(Get-CimInstance Win32_ComputerSystemProduct).UUID
if($env:COMPUTERNAME -cne 'WAREPRO-QA' -or $machine.Manufacturer -notmatch 'VMware' -or ($uuid -ine $ctx.vmId -and $uuid -ine $ctx.vmAlternativeId) -or $os.Caption -notmatch '^Microsoft Windows (?:Server|1[01])' -or [Security.Principal.WindowsIdentity]::GetCurrent().Name -ine 'WAREPRO-QA\Administrator' -or $machine.PartOfDomain){throw 'QA autologon guest/user identity mismatch'}
if(@(Get-NetAdapter -Physical -ErrorAction Stop|Where-Object Status -eq 'Up').Count -ne 0){throw 'QA autologon requires offline guest'}
Add-Type -Path (Join-Path $root 'qa-lsa.cs') -ErrorAction Stop
Add-Type -AssemblyName System.Security -ErrorAction Stop
$reg=[Microsoft.Win32.Registry]::LocalMachine.OpenSubKey('SOFTWARE\Microsoft\Windows NT\CurrentVersion\Winlogon',$true)
if(!$reg){throw 'QA Winlogon key unavailable'}
$dir=Join-Path $root ('autologon-transport-'+$Nonce);$statePath=Join-Path $root ('autologon-state-'+$Nonce+'.json');$receiptPath=Join-Path $root ('autologon-'+$Step.ToLowerInvariant()+'-'+$Nonce+'.json')
$entropy=[Text.Encoding]::UTF8.GetBytes("WarePro-QA|$runId|$Nonce");$rsaFields=@('D','DP','DQ','Exponent','InverseQ','Modulus','P','Q')
function ZeroBytes([byte[]]$b){if($null -ne $b){[Array]::Clear($b,0,$b.Length)}}
function CheckNoAutologon {
 if($reg.GetValueNames() -contains 'DefaultPassword' -or [string]$reg.GetValue('AutoAdminLogon','0') -ne '0' -or [string]$reg.GetValue('AutoLogonCount',0) -ne '0' -or [WareProQaLsaSecret]::Exists()){throw 'Unexpected existing QA autologon or plaintext registry credential'}
}
function PrivateDir {
 if(!(Test-Path -LiteralPath $dir -PathType Container) -or ((Get-Item -LiteralPath $dir).Attributes -band [IO.FileAttributes]::ReparsePoint)){throw 'QA autologon private transport directory invalid'}
 $acl=Get-Acl -LiteralPath $dir;$allowed=@([Security.Principal.WindowsIdentity]::GetCurrent().User.Value,'S-1-5-18','S-1-5-32-544')
 if(!$acl.AreAccessRulesProtected){throw 'QA transport ACL inheritance unexpected'}
 foreach($rule in $acl.GetAccessRules($true,$true,[Security.Principal.SecurityIdentifier])){if($rule.IsInherited -or $rule.AccessControlType -ne [Security.AccessControl.AccessControlType]::Allow -or $rule.IdentityReference.Value -notin $allowed){throw 'Unexpected QA transport ACL'} }
}
function MakePrivateDir {
 if(Test-Path -LiteralPath $dir){throw 'QA transport nonce already exists'}
 $null=New-Item -Path $dir -ItemType Directory
 $acl=New-Object Security.AccessControl.DirectorySecurity;$acl.SetAccessRuleProtection($true,$false)
 foreach($sid in @([Security.Principal.WindowsIdentity]::GetCurrent().User.Value,'S-1-5-18','S-1-5-32-544')){$identity=[Security.Principal.SecurityIdentifier]::new($sid);$rule=[Security.AccessControl.FileSystemAccessRule]::new($identity,[Security.AccessControl.FileSystemRights]::FullControl,([Security.AccessControl.InheritanceFlags]::ContainerInherit -bor [Security.AccessControl.InheritanceFlags]::ObjectInherit),[Security.AccessControl.PropagationFlags]::None,[Security.AccessControl.AccessControlType]::Allow);$acl.AddAccessRule($rule)}
 Set-Acl -LiteralPath $dir -AclObject $acl;PrivateDir
}
function SafeTransportFile([string]$name){if($name -cnotin @('public.json','private.dpapi','cipher.bin')){throw 'Unrecognized QA transport filename'};PrivateDir;$p=Join-Path $dir $name;if(!(Test-Path -LiteralPath $p -PathType Leaf) -or ((Get-Item -LiteralPath $p).Attributes -band [IO.FileAttributes]::ReparsePoint)){throw 'QA transport file missing or redirected'};return $p}
function RemoveTransport {
 if(!(Test-Path -LiteralPath $dir)){return};PrivateDir
 foreach($name in 'public.json','private.dpapi','cipher.bin'){$p=Join-Path $dir $name;if(Test-Path -LiteralPath $p){$p=SafeTransportFile $name;Remove-Item -LiteralPath $p -Force}}
 if(@(Get-ChildItem -LiteralPath $dir -Force).Count -ne 0){throw 'Unexpected transport residue'};Remove-Item -LiteralPath $dir -Force
 if(Test-Path -LiteralPath $dir){throw 'QA transport deletion failed'}
}
function WriteJson([string]$Path,$Object){if(Test-Path -LiteralPath $Path){throw 'Duplicate QA evidence path'};$Object|ConvertTo-Json -Depth 5|Set-Content -LiteralPath $Path -Encoding UTF8}
function IdentityReceipt([string]$status){return [ordered]@{status=$status;runId=$runId;nonce=$Nonce;commit=$ctx.commit;guestUuid=$uuid;guest='WAREPRO-QA';offline=$true;bootUtc=$os.LastBootUpTime.ToUniversalTime().ToString('o');completedAtUtc=[DateTime]::UtcNow.ToString('o')}}
function RestoreRegistry($state){
 # Disable first; clear the protected secret even if later values fail to restore.
 $reg.SetValue('AutoAdminLogon','0',[Microsoft.Win32.RegistryValueKind]::String)
 $reg.DeleteValue('AutoLogonCount',$false)
 [WareProQaLsaSecret]::Clear()
 if($reg.GetValueNames() -contains 'DefaultPassword'){throw 'Unexpected plaintext Winlogon password value; do not read or preserve it'}
 foreach($n in 'DefaultUserName','DefaultDomainName'){$saved=$state.previous.$n;if($saved.exists){$reg.SetValue($n,[string]$saved.value,[Microsoft.Win32.RegistryValueKind]::String)}else{$reg.DeleteValue($n,$false)}}
 CheckNoAutologon
}
function ReadState {
 if(!(Test-Path -LiteralPath $statePath -PathType Leaf) -or ((Get-Item -LiteralPath $statePath).Attributes -band [IO.FileAttributes]::ReparsePoint)){throw 'QA autologon state missing or redirected'}
 $s=Get-Content -LiteralPath $statePath -Raw|ConvertFrom-Json
 if($s.runId -cne $runId -or $s.nonce -cne $Nonce -or $s.commit -cne $ctx.commit -or $s.guestUuid -ine $uuid){throw 'QA autologon state mismatch'}
 foreach($n in 'DefaultUserName','DefaultDomainName'){$v=$s.previous.$n;if($v.exists -isnot [bool] -or ($v.exists -and ([string]$v.value -notin @('Administrator','WAREPRO-QA','')))){throw 'QA prior non-secret login setting invalid'}}
 return $s
}
try {
 if($Step -ceq 'Prepare'){
  CheckNoAutologon;MakePrivateDir
  $rsa=$null;$secretParams=$null;$raw=$null;$protected=$null;$ms=$null;$writer=$null
  try{
   $rsa=[Security.Cryptography.RSACng]::new(3072);$secretParams=$rsa.ExportParameters($true)
   $ms=New-Object IO.MemoryStream;$writer=[IO.BinaryWriter]::new($ms)
   foreach($n in $rsaFields){$b=[byte[]]$secretParams.$n;$writer.Write([int]$b.Length);$writer.Write($b)};$writer.Flush();$raw=$ms.ToArray()
   $protected=[Security.Cryptography.ProtectedData]::Protect($raw,$entropy,[Security.Cryptography.DataProtectionScope]::CurrentUser);[IO.File]::WriteAllBytes((Join-Path $dir 'private.dpapi'),$protected)
   $pub=IdentityReceipt 'Prepared';$pub.modulus=[Convert]::ToBase64String($secretParams.Modulus);$pub.exponent=[Convert]::ToBase64String($secretParams.Exponent);$pub.algorithm='RSA3072-OAEP-SHA256';WriteJson (Join-Path $dir 'public.json') $pub
  }finally{ZeroBytes $raw;ZeroBytes $protected;if($secretParams){foreach($n in $rsaFields){ZeroBytes $secretParams.$n}};if($ms){ZeroBytes ($ms.GetBuffer())};if($writer){$writer.Dispose()}elseif($ms){$ms.Dispose()};if($rsa){$rsa.Dispose()}}
 }elseif($Step -ceq 'Arm'){
  CheckNoAutologon;PrivateDir
  $previous=[ordered]@{};foreach($n in 'DefaultUserName','DefaultDomainName'){$exists=$reg.GetValueNames() -contains $n;$value=if($exists){[string]$reg.GetValue($n)}else{''};if($exists -and ($value -notin @('Administrator','WAREPRO-QA','') -or $reg.GetValueKind($n) -ne [Microsoft.Win32.RegistryValueKind]::String)){throw 'Unexpected prior QA logon setting'};$previous[$n]=[ordered]@{exists=[bool]$exists;value=$value}}
  $state=IdentityReceipt 'Arming';$state.previous=$previous;$state.armed=$false;WriteJson $statePath $state
  $private=$null;$raw=$null;$cipher=$null;$password=$null;$rsa=$null;$ms=$null;$reader=$null;$params=[Security.Cryptography.RSAParameters]::new()
  try{
   $private=[IO.File]::ReadAllBytes((SafeTransportFile 'private.dpapi'));$cipher=[IO.File]::ReadAllBytes((SafeTransportFile 'cipher.bin'));if($cipher.Length -ne 384 -or $private.Length -gt 16384){throw 'QA transport payload size invalid'}
   $raw=[Security.Cryptography.ProtectedData]::Unprotect($private,$entropy,[Security.Cryptography.DataProtectionScope]::CurrentUser);$ms=[IO.MemoryStream]::new($raw);$reader=[IO.BinaryReader]::new($ms)
   foreach($n in $rsaFields){$len=$reader.ReadInt32();if($len -le 0 -or $len -gt 512){throw 'QA protected key size invalid'};$bytes=$reader.ReadBytes($len);if($bytes.Length -ne $len){throw 'QA protected key truncated'};$params.$n=$bytes};if($ms.Position -ne $ms.Length){throw 'QA protected key extra bytes'}
   $rsa=[Security.Cryptography.RSACng]::new(3072);$rsa.ImportParameters($params);$password=$rsa.Decrypt($cipher,[Security.Cryptography.RSAEncryptionPadding]::OaepSHA256)
   [WareProQaLsaSecret]::Set($password)
   $reg.SetValue('DefaultUserName','Administrator',[Microsoft.Win32.RegistryValueKind]::String);$reg.SetValue('DefaultDomainName','WAREPRO-QA',[Microsoft.Win32.RegistryValueKind]::String);$reg.SetValue('AutoLogonCount',1,[Microsoft.Win32.RegistryValueKind]::DWord)
   $reg.SetValue('AutoAdminLogon','1',[Microsoft.Win32.RegistryValueKind]::String)
   if([string]$reg.GetValue('AutoAdminLogon') -cne '1' -or $reg.GetValue('AutoLogonCount') -ne 1 -or ($reg.GetValueNames() -contains 'DefaultPassword') -or ![WareProQaLsaSecret]::Exists()){throw 'QA autologon arming verification failed'}
   RemoveTransport
   $state.armed=$true;$state|ConvertTo-Json -Depth 5|Set-Content -LiteralPath $statePath -Encoding UTF8
   $proof=IdentityReceipt 'Armed';$proof.autoLogonCount=1;$proof.lsaProtected=$true;$proof.plaintextRegistryAbsent=$true;$proof.transportDeleted=$true;WriteJson $receiptPath $proof
  }catch{try{RestoreRegistry (ReadState);RemoveTransport;Remove-Item -LiteralPath $statePath -Force}catch{};throw 'QA protected autologon arming failed'}finally{ZeroBytes $private;ZeroBytes $raw;ZeroBytes $cipher;ZeroBytes $password;foreach($n in $rsaFields){ZeroBytes $params.$n};if($reader){$reader.Dispose()}elseif($ms){$ms.Dispose()};if($rsa){$rsa.Dispose()}}
 }else{
  if(!(Test-Path -LiteralPath $statePath)){CheckNoAutologon;RemoveTransport;return}
  $state=ReadState;$before=[datetimeoffset]$state.bootUtc;$newBoot=[datetimeoffset]$os.LastBootUpTime.ToUniversalTime();$interactive=([string]$machine.UserName -match '^WAREPRO-QA\\Administrator$')
  RestoreRegistry $state;RemoveTransport;Remove-Item -LiteralPath $statePath -Force;CheckNoAutologon
  $proof=IdentityReceipt 'Cleared';$proof.priorBootUtc=$before.UtcDateTime.ToString('o');$proof.rebooted=($newBoot -gt $before);$proof.interactiveUserPresent=[bool]$interactive;$proof.lsaSecretAbsent=$true;$proof.plaintextRegistryAbsent=$true;$proof.autoLogonDisabled=$true;$proof.transportDeleted=!(Test-Path -LiteralPath $dir);$proof.stateDeleted=!(Test-Path -LiteralPath $statePath);WriteJson $receiptPath $proof
 }
}finally{$reg.Dispose();ZeroBytes $entropy}
