# Pure console readiness helpers. No VM operations; caller injects the bounded VIX probe.
function Test-WareProTransientConsoleTransport([string]$Message) {
    return $Message -cmatch '^VMware (?:operation timed out|transient guest transport): (?:runProgramInGuest|copyFileFromGuestToHost)$'
}
function ConvertFrom-WareProConsoleProbe([string]$Json,[string]$Nonce,[string]$RunId,[string]$Commit,[string]$VmId,[string]$VmAlternativeId) {
    $doc=$null
    try {
        $doc=[System.Text.Json.JsonDocument]::Parse($Json)
        if($doc.RootElement.ValueKind -ne [System.Text.Json.JsonValueKind]::Object){throw 'Expected object'}
        $fields=[Collections.Generic.Dictionary[string,object]]::new([StringComparer]::Ordinal)
        foreach($property in $doc.RootElement.EnumerateObject()){
            if($fields.ContainsKey($property.Name)){throw 'Duplicate property'}
            $value=switch($property.Value.ValueKind){'String'{$property.Value.GetString()} 'True'{$true} 'False'{$false} 'Null'{$null} default{throw 'Unexpected property type'}}
            $fields.Add($property.Name,$value)
        }
        $p=[pscustomobject]@{}; foreach($entry in $fields.GetEnumerator()){$p|Add-Member -NotePropertyName $entry.Key -NotePropertyValue $entry.Value}
    } catch { throw 'Malformed QA console probe JSON' } finally { if($doc){$doc.Dispose()} }
    foreach($field in @('nonce','runId','commit','status','guest','guestUuid','guestOs','bootUtc')) { if (!$p.PSObject.Properties[$field] -or $p.PSObject.Properties[$field].Value -isnot [string]) { throw "Malformed QA console probe field: $field" } }
    if ($p.nonce -cne $Nonce -or $p.runId -cne $RunId -or $p.commit -cne $Commit) { throw 'QA console probe nonce/run/commit mismatch' }
    if ($p.status -ceq 'Rejected') { throw 'QA console probe rejected guest identity/network/readiness' }
    if ($p.guest -cne 'WAREPRO-QA' -or ($p.guestUuid -ine $VmId -and $p.guestUuid -ine $VmAlternativeId) -or $p.guestOs -notmatch '^Microsoft Windows (?:Server|1[01])' -or $p.networkDisconnected -isnot [bool] -or !$p.networkDisconnected -or $p.interactiveUserPresent -isnot [bool]) { throw 'QA console probe guest identity/network/type mismatch' }
    $boot=[DateTimeOffset]::MinValue
    if (![DateTimeOffset]::TryParseExact([string]$p.bootUtc,'o',[Globalization.CultureInfo]::InvariantCulture,[Globalization.DateTimeStyles]::None,[ref]$boot)) { throw 'Invalid QA console probe boot timestamp' }
    if (($p.status -ceq 'Ready') -ne $p.interactiveUserPresent -or $p.status -cnotin @('Ready','Waiting')) { throw 'QA console probe status inconsistent with interactive presence' }
    return $p
}
function Wait-WareProConsoleReadiness {
    param([Parameter(Mandatory)][scriptblock]$Probe,[int]$TimeoutSeconds=600,[scriptblock]$Elapsed,[scriptblock]$Delay)
    if ($TimeoutSeconds -lt 20 -or $TimeoutSeconds -gt 600) { throw 'Invalid console readiness wait budget' }
    if (!$Elapsed) { $watch=[Diagnostics.Stopwatch]::StartNew(); $Elapsed={ $watch.Elapsed.TotalSeconds }.GetNewClosure() }
    if (!$Delay) { $Delay={param([int]$seconds) Start-Sleep -Seconds $seconds} }
    while ($true) {
        $remaining=[Math]::Floor($TimeoutSeconds-(& $Elapsed)); if ($remaining -lt 12) { break }
        # Run + copy share the remaining monotonic budget. Leave room for local processing.
        $runTimeout=[int][Math]::Min(75,[Math]::Max(5,[Math]::Floor(($remaining-3)*0.7)))
        $copyTimeout=[int][Math]::Min(35,($remaining-3-$runTimeout)); if ($copyTimeout -lt 3) { break }
        $p=$null
        try { $p=& $Probe $runTimeout $copyTimeout } catch { if (!(Test-WareProTransientConsoleTransport $_.Exception.Message)) { throw } }
        if ((& $Elapsed) -ge $TimeoutSeconds) { break }
        if ($null -ne $p) { if ($p.status -ceq 'Ready' -and $p.interactiveUserPresent -is [bool] -and $p.interactiveUserPresent) { return $p }; if ($p.status -cne 'Waiting' -or $p.interactiveUserPresent -isnot [bool] -or $p.interactiveUserPresent) { throw 'Unexpected console probe readiness result' } }
        $remaining=[Math]::Floor($TimeoutSeconds-(& $Elapsed)); if ($remaining -lt 12) { break }; & $Delay ([int][Math]::Min(10,$remaining-3))
    }
    throw 'Dedicated QA console did not become ready within the bounded wait; manual synthetic Administrator login required (no autologon or security bypass)'
}

# VMware can report exact 'installed' even while authenticated guest operations work.
# Do not infer readiness from 'installed' alone; require the actual complete process-list protocol.
function Test-WareProToolsReady([string]$State,[AllowEmptyString()][string]$AuthenticatedList='') {
    if($State.Trim() -ceq 'running'){return $true}
    if($State.Trim() -cne 'installed' -or [string]::IsNullOrWhiteSpace($AuthenticatedList)){return $false}
    $lines=@($AuthenticatedList -split '\r?\n'|Where-Object {$_ -ne ''})
    if(!$lines.Count -or $lines[0] -cnotmatch '^Process list: ([1-9]\d*)$'){return $false}
    $count=[int]$Matches[1];return ($lines.Count -eq ($count+1) -and @($lines|Where-Object {$_ -match '^pid\s*=\s*\d+'}).Count -eq $count)
}
