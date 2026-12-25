# Pure, guest-compatible (Windows PowerShell 5.1) monotonic read-only readiness orchestration.
# The injected probe only observes the already installed service/database; it never starts or repairs anything.
function Test-WareProExistingDatabaseReady($Observation) {
    return ($null -ne $Observation -and $Observation.status -ceq 'Ready' -and
        $Observation.serviceExists -is [bool] -and $Observation.serviceExists -and $Observation.serviceState -ceq 'Running' -and $Observation.startMode -ceq 'Auto' -and
        $Observation.sqlVersion -is [string] -and $Observation.sqlVersion -match '^16\.' -and $Observation.sqlVersion -match 'Express Edition' -and
        $Observation.masterReady -is [bool] -and $Observation.masterReady -and $Observation.targetExists -is [bool] -and $Observation.targetExists -and
        $Observation.targetState -ceq 'ONLINE' -and $Observation.targetReady -is [bool] -and $Observation.targetReady -and
        $Observation.networkDisconnected -is [bool] -and $Observation.networkDisconnected)
}
function Wait-WareProExistingDatabaseReady {
    param([Parameter(Mandatory)][scriptblock]$Probe,[ValidateRange(15,480)][int]$TimeoutSeconds=480,[scriptblock]$Elapsed,[scriptblock]$Delay)
    if(!$Elapsed){$watch=[Diagnostics.Stopwatch]::StartNew();$Elapsed={$watch.Elapsed.TotalSeconds}.GetNewClosure()}
    if(!$Delay){$Delay={param([int]$seconds) Start-Sleep -Seconds $seconds}}
    $start=[DateTime]::UtcNow.ToString('o');$observations=[Collections.Generic.List[object]]::new();$status='Failed';$reason='Bounded SQL readiness wait expired';$last=$null
    while($true){
        $remaining=[Math]::Floor($TimeoutSeconds-(& $Elapsed));if($remaining -lt 5){break}
        $budget=[int][Math]::Min(25,$remaining-2)
        try{$p=& $Probe $budget}catch{$reason='Unexpected read-only SQL readiness probe failure: '+$_.Exception.GetType().Name;break}
        try{$valid=($null -ne $p -and $p -isnot [array] -and $p.status -is [string] -and $p.reason -is [string] -and ![string]::IsNullOrWhiteSpace($p.reason) -and $p.status -cin @('Ready','Pending','Terminal'))}catch{$valid=$false};if(!$valid){$reason='Malformed SQL readiness observation';break}
        $last=$p;$observations.Add($p)
        if((& $Elapsed) -ge $TimeoutSeconds){break}
        if($p.status -ceq 'Ready'){try{$ready=Test-WareProExistingDatabaseReady $p}catch{$ready=$false};if($ready){$status='Passed';$reason='Existing SQL database is ONLINE and queryable'}else{$reason='SQL readiness claimed without complete typed evidence'};break}
        if($p.status -ceq 'Terminal'){$reason=$p.reason;break}
        $remaining=[Math]::Floor($TimeoutSeconds-(& $Elapsed));if($remaining -lt 5){break};& $Delay ([int][Math]::Min(5,$remaining-2))
    }
    return [ordered]@{status=$status;reason=$reason;startedAtUtc=$start;completedAtUtc=[DateTime]::UtcNow.ToString('o');elapsedSeconds=[int][Math]::Ceiling((& $Elapsed));timeoutSeconds=$TimeoutSeconds;attemptCount=$observations.Count;observations=$observations.ToArray();final=$last}
}
