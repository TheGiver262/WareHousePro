#Requires -Version 7
# Builds an unsigned, local-only previous version for the first signed release VM rehearsal.
# Never installs, signs or publishes. Use a separate clean checkout of an owner-approved prior commit.
[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$Source,
    [Parameter(Mandatory)][ValidatePattern('^[0-9a-f]{40}$')][string]$ExpectedCommit,
    [Parameter(Mandatory)][string]$IsccPath,
    [Parameter(Mandatory)][string]$OutputRoot,
    [switch]$OfflineQa,
    [string]$NuGetSource
)
Set-StrictMode -Version Latest
$ErrorActionPreference='Stop'
$PSNativeCommandUseErrorActionPreference=$false
. "$PSScriptRoot/ReleaseStages.ps1"
$source=(Resolve-Path -LiteralPath $Source).Path
$iscc=(Resolve-Path -LiteralPath $IsccPath).Path
$compiler=(Get-Item -LiteralPath $iscc).VersionInfo
if($compiler.FileMajorPart -lt 6 -or ($compiler.FileMajorPart -eq 6 -and $compiler.FileMinorPart -lt 5)){throw 'Inno Setup 6.5+ required.'}
$run=Join-Path ([IO.Path]::GetFullPath($OutputRoot)) ("bootstrap-"+[guid]::NewGuid().ToString('N'))
[IO.Directory]::CreateDirectory($run)|Out-Null
$receiptFile=Join-Path $run 'bootstrap-baseline-receipt.json'
$receipt=[ordered]@{kind='UnsignedBootstrapBaseline';status='Building';sourceCommit=$ExpectedCommit;sourceClean=$false;version=$null;devOnly=$true;published=$false;artifactSha256=$null;artifactBytes=$null;nugetAudited=$false;locks=@();evidence=@();compilerVersion=$compiler.FileVersion}
function Exec-Baseline([string]$File,[string[]]$Args,[string]$Name){
    $path=Join-Path $run "$Name.log"
    & $File @Args >$path 2>&1
    if($LASTEXITCODE -ne 0){throw "$Name failed. See its local log."}
    $receipt.evidence+=@([ordered]@{file=[IO.Path]::GetFileName($path);sha256=(Get-FileHash -LiteralPath $path).Hash.ToLowerInvariant()})
}
try {
    Push-Location -LiteralPath $source
    $head=(& git rev-parse HEAD).Trim()
    if($LASTEXITCODE -ne 0 -or $head -cne $ExpectedCommit -or @(& git status --porcelain --untracked-files=normal).Count){throw 'Baseline must be a clean dedicated checkout of the exact approved commit.'}
    $receipt.sourceClean=$true;$receipt.sdkVersion=(& dotnet --version).Trim()
    [xml]$app=Get-Content WarePro.Desktop/WarePro.Desktop.csproj -Raw
    [xml]$helper=Get-Content WarePro.SetupHelper/WarePro.SetupHelper.csproj -Raw
    $receipt.version=[string]$app.Project.PropertyGroup.VersionPrefix
    if($receipt.version -notmatch '^(0|[1-9]\d*)\.(0|[1-9]\d*)\.(0|[1-9]\d*)$' -or [string]$helper.Project.PropertyGroup.VersionPrefix -cne $receipt.version){throw 'Baseline project versions invalid.'}
    $policy=Get-Content installer/release-policy.json -Raw|ConvertFrom-Json
    $payloads=@(
        @{project='WarePro.Desktop/WarePro.Desktop.csproj';name='app';exe='WarePro.exe'},
        @{project='WarePro.SetupHelper/WarePro.SetupHelper.csproj';name='helper';exe='WarePro.SetupHelper.exe'}
    )
    foreach($item in $payloads){
        $r=@('restore',$item.project,'--use-lock-file','--disable-parallel','-m:1','-r','win-x64','-p:RuntimeIdentifiers=win-x64','-p:SelfContained=true')
        if($OfflineQa){$r+='-p:NuGetAudit=false'}else{$r+='-warnaserror:NU1900'}
        if($NuGetSource){$r+=@('--source',$NuGetSource)}
        Exec-Baseline dotnet $r "restore-$($item.name)"
        # Verify exactly the selected graph in locked mode before publishing from assets. Existing tracked locks cannot change.
        $r[2]='--locked-mode'
        Exec-Baseline dotnet $r "verify-lock-$($item.name)"
        $dir=Join-Path $run $item.name
        Exec-Baseline dotnet @('publish',$item.project,'-c','Release','-r','win-x64','--self-contained','true','--no-restore','-p:RuntimeIdentifiers=win-x64','-p:WareProPublisherThumbprint=','-p:PublishReadyToRun=false','-p:DebugType=None','-p:DebugSymbols=false','-o',$dir) "publish-$($item.name)"
        $exe=Join-Path $dir $item.exe
        $info=(Get-Item -LiteralPath $exe).VersionInfo
        if(([version]$info.FileVersion).ToString(3) -ne $receipt.version -or [string]$info.ProductVersion -cne "$($receipt.version)+$ExpectedCommit"){throw 'Baseline payload version/commit mismatch.'}
    }
    # Source must not have changed. Only generated, untracked dependency lock files are tolerated.
    & git diff --quiet; if($LASTEXITCODE -ne 0){throw 'Baseline tracked source was modified by restore/build.'}
    $untracked=@(& git ls-files --others --exclude-standard)
    if(@($untracked|Where-Object {$_ -notmatch '(^|/)packages\.lock\.json$'}).Count){throw 'Unexpected untracked baseline files.'}
    foreach($projectDir in 'WarePro.Core','WarePro.Desktop','WarePro.SetupHelper'){
        $lock=Join-Path $projectDir 'packages.lock.json'
        if(!(Test-Path -LiteralPath $lock -PathType Leaf)){throw "Dependency lock evidence missing: $projectDir"}
        $dest=Join-Path $run "$projectDir.packages.lock.json"
        Copy-Item -LiteralPath $lock -Destination $dest
        $receipt.locks+=@([ordered]@{file=[IO.Path]::GetFileName($dest);sha256=(Get-FileHash -LiteralPath $dest).Hash.ToLowerInvariant()})
    }
    $receipt.nugetAudited=!$OfflineQa
    if(![string]::IsNullOrWhiteSpace((Get-WareProAssemblyPublisherPin (Join-Path $run 'app/WarePro.dll')))){throw 'Baseline must not contain a release publisher pin.'}
    Exec-Baseline $iscc @("/O$run","/DMyAppVersion=$($receipt.version)","/DMySchemaRelease=$($policy.maximumSchemaVersion)","/DPublishDir=$(Join-Path $run 'app')","/DSetupHelperDir=$(Join-Path $run 'helper')",(Join-Path $source 'installer/WarePro.iss')) 'compile-unsigned'
    $setup=Join-Path $run 'WarePro-Setup.exe'
    if(!(Test-Path -LiteralPath $setup -PathType Leaf)){throw 'Missing baseline installer.'}
    $dev=Join-Path $run "WarePro-Setup-BOOTSTRAP-QA-$($receipt.version).exe"
    Move-Item -LiteralPath $setup -Destination $dev
    if((Get-AuthenticodeSignature -FilePath $dev).Status -ne 'NotSigned'){throw 'Bootstrap artifact must be unsigned, not an unknown release signature.'}
    if(([version](Get-Item -LiteralPath $dev).VersionInfo.FileVersion).ToString(3) -ne $receipt.version){throw 'Baseline installer version mismatch.'}
    $receipt.artifactSha256=(Get-FileHash -LiteralPath $dev).Hash.ToLowerInvariant()
    $receipt.artifactBytes=(Get-Item -LiteralPath $dev).Length;$receipt.artifactFile=[IO.Path]::GetFileName($dev);$receipt.status='Passed'
} catch {
    $receipt.status='Failed';throw
} finally {
    Pop-Location
    Save-WareProReceipt $receipt $receiptFile
}
Write-Output "Local unsigned bootstrap baseline only: $receiptFile"
