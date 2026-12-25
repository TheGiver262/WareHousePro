#Requires -Version 7
# No network, Docker, real DB, installer or publish. Only deterministic stage/receipt simulation.
$ErrorActionPreference='Stop'
Set-StrictMode -Version Latest
. "$PSScriptRoot/ReleaseStages.ps1"
function Assert-True {param([bool]$Value,[string]$Message); if(!$Value){throw "ASSERT: $Message"}}
$dir=Join-Path $env:TEMP ('warepro-release-simulation-'+[guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $dir|Out-Null
try{
    foreach($case in 'Pass','Failure','Blocked','Stop'){
        $calls=[Collections.Generic.List[string]]::new()
        $actions=[ordered]@{}
        foreach($g in 'G0','G1','G2','G3','G4','G5'){
            $fn = { $calls.Add($g); if($g -eq 'G2'){ if($case -eq 'Failure'){throw 'Simulated failure'}; if($case -eq 'Blocked'){Stop-WareProBlocked 'Simulated blocker'} }; [ordered]@{stage=$g} }
            $actions[$g]=$fn.GetNewClosure()
        }
        $path=Join-Path $dir "$case.json"
        $receipt=[ordered]@{stages=[ordered]@{};complete=$false;published=$false}
        $through=if($case -eq 'Stop'){'G1'}else{'G5'}
        $null=Invoke-WareProStages $actions $receipt $path $through
        Assert-True ((Test-Path -LiteralPath $path) -and !$receipt.published) 'receipt persisted, never published'
        switch($case){
            'Pass' {Assert-True ($receipt.complete -and $calls.Count -eq 6) 'all stages executed'}
            'Failure' {Assert-True ((!$receipt.complete) -and $receipt.stages.G2.status -eq 'Failed' -and $receipt.stages.G3.status -eq 'NotRun' -and $calls.Count -eq 3) 'failure halts later gates'}
            'Blocked' {Assert-True ((!$receipt.complete) -and $receipt.stages.G2.status -eq 'Blocked' -and $receipt.stages.G5.status -eq 'NotRun' -and $calls.Count -eq 3) 'blocker halts'}
            'Stop' {Assert-True ((!$receipt.complete) -and $receipt.stages.G2.status -eq 'NotRun' -and $calls.Count -eq 2) 'explicit stop halts'}
        }
        Write-Output "$case passed"
    }
    $trx=Join-Path $dir 'test.trx'
    '<TestRun><ResultSummary><Counters total="2" passed="2" failed="0"/></ResultSummary></TestRun>' | Set-Content -LiteralPath $trx
    $ok=Read-WareProTrx $trx 2
    Assert-True ($ok.passed -eq 2 -and $ok.skipped -eq 0) 'complete TRX accepted'
    foreach($bad in @('<TestRun><ResultSummary><Counters total="2" passed="1" failed="0"/></ResultSummary></TestRun>','<TestRun><ResultSummary><Counters total="2" passed="1" failed="1"/></ResultSummary></TestRun>')){
        $bad|Set-Content -LiteralPath $trx
        $rejected=$false;try {Read-WareProTrx $trx 1|Out-Null} catch {$rejected=$true}
        Assert-True $rejected 'TRX failed/skipped not counted as success'
    }
    $required=@(Get-WareProRequiredDesktopSqlTests)
    function Save-CoverageTrx([string[]]$Names){
        $rows=($Names|ForEach-Object {'<UnitTestResult testName="'+[Security.SecurityElement]::Escape($_)+'" outcome="Passed"/>'}) -join ''
        ('<TestRun><ResultSummary><Counters total="9" passed="9" failed="0"/></ResultSummary><Results>'+$rows+'</Results></TestRun>')|Set-Content -LiteralPath $trx
    }
    Save-CoverageTrx $required
    $passed=Assert-WareProDesktopSqlCoverage $trx
    Assert-True ($passed.requiredDesktopSqlTests -eq 9) 'all required SQL coverage accepted'
    $bad=@($required);$bad[0]='UnrelatedPassingTest'
    Save-CoverageTrx $bad
    $rejected=$false;try{Assert-WareProDesktopSqlCoverage $trx|Out-Null}catch{$rejected=$true}
    Assert-True $rejected 'nine unrelated passes must not replace required SQL coverage'
    Assert-True ((Get-WareProInnoEngineVersion 'Compiler engine version: Inno Setup 6.5.0') -eq [version]'6.5.0') 'minimum actual engine accepted'
    Assert-True ((Get-WareProInnoEngineVersion 'Compiler engine version: Inno Setup 6.7.3') -eq [version]'6.7.3') 'actual engine accepted'
    foreach($badOutput in @(
        'FileVersion: 0.0.0.0',
        'Compiler engine version: Inno Setup 6.4.9',
        'Compiler engine version: Inno Setup not-a-version',
        ('Compiler engine version: Inno Setup 6.5.0'+[Environment]::NewLine+'Compiler engine version: Inno Setup 6.7.3')
    )){
        $rejected=$false
        try { Get-WareProInnoEngineVersion $badOutput|Out-Null } catch { $rejected=$true }
        Assert-True $rejected 'old, absent, malformed or ambiguous engine version rejected'
    }
    $fakeCompiler=Join-Path $dir 'fake-compiler'
    [IO.Directory]::CreateDirectory($fakeCompiler)|Out-Null
    'Not an executable' | Set-Content -LiteralPath (Join-Path $fakeCompiler 'ISCC.exe')
    $rejected=$false
    try { Test-WareProInnoCompiler -IsccPath (Join-Path $fakeCompiler 'ISCC.exe') -EvidenceDirectory $fakeCompiler|Out-Null }
    catch { $rejected=$_.Exception.Message -match 'signature did not verify' }
    Assert-True $rejected 'unsigned compiler rejected before execution'
    Assert-True (!(Test-Path -LiteralPath (Join-Path $fakeCompiler 'inno-compiler-probe.iss'))) 'no probe executed for unsigned compiler'
    Write-Output 'Actual engine parser and untrusted compiler rejection tests passed.'
    Write-Output 'TRX checks passed; no publish path invoked.'
}finally{
    # Delete only the fresh known simulation directory.
    $temp=[IO.Path]::GetFullPath($env:TEMP).TrimEnd('\')+'\'
    $resolved=[IO.Path]::GetFullPath($dir)
    if($resolved.StartsWith($temp,[StringComparison]::OrdinalIgnoreCase) -and [IO.Path]::GetFileName($resolved) -match '^warepro-release-simulation-[0-9a-f]{32}$'){
        Remove-Item -LiteralPath $resolved -Recurse -Force
    }
}


# Keep the actual G0 receipt contract exercising bounded VMware console readiness.
& "$PSScriptRoot/Test-WareProVmConsoleWait.ps1"
& "$PSScriptRoot/Test-WareProQaAutologon.ps1"
& "$PSScriptRoot/Test-WareProSqlReadiness.ps1"
& "$PSScriptRoot/Test-WareProPayloadManifest.ps1"
