#Requires -Version 7
# Pure deterministic timeout/probe contracts. Never connects to or modifies a database.
$ErrorActionPreference='Stop';Set-StrictMode -Version Latest
. "$PSScriptRoot/VmSqlReadiness.ps1"
function Assert-True([bool]$Condition,[string]$Label){if(!$Condition){throw "SQL readiness assertion failed: $Label"};Write-Output "SQL readiness: $Label"}
function New-Observation([string]$Status,[string]$Service='Running',[string]$Target='ONLINE'){
    [ordered]@{status=$Status;reason='Test observation';serviceExists=$true;serviceState=$Service;startMode='Auto';sqlVersion='16.0.1000.6 Express Edition';masterReady=$true;targetExists=$true;targetState=$Target;targetReady=$true;networkDisconnected=$true}
}
function Test-Sequence([object[]]$Observations,[int]$Timeout=30){
    $state=[pscustomobject]@{time=0;calls=0;budgets=[Collections.Generic.List[int]]::new()}
    $probe={param($Budget) $state.budgets.Add($Budget);$idx=[Math]::Min($state.calls,$Observations.Count-1);$state.calls++;$state.time+=1;return $Observations[$idx]}.GetNewClosure()
    $elapsed={$state.time}.GetNewClosure();$delay={param($Seconds)$state.time+=$Seconds}.GetNewClosure()
    $result=Wait-WareProExistingDatabaseReady -Probe $probe -Elapsed $elapsed -Delay $delay -TimeoutSeconds $Timeout
    return [pscustomobject]@{result=$result;state=$state}
}
$stopped=New-Observation Pending Stopped;$stopped.masterReady=$false;$stopped.targetReady=$false
$master=New-Observation Pending;$master.masterReady=$false;$master.targetReady=$false
$recover=New-Observation Pending Running RECOVERING;$recover.targetReady=$false
$ready=New-Observation Ready
$x=Test-Sequence @($stopped,$master,$recover,$ready)
Assert-True ($x.result.status -ceq 'Passed' -and $x.result.attemptCount -eq 4 -and $x.state.calls -eq 4 -and $x.result.elapsedSeconds -eq 19) 'stopped -> master unavailable -> target recovering -> actual-ready; no early success'
Assert-True (@($x.state.budgets|Where-Object {$_ -gt 25 -or $_ -lt 1}).Count -eq 0) 'each probe budget bounded'
foreach($reason in 'Missing service','Not automatic','Missing database','Offline database','Permission denied','Wrong SQL version'){
    $terminal=New-Observation Terminal;$terminal.reason=$reason
    $x=Test-Sequence @($terminal,$ready)
    Assert-True ($x.result.status -ceq 'Failed' -and $x.state.calls -eq 1 -and $x.result.reason -ceq $reason) "terminal $reason never retried"
}
$x=Test-Sequence @($stopped) 15
Assert-True ($x.result.status -ceq 'Failed' -and $x.result.reason -like '*expired*' -and $x.result.elapsedSeconds -le 15 -and $x.state.calls -gt 0) 'monotonic finite timeout; never claims readiness'
foreach($field in 'serviceExists','masterReady','targetExists','targetReady','networkDisconnected'){
    $bad=New-Observation Ready;$bad[$field]='true'
    $x=Test-Sequence @($bad)
    Assert-True ($x.result.status -ceq 'Failed' -and $x.state.calls -eq 1) "malformed bool $field rejected"
}
foreach($field in 'serviceState','startMode','sqlVersion','targetState'){
    $bad=New-Observation Ready;$bad[$field]='invalid'
    $x=Test-Sequence @($bad)
    Assert-True ($x.result.status -ceq 'Failed' -and $x.state.calls -eq 1) "invalid ready $field rejected"
}
$x=Test-Sequence @([ordered]@{status='Ready';reason='Incomplete'})
Assert-True ($x.result.status -ceq 'Failed' -and $x.state.calls -eq 1) 'missing mandatory readiness property rejected'
$x=Test-Sequence @([pscustomobject]@{unexpected='malformed'})
Assert-True ($x.result.status -ceq 'Failed' -and $x.state.calls -eq 1) 'missing observation status fails closed'
$x=Wait-WareProExistingDatabaseReady -Probe {throw 'simulated exception'} -Elapsed {0} -Delay {throw 'must not retry'} -TimeoutSeconds 15
Assert-True ($x.status -ceq 'Failed' -and $x.attemptCount -eq 0) 'unexpected probe failure is terminal'
$guest=[IO.File]::ReadAllText((Join-Path $PSScriptRoot 'Invoke-WareProVmGuestSmoke.ps1'))
$start=$guest.IndexOf('function Get-QaExistingSqlReadiness(');$end=$guest.IndexOf('function Get-QaSqlStartupEventSummary',$start)
Assert-True ($start -ge 0 -and $end -gt $start) 'read-only live probe present'
$live=$guest.Substring($start,$end-$start)
Assert-True ($live -notmatch '(?i)\b(Start-Service|Restart-Service|Set-Service|Stop-Service|New-Service|ExecuteNonQuery|ALTER\s+DATABASE|CREATE\s+DATABASE|DROP\s+DATABASE|Set-NetAdapter)\b' -and $live -match 'SELECT state_desc FROM sys.databases' -and $live -match 'SELECT TOP \(1\) 1 FROM sys.tables') 'probe only observes existing SQL service, catalog and query'
$start=$guest.IndexOf('  RebootProof {');$end=$guest.IndexOf([string][char]10+'  }',$start)
if($end -lt 0){$end=$guest.Length}
$reboot=$guest.Substring($start,$end-$start)
$wait=$reboot.IndexOf('Wait-WareProExistingDatabaseReady');$helper=$reboot.IndexOf('AssertRuntime');$db=$reboot.IndexOf('CheckDb')
Assert-True ($wait -ge 0 -and $helper -gt $wait -and $db -gt $helper -and $guest -match '\$proof\.installedHelperConnectionExit=\$helperExit') 'actual installed helper and marker/DBCC remain mandatory after readiness'
Write-Output 'Post-reboot SQL readiness simulations passed.'