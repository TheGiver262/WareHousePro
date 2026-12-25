# QA-only helpers: validated public key + protected in-process ciphertext; no native LSA calls on host.
function Assert-WareProQaAutologonReceiptSchema($Receipt,[string[]]$Extra){
 $known=@('status','runId','nonce','commit','guestUuid','guest','offline','bootUtc','completedAtUtc')+$Extra
 if($Receipt -isnot [pscustomobject] -and $Receipt -isnot [System.Collections.IDictionary]){throw 'QA autologon receipt is not an object'}
 $names=if($Receipt -is [System.Collections.IDictionary]){@($Receipt.Keys)}else{@($Receipt.PSObject.Properties.Name)}
 if($names.Count -ne $known.Count -or @($names|Where-Object {$_ -cnotin $known}).Count -or @($known|Where-Object {$_ -cnotin $names}).Count){throw 'QA autologon receipt has unknown/missing fields'}
}
function Assert-WareProQaAutologonIdentity($Receipt,[string]$ExpectedStatus,[string]$Nonce,[string]$RunId,[string]$Commit,[string]$VmId,[string]$VmAlternativeId){
 if($null -eq $Receipt -or $Receipt.status -cne $ExpectedStatus -or $Receipt.nonce -cne $Nonce -or $Receipt.runId -cne $RunId -or $Receipt.commit -cne $Commit -or $Receipt.guest -cne 'WAREPRO-QA' -or ($Receipt.guestUuid -ine $VmId -and $Receipt.guestUuid -ine $VmAlternativeId) -or $Receipt.offline -isnot [bool] -or !$Receipt.offline){throw 'QA autologon receipt identity/status/offline mismatch'}
 $boot=[datetimeoffset]$Receipt.bootUtc;$completed=[datetimeoffset]$Receipt.completedAtUtc;if($boot.Offset -ne [timespan]::Zero -or $completed.Offset -ne [timespan]::Zero -or $completed -lt $boot){throw 'QA autologon boot/completion timestamps invalid'}
}
function Protect-WareProQaAutologonCipher($Public,[string]$Nonce,[string]$RunId,[string]$Commit,[string]$VmId,[string]$VmAlternativeId,[Security.SecureString]$Password){
 Assert-WareProQaAutologonReceiptSchema $Public @('modulus','exponent','algorithm')
 Assert-WareProQaAutologonIdentity $Public 'Prepared' $Nonce $RunId $Commit $VmId $VmAlternativeId
 if($Public.algorithm -cne 'RSA3072-OAEP-SHA256' -or $Public.modulus -isnot [string] -or $Public.exponent -isnot [string] -or !$Password -or $Password.Length -lt 1 -or $Password.Length -gt 126){throw 'Invalid QA autologon public key or synthetic credential size'}
 $p=[Security.Cryptography.RSAParameters]::new();$p.Modulus=[Convert]::FromBase64String($Public.modulus);$p.Exponent=[Convert]::FromBase64String($Public.exponent)
 if($p.Modulus.Length -ne 384 -or [Convert]::ToBase64String($p.Modulus) -cne $Public.modulus -or [Convert]::ToBase64String($p.Exponent) -cne 'AQAB'){throw 'Unexpected QA RSA key parameters'}
 $rsa=[Security.Cryptography.RSA]::Create();$ptr=[IntPtr]::Zero;$clear=[byte[]]::new($Password.Length*2)
 try{$rsa.ImportParameters($p);if($rsa.KeySize -ne 3072){throw 'QA RSA size mismatch'};$ptr=[Runtime.InteropServices.Marshal]::SecureStringToGlobalAllocUnicode($Password);[Runtime.InteropServices.Marshal]::Copy($ptr,$clear,0,$clear.Length);$cipher=$rsa.Encrypt($clear,[Security.Cryptography.RSAEncryptionPadding]::OaepSHA256);if($cipher.Length -ne 384){throw 'Unexpected QA ciphertext length'};return ,$cipher}finally{[Array]::Clear($clear,0,$clear.Length);if($ptr -ne [IntPtr]::Zero){[Runtime.InteropServices.Marshal]::ZeroFreeGlobalAllocUnicode($ptr)};$rsa.Dispose()}
}
function Assert-WareProQaAutologonArm($Receipt,[string]$Nonce,[string]$RunId,[string]$Commit,[string]$VmId,[string]$VmAlternativeId){
 Assert-WareProQaAutologonReceiptSchema $Receipt @('autoLogonCount','lsaProtected','plaintextRegistryAbsent','transportDeleted')
 Assert-WareProQaAutologonIdentity $Receipt 'Armed' $Nonce $RunId $Commit $VmId $VmAlternativeId
 if($Receipt.autoLogonCount -isnot [long] -and $Receipt.autoLogonCount -isnot [int]){throw 'QA autologon count type invalid'};if($Receipt.autoLogonCount -ne 1){throw 'QA autologon must be one-time'}
 foreach($n in 'lsaProtected','plaintextRegistryAbsent','transportDeleted'){if($Receipt.$n -isnot [bool] -or !$Receipt.$n){throw "QA autologon arming proof missing: $n"}}
}
function Assert-WareProQaAutologonClear($Receipt,$Arm,[string]$Nonce,[string]$RunId,[string]$Commit,[string]$VmId,[string]$VmAlternativeId){
 Assert-WareProQaAutologonReceiptSchema $Receipt @('priorBootUtc','rebooted','interactiveUserPresent','lsaSecretAbsent','plaintextRegistryAbsent','autoLogonDisabled','transportDeleted','stateDeleted')
 Assert-WareProQaAutologonIdentity $Receipt 'Cleared' $Nonce $RunId $Commit $VmId $VmAlternativeId
 foreach($n in 'rebooted','interactiveUserPresent','lsaSecretAbsent','plaintextRegistryAbsent','autoLogonDisabled','transportDeleted','stateDeleted'){if($Receipt.$n -isnot [bool] -or !$Receipt.$n){throw "QA autologon cleanup/login proof missing: $n"}}
 $before=[datetimeoffset]$Receipt.priorBootUtc;$boot=[datetimeoffset]$Receipt.bootUtc;if($before -ne [datetimeoffset]$Arm.bootUtc -or $boot -le $before){throw 'QA autologon actual new boot not verified'}
}
