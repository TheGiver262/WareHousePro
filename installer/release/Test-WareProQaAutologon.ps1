#Requires -Version 7
# Pure synthetic proof/transport/source checks; never calls native LSA on host or opens a VM.
Set-StrictMode -Version Latest;$ErrorActionPreference='Stop'
. "$PSScriptRoot/VmQaAutologon.ps1"
function Confirm([bool]$ok,[string]$label){if(!$ok){throw "QA autologon assertion failed: $label"}}
function Reject([scriptblock]$code,[string]$label){$thrown=$false;try{& $code|Out-Null}catch{$thrown=$true};Confirm $thrown $label}
$rsa=[Security.Cryptography.RSA]::Create(3072);$p=$rsa.ExportParameters($false);$nonce='a'*32;$run='b'*32;$commit='c'*40;$id=[guid]::NewGuid().ToString();$boot='2026-12-24T00:01:00.0000000Z';$end='2026-12-24T00:02:00.0000000Z'
$pub=[pscustomobject]@{status='Prepared';nonce=$nonce;runId=$run;commit=$commit;guest='WAREPRO-QA';guestUuid=$id;offline=$true;bootUtc=$boot;completedAtUtc=$end;algorithm='RSA3072-OAEP-SHA256';modulus=[Convert]::ToBase64String($p.Modulus);exponent=[Convert]::ToBase64String($p.Exponent)}
$pwd=ConvertTo-SecureString 'synthetic-test-only' -AsPlainText -Force
try{$cipher=Protect-WareProQaAutologonCipher $pub $nonce $run $commit $id $id $pwd;$clear=$rsa.Decrypt($cipher,[Security.Cryptography.RSAEncryptionPadding]::OaepSHA256);$expected=[Text.Encoding]::Unicode.GetBytes('synthetic-test-only');try{Confirm ([Linq.Enumerable]::SequenceEqual[byte]($clear,$expected)) 'actual RSA3072 OAEP-SHA256 synthetic roundtrip'}finally{[Array]::Clear($clear,0,$clear.Length);[Array]::Clear($expected,0,$expected.Length);[Array]::Clear($cipher,0,$cipher.Length)}
 $bad=$pub|ConvertTo-Json|ConvertFrom-Json;$bad.offline=$false;Reject {Protect-WareProQaAutologonCipher $bad $nonce $run $commit $id $id $pwd} 'online guest cannot receive password cipher'
 $bad=$pub|ConvertTo-Json|ConvertFrom-Json;$bad.nonce='0'*32;Reject {Protect-WareProQaAutologonCipher $bad $nonce $run $commit $id $id $pwd} 'stale nonce cannot receive password cipher'
 $bad=$pub|ConvertTo-Json|ConvertFrom-Json;$bad.guestUuid=[guid]::NewGuid().ToString();Reject {Protect-WareProQaAutologonCipher $bad $nonce $run $commit $id $id $pwd} 'wrong guest cannot receive password cipher'
 $bad=$pub|ConvertTo-Json|ConvertFrom-Json;$bad.modulus='AA==';Reject {Protect-WareProQaAutologonCipher $bad $nonce $run $commit $id $id $pwd} 'wrong RSA key size rejected'
 $bad=$pub|ConvertTo-Json|ConvertFrom-Json;$bad|Add-Member -NotePropertyName unexpected -NotePropertyValue 'x';Reject {Protect-WareProQaAutologonCipher $bad $nonce $run $commit $id $id $pwd} 'unexpected public key field rejected'
}finally{$rsa.Dispose();$pwd.Dispose()}
$guest=Get-Content "$PSScriptRoot/Invoke-WareProVmQaAutologon.ps1" -Raw;$hostSource=Get-Content "$PSScriptRoot/Invoke-WareProVmSmoke.ps1" -Raw;$native=Get-Content "$PSScriptRoot/WareProQaLsaSecret.cs" -Raw
Confirm ($guest -match 'allowDisposableQaAutologon' -and $guest -match 'Get-NetAdapter' -and $guest -match 'PartOfDomain' -and $guest -match 'PrivateDir') 'guest opt-in, offline, local identity and private transport guard'
Confirm ($guest -match 'ProtectedData\]::Protect' -and $guest -match 'OaepSHA256' -and $guest -match 'RemoveTransport' -and $guest -match 'AutoLogonCount'',1' -and $guest -notmatch 'SetValue\(''DefaultPassword''') 'protected one-time setting, no plaintext registry password'
Confirm ($native -match 'LsaStorePrivateData' -and $native -match 'LsaRetrievePrivateData' -and $native -match 'Array.Clear\(passwordUtf16' -and $native -notmatch 'PtrToString') 'native secret storage, presence only, secure buffer cleanup'
Confirm ($hostSource -match '\[switch\]\$AllowDisposableQaAutologon' -and $hostSource -match 'Clear-QaAutologon \$state \$probe' -and $hostSource -match 'noAutologonLsaSecret=\$true') 'host explicit opt-in, cleanup before continuation and final LSA proof'
'Protected QA autologon transport and source contracts passed (synthetic password only; no VM/host LSA mutation).'
