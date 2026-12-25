#Requires -Version 7.2
# Deterministic simulation only. Never opens VMware or reads credentials.
Set-StrictMode -Version Latest
$ErrorActionPreference='Stop'
. "$PSScriptRoot/VmConsoleWait.ps1"
function Assert([bool]$Value,[string]$Message){if(!$Value){throw "ASSERT: $Message"}}
function Rejected([scriptblock]$Code,[string]$Match){try{& $Code|Out-Null;throw 'Unexpected acceptance'}catch{Assert ($_.Exception.Message -match $Match) ('Expected rejection: '+$Match)}}
$nonce='a'*32;$runId='b'*32;$commit='c'*40;$id='6afc4d56-89c4-12e1-382b-c96945b99287';$alternate='564dfc6a-c489-e112-382b-c96945b99287'
$good=[ordered]@{nonce=$nonce;runId=$runId;commit=$commit;status='Ready';guest='WAREPRO-QA';guestUuid=$id;guestOs='Microsoft Windows Server 2022 Standard Evaluation';bootUtc='2026-12-25T04:16:24.0000000Z';networkDisconnected=$true;interactiveUserPresent=$true}
function Copy-ProbeData($candidate){$h=[ordered]@{};foreach($k in $candidate.Keys){$h[$k]=$candidate[$k]};return $h}
function Validate($candidate){ConvertFrom-WareProConsoleProbe ($candidate|ConvertTo-Json -Compress) $nonce $runId $commit $id $alternate}
Assert ((Validate $good).status -ceq 'Ready') 'exact valid ready'
$wait=(Copy-ProbeData $good);$wait.status='Waiting';$wait.interactiveUserPresent=$false;Assert ((Validate $wait).status -ceq 'Waiting') 'logged-out fast probe is valid pending'
foreach($badfield in 'nonce','runId','commit','guest','guestUuid','guestOs','bootUtc','status'){$bad=(Copy-ProbeData $good);$bad[$badfield]='bad';Rejected {Validate $bad} 'mismatch|Invalid|inconsistent|Malformed'}
$bad=(Copy-ProbeData $good);$bad.guestUuid=@($id);Rejected {Validate $bad} 'Malformed'
$bad=(Copy-ProbeData $good);$bad.networkDisconnected=$false;Rejected {Validate $bad} 'mismatch'
$bad=(Copy-ProbeData $good);$bad.interactiveUserPresent='true';Rejected {Validate $bad} 'mismatch'
$bad=(Copy-ProbeData $good);$bad.interactiveUserPresent=$false;Rejected {Validate $bad} 'inconsistent'
Rejected {ConvertFrom-WareProConsoleProbe 'not json' $nonce $runId $commit $id $alternate} 'Malformed'
$bad=(Copy-ProbeData $good);$bad.status='Rejected';Rejected {Validate $bad} 'rejected'
Assert (Test-WareProTransientConsoleTransport 'VMware operation timed out: runProgramInGuest') 'known run timeout retry'
Assert (Test-WareProTransientConsoleTransport 'VMware transient guest transport: copyFileFromGuestToHost') 'known tools transport retry'
Assert (!(Test-WareProTransientConsoleTransport 'VMware operation failed: runProgramInGuest exit=1')) 'unknown or credential failure is not retried'
Assert (!(Test-WareProTransientConsoleTransport 'QA console probe nonce/run/commit mismatch')) 'invalid evidence is never retried'
$state=@{elapsed=0;calls=0;budgets=@()}
$ready=Wait-WareProConsoleReadiness -TimeoutSeconds 120 -Elapsed {$state.elapsed} -Delay {param($n)$state.elapsed+=$n} -Probe {param($run,$copy)$state.calls++;$state.budgets+=($run+$copy);$state.elapsed+=10;if($state.calls -eq 1){throw 'VMware operation timed out: runProgramInGuest'};if($state.calls -eq 2){return Validate $wait};return Validate $good}
Assert ($ready.status -ceq 'Ready' -and $state.calls -eq 3 -and $state.elapsed -lt 120) 'transport then logged out then authenticated, no false completion'
$state=@{elapsed=0;calls=0};Rejected {Wait-WareProConsoleReadiness -TimeoutSeconds 20 -Elapsed {$state.elapsed} -Delay {param($n)$state.elapsed+=$n} -Probe {param($run,$copy)$state.calls++;$state.elapsed+=($run+$copy);throw 'VMware operation timed out: runProgramInGuest'}} 'bounded wait'
Assert ($state.calls -eq 1 -and $state.elapsed -le 20) 'monotonic deadline prevents retry beyond remaining budget'
$state=@{elapsed=0;calls=0};Rejected {Wait-WareProConsoleReadiness -TimeoutSeconds 120 -Elapsed {$state.elapsed} -Delay {param($n)$state.elapsed+=$n} -Probe {$state.calls++;throw 'QA console probe nonce/run/commit mismatch'}} 'mismatch';Assert ($state.calls -eq 1) 'bad identity fatal immediately'
$probe=Get-Content -LiteralPath "$PSScriptRoot/Invoke-WareProVmConsoleProbe.ps1" -Raw
Assert ($probe -notmatch 'Get-FileHash|AssertArtifact|candidate\.exe|previous\.exe') 'logged-out probe performs no giant artifact hashing'
$hostSource=Get-Content -LiteralPath "$PSScriptRoot/Invoke-WareProVmSmoke.ps1" -Raw
Assert ($hostSource -match "GuestStep 'InteractiveReady' -GuestTimeoutSeconds 120 -CopyTimeoutSeconds 60" -and $hostSource -match 'ready\.bootUtc\)\.ToUniversalTime\(\) -ne \(\[DateTimeOffset\]\$probe\.bootUtc') 'full exact proof after login remains mandatory'
Assert (Test-WareProToolsReady 'running') 'normal verified Tools state accepted'
Assert (!(Test-WareProToolsReady 'installed')) 'installed alone must not be reported ready'
Assert (Test-WareProToolsReady 'installed' ("Process list: 2`npid=1, owner=[synthetic]`npid=2, owner=[synthetic]`n")) 'installed plus actual complete authenticated process protocol accepted'
Assert (!(Test-WareProToolsReady 'installed' ("Process list: 2`npid=1"))) 'incomplete process list not accepted'
Assert (!(Test-WareProToolsReady 'installed' 'Authentication failed')) 'failed/no guest proof not accepted'
Assert (!(Test-WareProToolsReady 'not installed' "Process list: 1`npid=1")) 'unexpected Tools state not bypassed'
Assert ($hostSource -match 'RestoreClean\s+AssertFinalCleanGuest\s+\$proof\.checkpointRestored=\$true' -and $hostSource -match 'Get-ChildItem -LiteralPath ''C:\\'' -Directory -Filter ''WarePro-QA-G5-\*''' -and $hostSource -match 'noStagedQaArtifacts=\$true') 'final clean restore must execute actual read-only guest proof before marking success'
'QA console wait and Tools/final-clean simulations passed (read-only; no VM action).'
