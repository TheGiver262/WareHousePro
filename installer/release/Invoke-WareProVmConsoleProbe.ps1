[CmdletBinding()]
param([Parameter(Mandatory)][string]$ContextPath,[Parameter(Mandatory)][ValidatePattern('^[a-f0-9]{32}$')][string]$Nonce)
Set-StrictMode -Version Latest
$ErrorActionPreference='Stop'
$root=Split-Path -Parent $ContextPath
if($root -notmatch '^C:\\WarePro-QA-G5-[a-f0-9]{32}$'){throw 'Invalid disposable guest working directory'}
$ctx=Get-Content -LiteralPath $ContextPath -Raw | ConvertFrom-Json
$runId=[IO.Path]::GetFileName($root).Substring('WarePro-QA-G5-'.Length)
if($ctx.runId -cne $runId -or $ctx.commit -cnotmatch '^[a-f0-9]{40}$'){throw 'Console probe run/commit mismatch'}
$report=Join-Path $root ('console-probe-'+$Nonce+'.json')
$proof=[ordered]@{nonce=$Nonce;runId=$runId;commit=$ctx.commit;status='Rejected';guest=$env:COMPUTERNAME;guestUuid=$null;guestOs=$null;bootUtc=$null;networkDisconnected=$false;interactiveUserPresent=$false}
try {
    $machine=Get-CimInstance Win32_ComputerSystem
    $os=Get-CimInstance Win32_OperatingSystem
    $uuid=(Get-CimInstance Win32_ComputerSystemProduct).UUID
    if($env:COMPUTERNAME -cne 'WAREPRO-QA' -or $machine.Manufacturer -notmatch 'VMware' -or ($uuid -ine $ctx.vmId -and $uuid -ine $ctx.vmAlternativeId) -or $os.Caption -notmatch '^Microsoft Windows (?:Server|1[01])'){throw 'Console probe guest identity mismatch'}
    $proof.guestUuid=$uuid;$proof.guestOs=$os.Caption;$proof.bootUtc=$os.LastBootUpTime.ToUniversalTime().ToString('o')
    $proof.networkDisconnected=@(Get-NetAdapter -Physical -ErrorAction Stop|Where-Object Status -eq 'Up').Count -eq 0
    if(!$proof.networkDisconnected){throw 'Console probe guest NIC unexpectedly connected'}
    $proof.interactiveUserPresent=([string]$machine.UserName -match '^WAREPRO-QA\\Administrator$')
    $proof.status=if($proof.interactiveUserPresent){'Ready'}else{'Waiting'}
} finally {
    # Unique nonce per attempt prevents a delayed transport from accepting stale evidence.
    $tmp=$report+'.tmp';$proof|ConvertTo-Json -Depth 4|Set-Content -LiteralPath $tmp -Encoding UTF8;Move-Item -LiteralPath $tmp -Destination $report
}
