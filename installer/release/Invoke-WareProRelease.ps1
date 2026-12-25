#Requires -Version 7
[CmdletBinding()]
param(
    [ValidateSet('Qa','ReleasePrep')][string]$Mode='Qa',
    [ValidateSet('G0','G1','G2','G3','G4','G5')][string]$Through='G5',
    [string]$Source=(Split-Path -Parent (Split-Path -Parent $PSScriptRoot)),
    [string]$OutputRoot,
    [switch]$AllowDirtyQa,
    [switch]$OfflineQa,
    [string]$NuGetSource,
    [switch]$PullSqlImage,
    [string]$SqlImage='mcr.microsoft.com/mssql/server:2022-latest',
    [string]$IsccPath,
    [string]$SignToolPath,
    [string]$PublisherThumbprint,
    [uri]$TimestampUrl,
    [string]$ReleaseNotesFile,
    [string]$VmName,
    [string]$VmPath,
    [string]$VmId,
    [PSCredential]$VmCredential,
    [Alias("PreviousSignedInstaller")][string]$PreviousInstaller,
    [string]$PreviousManifestPath,
    [string]$PreviousManifestSignaturePath,
    [switch]$FirstReleaseBootstrap,
    [ValidatePattern('^[0-9a-f]{40}$')][string]$PreviousBaselineCommit,
    [ValidatePattern('^[0-9a-f]{64}$')][string]$PreviousBaselineSha256,
    [string]$PreviousBaselineReceiptPath,
    [switch]$ConfirmDisposableVm,
    [switch]$AllowQaMicrosoftSqlDownload,
    [switch]$AllowDisposableQaAutologon,
    [string]$SqlMediaPath,
    [string]$HistoricalPayloadManifestPath,
    [string]$HistoricalHelperDirectory,
    [string]$HistoricalCompilerLogPath
)
Set-StrictMode -Version Latest
$ErrorActionPreference='Stop'
$PSNativeCommandUseErrorActionPreference=$false
. "$PSScriptRoot/ReleaseStages.ps1"
$source=(Resolve-Path -LiteralPath $Source).Path
if(!$OutputRoot){$OutputRoot=Join-Path $source 'artifacts/manual-release'}
$runId=(Get-Date -Format 'yyyyMMdd-HHmmss')+'-'+[guid]::NewGuid().ToString('N').Substring(0,10)
$run=Join-Path ([IO.Path]::GetFullPath($OutputRoot)) $runId
[IO.Directory]::CreateDirectory($run)|Out-Null
$receiptPath=Join-Path $run 'receipt.json'
$receipt=[ordered]@{runId=$runId;mode=$Mode;startedAtUtc=[datetime]::UtcNow.ToString('o');sourceCommit=$null;version=$null;dirty=$null;nugetLocked=$null;nugetAuditEnabled=$null;nugetAudited=$false;complete=$false;published=$false;publishAllowed=$false;stages=[ordered]@{};artifact=$null;manifest=$null;bootstrap=[bool]$FirstReleaseBootstrap;previousBaseline=$null;previousRelease=$null;vmId=$null;qaAutologonAllowed=[bool]$AllowDisposableQaAutologon;manifestSigningRequired=$true;manifestPublicKeySha256=$script:WareProApprovedSpkiDerSha256;manifestSignatureStatus='PendingPublication'}
$receipt.toolSha256=(Get-FileHash -LiteralPath $PSCommandPath).Hash.ToLowerInvariant()
$connectionVariable='WAREPRO_SQLSERVER_TEST_CONNECTION_STRING'
$mutatingVariable='WAREPRO_RUN_MUTATING_REAL_DATABASE_TESTS'
$oldConnection=[Environment]::GetEnvironmentVariable($connectionVariable)
$oldMutating=[Environment]::GetEnvironmentVariable($mutatingVariable)
# Never inherit real database opt-ins, even when invoked on a developer workstation.
[Environment]::SetEnvironmentVariable($connectionVariable,$null)
[Environment]::SetEnvironmentVariable($mutatingVariable,$null)
$state=@{container=$null;containerId=$null;password=$null;sql=$null;publishApp=$null;publishHelper=$null;installer=$null}
function LocalCommand {
    param([string]$File,[string[]]$Arguments,[string]$Log)
    $path=Join-Path $run "$Log.log"
    & $File @Arguments >$path 2>&1
    $code=$LASTEXITCODE
    Hide-SqlSecret $path
    if($code -ne 0){throw "$Log exited $code"}
    [ordered]@{log=[IO.Path]::GetFileName($path);sha256=(Get-FileHash -LiteralPath $path).Hash.ToLowerInvariant()}
}
function Hide-SqlSecret {
    param([string]$Path)
    if($state.password -and (Test-Path -LiteralPath $Path)){
        $value=Get-Content -LiteralPath $Path -Raw
        if($null -ne $value -and $value.Contains($state.password)){
            $value.Replace($state.password,'[REDACTED-TEST-SECRET]')|Set-Content -LiteralPath $Path -Encoding utf8
        }
    }
}
function TestSuite {
    param([string]$Project,[string]$Name,[string]$Filter,[int]$Minimum,[switch]$PermitSkips)
    $args=@('test',$Project,'-c','Release','--no-build','--no-restore','-m:1','-nr:false','--results-directory',$run,'--logger',"trx;LogFileName=$Name.trx")
    if($Filter){$args+=@('--filter',$Filter)}
    try {$log=LocalCommand dotnet $args $Name} finally {Hide-SqlSecret (Join-Path $run "$Name.trx")}
    Hide-SqlSecret (Join-Path $run "$Name.trx")
    $counts=Read-WareProTrx (Join-Path $run "$Name.trx") $Minimum -PermitSkips:$PermitSkips
    return @($log,$counts)
}
function RequireTool {param($Name,$Path)
    if($Path){if(Test-Path -LiteralPath $Path -PathType Leaf){return (Resolve-Path -LiteralPath $Path).Path}}
    else {$cmd=Get-Command $Name -ErrorAction SilentlyContinue;if($cmd){return $cmd.Source}}
    Stop-WareProBlocked "$Name not available. No tool was downloaded."
}
function Remove-OwnedSql {
    if(!$state.containerId){return}
    # ID not name; verify the run-specific label before removal.
    $label=& docker inspect --format '{{ index .Config.Labels "warepro.manual.qa" }}' $state.containerId 2>$null
    if($LASTEXITCODE -eq 0 -and "$label".Trim() -ceq $runId){
        & docker rm -f -v $state.containerId *> $null
        if($LASTEXITCODE -ne 0){return $false}
        $state.containerId=$null;return $true
    }
    return $false
}
function Start-OwnedSql {
    $null=RequireTool docker $null
    if($SqlImage -notmatch '^mcr\.microsoft\.com/mssql/server:2022-[a-zA-Z0-9_.-]+$'){throw 'Only Microsoft SQL Server 2022 image supported.'}
    if($PullSqlImage){$null=LocalCommand docker @('pull',$SqlImage) 'g2-image-pull'}
    $image=& docker image inspect --format '{{.Id}}' $SqlImage 2>$null
    if($LASTEXITCODE -ne 0){Stop-WareProBlocked "SQL Server image missing. Supply -PullSqlImage to allow the download."}
    $state.password='WarePro!Aa9'+[Convert]::ToHexString([Security.Cryptography.RandomNumberGenerator]::GetBytes(24))
    $parentEnv=$env:MSSQL_SA_PASSWORD
    try {
        $env:MSSQL_SA_PASSWORD=$state.password
        $state.container="warepro-qa-$($runId.ToLowerInvariant())"
        $id=& docker run --pull never --detach --name $state.container --label "warepro.manual.qa=$runId" --publish '127.0.0.1::1433' --env ACCEPT_EULA=Y --env MSSQL_SA_PASSWORD $SqlImage 2>$null
        if($LASTEXITCODE -ne 0 -or "$id" -notmatch '^[0-9a-f]{64}$'){throw 'Failed to launch the disposable SQL Server container.'}
        $state.containerId="$id"
    } finally {$env:MSSQL_SA_PASSWORD=$parentEnv}
    $port=& docker port $state.containerId '1433/tcp' 2>$null
    if($LASTEXITCODE -ne 0 -or "$port" -notmatch '^127\.0\.0\.1:(\d+)$'){throw 'Unexpected SQL listener; expected loopback only.'}
    $p=$Matches[1]
    $ready=$false
    for($i=0;$i -lt 75;$i++){
        # Read password from the container environment, never put it in command arguments/log.
        & docker exec $state.containerId sh -c 'SQLCMDPASSWORD="$MSSQL_SA_PASSWORD" /opt/mssql-tools18/bin/sqlcmd -S localhost -U sa -C -b -Q "SELECT 1"' *> $null
        if($LASTEXITCODE -eq 0){$ready=$true;break}; Start-Sleep -Seconds 2
    }
    if(!$ready){throw 'Disposable SQL Server did not become ready within 150 seconds.'}
    $state.sql="Server=127.0.0.1,$p;Database=master;User ID=sa;Password=$($state.password);Encrypt=True;TrustServerCertificate=True;Pooling=False"
    [Environment]::SetEnvironmentVariable($connectionVariable,$state.sql)
    [ordered]@{engine='SQL Server 2022';imageId="$image";containerId=$state.containerId;loopback=$true}
}
$actions=[ordered]@{}
$actions.G0={
    $head=& git rev-parse HEAD; if($LASTEXITCODE -ne 0 -or "$head" -notmatch '^[0-9a-f]{40}$'){throw 'Expected Git checkout.'}
    $receipt.sourceCommit="$head"
    $status=@(& git status --porcelain --untracked-files=normal)
    if($LASTEXITCODE -ne 0){throw 'Git status failed.'}
    $receipt.dirty=$status.Count -ne 0
    if($receipt.dirty -and ($Mode -eq 'ReleasePrep' -or !$AllowDirtyQa)){Stop-WareProBlocked 'Checkout has changes. Commit/review them first; QA-only override is -AllowDirtyQa.'}
    if($Mode -eq 'ReleasePrep' -and ($OfflineQa -or $AllowDirtyQa)){throw 'ReleasePrep cannot use QA bypass options.'}
    [xml]$app=Get-Content WarePro.Desktop/WarePro.Desktop.csproj -Raw
    [xml]$helper=Get-Content WarePro.SetupHelper/WarePro.SetupHelper.csproj -Raw
    $sdkPin=(Get-Content global.json -Raw|ConvertFrom-Json).sdk
    $actualSdk=(& dotnet --version).Trim()
    if($LASTEXITCODE -ne 0 -or $sdkPin.rollForward -cne 'disable' -or $sdkPin.allowPrerelease -ne $false -or $actualSdk -cne $sdkPin.version){throw 'Exact reviewed SDK from global.json required.'}
    $receipt.sdkVersion=$actualSdk
    $receipt.runtimeVersion=[string]$app.Project.PropertyGroup.RuntimeFrameworkVersion
    if([string]$app.Project.PropertyGroup.TargetFramework -cne 'net10.0-windows' -or [string]$helper.Project.PropertyGroup.TargetFramework -cne 'net10.0-windows' -or $receipt.runtimeVersion -notmatch '^10\.0\.\d+$' -or [string]$helper.Project.PropertyGroup.RuntimeFrameworkVersion -cne $receipt.runtimeVersion){throw 'Expected consistent supported .NET 10 Windows payload runtime pin.'}
    $receipt.version=[string]$app.Project.PropertyGroup.VersionPrefix
    if($receipt.version -notmatch '^(0|[1-9]\d*)\.(0|[1-9]\d*)\.(0|[1-9]\d*)$' -or [string]$helper.Project.PropertyGroup.VersionPrefix -ne $receipt.version){throw 'VersionPrefix mismatch.'}
    $policy=Get-Content installer/release-policy.json -Raw|ConvertFrom-Json
    if([version]$policy.minimumClientVersion -gt [version]$receipt.version -or [int]$policy.minimumSchemaVersion -lt 1 -or [int]$policy.maximumSchemaVersion -lt [int]$policy.minimumSchemaVersion){throw 'Invalid release policy.'}
    $iss=Get-Content installer/WarePro.iss -Raw
    if($iss -notmatch ('#define\s+MySchemaRelease\s+'+[regex]::Escape("$($policy.maximumSchemaVersion)")+'\b')){throw 'Installer schema mismatch.'}
    $projects=@(git ls-files '*.csproj')
    $tracked=@(git ls-files '*packages.lock.json')
    $missing=@($projects | Where-Object {
        $lock=(Join-Path (Split-Path $_) 'packages.lock.json').Replace('\','/')
        $tracked -notcontains $lock -or !(Test-Path -LiteralPath $lock -PathType Leaf)
    })
    $receipt.nugetLocked=$missing.Count -eq 0
    $receipt.nugetAuditEnabled=!$OfflineQa
    if($Mode -eq 'ReleasePrep' -and !$receipt.nugetLocked){Stop-WareProBlocked 'Dependency lockfiles missing. Generate/review/commit packages.lock.json for every project, including win-x64 restore.'}
    if($Mode -eq 'ReleasePrep'){
        try { Assert-WareProLocalReleaseKey $source }
        catch { Stop-WareProBlocked $_.Exception.Message }
        if($PublisherThumbprint -or $TimestampUrl -or $SignToolPath){
            if($PublisherThumbprint -notmatch '^[a-fA-F0-9]{40}$' -or !$TimestampUrl -or $TimestampUrl.Scheme -ne 'https' -or !$SignToolPath){Stop-WareProBlocked 'Optional Authenticode requires approved publisher certificate, SignTool and HTTPS RFC3161 timestamp.'}
        }
    }

    if($Mode -eq 'ReleasePrep' -and $NuGetSource){Stop-WareProBlocked 'Custom/offline feeds are QA-only. ReleasePrep requires the reviewed repository NuGet configuration and auditing.'}
    # Filename-only check, never read or reveal local secrets.
    $sensitive=@(git ls-files | Where-Object {$_ -match '(?i)(^|/)(\.env$|\.env\.(?!example$)|warepro\.settings\.json$)|\.(pfx|p12|pem|key|bak|mdf|ldf|sqlite|sqlite3)$'})
    if($sensitive.Count){throw 'Sensitive file pattern present in tracked source; review before release.'}
    LocalCommand pwsh @('-NoProfile','-File',(Join-Path $PSScriptRoot 'Test-WareProReleaseStages.ps1')) 'g0-stage-contract'
    LocalCommand pwsh @('-NoProfile','-File',(Join-Path $PSScriptRoot 'Test-WareProPublishGates.ps1')) 'g0-publish-contract'
    [ordered]@{commit=$receipt.sourceCommit;version=$receipt.version;locked=$receipt.nugetLocked;auditingConfigured=$receipt.nugetAuditEnabled;projects=$projects.Count;gitDirty=$receipt.dirty}
}
$actions.G1={
    $auditConfig=Join-Path $run 'release-nuget.config'
    if($Mode -eq 'ReleasePrep'){
        # Pin package/audit source to official NuGet, not the developer account's private feed settings.
        @"
<configuration>
  <packageSources><clear /><add key="nuget.org" value="https://api.nuget.org/v3/index.json" /></packageSources>
  <auditSources><clear /><add key="nuget.org" value="https://api.nuget.org/v3/index.json" /></auditSources>
</configuration>
"@|Set-Content -LiteralPath $auditConfig -Encoding utf8
        [ordered]@{log='release-nuget.config';sha256=(Get-FileHash -LiteralPath $auditConfig).Hash.ToLowerInvariant()}
    }
    if($OfflineQa){Write-Warning 'OFFLINE QA ONLY: no vulnerability audit was performed. Not release eligible.'}
    $r=@('restore','WarePro.sln','--disable-parallel','-m:1','-nr:false')
    if($receipt.nugetLocked){$r+=@('--locked-mode','-p:RuntimeIdentifiers=win-x64')}
    if($OfflineQa){$r+='-p:NuGetAudit=false'} else {$r+=@('-warnaserror:NU1900,NU1903,NU1904,NU1905','-p:NuGetAudit=true','-p:NuGetAuditMode=all','-p:NuGetAuditLevel=low')}
    if(!$OfflineQa){$r+=@('--force-evaluate','--no-http-cache')}
    if($Mode -eq 'ReleasePrep'){$r+=@('--configfile',$auditConfig)}
    if($NuGetSource){$r+=@('--source',$NuGetSource)}
    LocalCommand dotnet $r 'g1-restore'
    $r[1]='WarePro.SetupHelper.SqlRegressionTests/WarePro.SetupHelper.SqlRegressionTests.csproj'
    LocalCommand dotnet $r 'g1-restore-setup-regression'
    $receipt.nugetAudited=!$OfflineQa
    LocalCommand dotnet @('build','WarePro.sln','-c','Release','--no-restore','-m:1','-nr:false') 'g1-build'
    LocalCommand dotnet @('build','WarePro.SetupHelper.SqlRegressionTests/WarePro.SetupHelper.SqlRegressionTests.csproj','-c','Release','--no-restore','-m:1','-nr:false') 'g1-build-setup-regression'
    TestSuite 'WarePro.Desktop.Tests/WarePro.Desktop.Tests.csproj' 'g1-unit' 'Category!=SqlServerConcurrency&Category!=RealDatabase&FullyQualifiedName!~ReleaseWpfSmokeTests' 1000
}
$actions.G2={
    Start-OwnedSql
    TestSuite 'WarePro.SqlServer.Tests/WarePro.SqlServer.Tests.csproj' 'g2-sql-schema' '' 25
    TestSuite 'WarePro.SetupHelper.SqlRegressionTests/WarePro.SetupHelper.SqlRegressionTests.csproj' 'g2-setup-helper' 'FullyQualifiedName~MaintenanceLifecycleTests' 9
    TestSuite 'WarePro.SetupHelper.SqlRegressionTests/WarePro.SetupHelper.SqlRegressionTests.csproj' 'g2-sql-readiness' 'FullyQualifiedName~SqlReadinessPolicyTests' 9
    TestSuite 'WarePro.SetupHelper.SqlRegressionTests/WarePro.SetupHelper.SqlRegressionTests.csproj' 'g2-sql-permission' 'FullyQualifiedName~SqlCreateDatabasePermissionTests' 7
    TestSuite 'WarePro.Desktop.Tests/WarePro.Desktop.Tests.csproj' 'g2-desktop-real-sql' 'Category=SqlServerConcurrency' 9
    Assert-WareProDesktopSqlCoverage (Join-Path $run 'g2-desktop-real-sql.trx')
}
$actions.G3={
    TestSuite 'WarePro.Desktop.Tests/WarePro.Desktop.Tests.csproj' 'g3-business-cycle' 'FullyQualifiedName~SqlServerBusinessCycleTests' 2
    if(!(Test-Path -LiteralPath 'WarePro.Desktop.Tests/Localization/LocalizationTests.cs')){Stop-WareProBlocked 'Actual WPF localization tests not integrated.'}
    TestSuite 'WarePro.Desktop.Tests/WarePro.Desktop.Tests.csproj' 'g3-wpf-localization' 'FullyQualifiedName~LocalizationTests' 1
    $smoke=Join-Path $source 'installer/release/Invoke-WareProWpfSmoke.ps1'
    if(!(Test-Path -LiteralPath $smoke)){Stop-WareProBlocked 'Actual WPF smoke runner not yet integrated; SQL service tests alone are not GUI tests.'}
    # WPF runner contract: use only explicit ephemeral container master, isolated synthetic data and temp settings.
    LocalCommand pwsh @('-NoProfile','-File',$smoke,'-OutputDirectory',$run,'-Commit',$receipt.sourceCommit,'-Version',$receipt.version) 'g3-wpf'
    Hide-SqlSecret (Join-Path $run 'wpf-smoke.json')
    $e=Get-Content -LiteralPath (Join-Path $run 'wpf-smoke.json') -Raw|ConvertFrom-Json
    if($e.status -cne 'Passed' -or $e.commit -cne $receipt.sourceCommit -or $e.version -cne $receipt.version -or $e.actualWpf -ne $true -or $e.languageSwitchVerified -ne $true -or $e.routeCount -ne 24){throw 'WPF evidence absent or does not meet release contract.'}
    [ordered]@{wpfEvidence='wpf-smoke.json';sha256=(Get-FileHash -LiteralPath (Join-Path $run 'wpf-smoke.json')).Hash.ToLowerInvariant()}
}
$actions.G4={
    $thumb=if($Mode -eq 'ReleasePrep'){([string]$PublisherThumbprint).Replace(' ','').ToUpperInvariant()}else{''}
    $authenticode=($Mode -eq 'ReleasePrep' -and ![string]::IsNullOrEmpty($thumb))
    if($authenticode){$signtool=RequireTool signtool.exe $SignToolPath}
    $iscc=RequireTool ISCC.exe $IsccPath
    try { Test-WareProInnoCompiler -IsccPath $iscc -EvidenceDirectory $run }
    catch { Stop-WareProBlocked $_.Exception.Message }
    $state.publishApp=Join-Path $run 'app'
    $state.publishHelper=Join-Path $run 'helper'
    $r=@('publish','WarePro.Desktop/WarePro.Desktop.csproj','-c','Release','-r','win-x64','--self-contained','true','-m:1','-nr:false','-p:PublishReadyToRun=false','-p:DebugType=None','-p:DebugSymbols=false','-o',$state.publishApp)
    $r+="-p:WareProPublisherThumbprint=$thumb"; if($receipt.nugetLocked){$r+=@('-p:RestoreLockedMode=true','-p:RuntimeIdentifiers=win-x64')}
    if($OfflineQa){$r+='-p:NuGetAudit=false'} else {$r+=@('-warnaserror:NU1900,NU1903,NU1904,NU1905','-p:NuGetAudit=true','-p:NuGetAuditMode=all','-p:NuGetAuditLevel=low')}
    if(!$OfflineQa){$r+=@('-p:RestoreForceEvaluate=true','-p:RestoreNoHttpCache=true')}
    if($Mode -eq 'ReleasePrep'){$r+=@("-p:RestoreConfigFile=$run\release-nuget.config")}
    if($NuGetSource){$r+="-p:RestoreSources=$NuGetSource"}
    LocalCommand dotnet $r 'g4-publish-app'
    $r[1]='WarePro.SetupHelper/WarePro.SetupHelper.csproj';$r[$r.IndexOf('-o')+1]=$state.publishHelper
    LocalCommand dotnet $r 'g4-publish-helper'
    if(!(Test-Path -LiteralPath (Join-Path $state.publishApp 'WarePro.exe')) -or !(Test-Path -LiteralPath (Join-Path $state.publishHelper 'WarePro.SetupHelper.exe'))){throw 'Missing app or setup helper output.'}
    foreach($file in @((Join-Path $state.publishApp 'WarePro.exe'),(Join-Path $state.publishHelper 'WarePro.SetupHelper.exe'))){
        $info=(Get-Item -LiteralPath $file).VersionInfo
        $v=[version]$info.FileVersion
        $product=[string]$info.ProductVersion
        if($v.ToString(3) -ne $receipt.version -or $v.Revision -gt 0 -or $product.Split('+')[0] -ne $receipt.version){throw 'Published payload version mismatch.'}
        if($Mode -eq 'ReleasePrep' -and $product -cne "$($receipt.version)+$($receipt.sourceCommit)"){throw 'Payload informational source commit mismatch.'}
        [ordered]@{payload=[IO.Path]::GetFileName($file); version=$v.ToString(3); sha256=(Get-FileHash -LiteralPath $file).Hash.ToLowerInvariant()}
    }
    foreach($payload in @(@{dir=$state.publishApp;assembly='WarePro';desktop=$true},@{dir=$state.publishHelper;assembly='WarePro.SetupHelper';desktop=$false})){
        $runtimePath=Join-Path $payload.dir "$($payload.assembly).runtimeconfig.json"
        $runtime=Get-Content -LiteralPath $runtimePath -Raw|ConvertFrom-Json
        $frameworks=@($runtime.runtimeOptions.includedFrameworks)
        $core=@($frameworks|Where-Object name -ceq 'Microsoft.NETCore.App')
        $desktop=@($frameworks|Where-Object name -ceq 'Microsoft.WindowsDesktop.App')
        if($core.Count -ne 1 -or $core[0].version -cne $receipt.runtimeVersion -or ($payload.desktop -and ($desktop.Count -ne 1 -or $desktop[0].version -cne $receipt.runtimeVersion))){throw 'Published self-contained runtime mismatch.'}
        [ordered]@{payload="$($payload.assembly).runtimeconfig.json";runtime=$receipt.runtimeVersion;sha256=(Get-FileHash -LiteralPath $runtimePath).Hash.ToLowerInvariant()}
    }
    $appAssembly=Join-Path $state.publishApp 'WarePro.dll'
    $appPin=Get-WareProAssemblyPublisherPin $appAssembly
    if($appPin -cne $thumb){throw 'Published application Authenticode pin does not match approved configuration.'}
    $spki=Assert-WareProCompiledPublicKey $source $appAssembly
    [ordered]@{payload='WarePro.dll';publisherPin=$appPin;manifestPublicKeySha256=$spki;sha256=(Get-FileHash -LiteralPath $appAssembly).Hash.ToLowerInvariant()}
    $inputManifest=Join-Path $run 'warepro-payload.json'
    $manifestArgs=@{AppDirectory=$state.publishApp;HelperDirectory=$state.publishHelper;AppVersion=$receipt.version}
    $manifestProof=& "$PSScriptRoot/New-WareProPayloadManifest.ps1" @manifestArgs -OutputFile $inputManifest
    LocalCommand $iscc @("/O$run","/DPayloadManifest=$inputManifest","/DMyAppVersion=$($receipt.version)","/DPublishDir=$($state.publishApp)","/DSetupHelperDir=$($state.publishHelper)",(Join-Path $source 'installer/WarePro.iss')) 'g4-compile'
    $state.installer=Join-Path $run 'WarePro-Setup.exe'
    if(!(Test-Path -LiteralPath $state.installer)){throw 'Installer output absent.'}
    $readback=& "$PSScriptRoot/New-WareProPayloadManifest.ps1" @manifestArgs -OutputFile (Join-Path $run 'warepro-payload-after-compile.json')
    if($readback.sha256 -cne $manifestProof.sha256 -or (Get-FileHash -LiteralPath $inputManifest).Hash.ToLowerInvariant() -cne $manifestProof.sha256){throw 'Inno payload inputs changed during compilation.'}
    $actual=[version](Get-Item -LiteralPath $state.installer).VersionInfo.ProductVersion
    if($actual.ToString(3) -ne $receipt.version -or $actual.Revision -gt 0){throw 'Installer version does not match source.'}
    if($authenticode){
        LocalCommand $signtool @('sign','/sha1',$thumb,'/fd','SHA256','/tr',$TimestampUrl.AbsoluteUri,'/td','SHA256',$state.installer) 'g4-sign'
        $sig=Get-AuthenticodeSignature -FilePath $state.installer
        if($sig.Status -ne 'Valid' -or $sig.SignerCertificate.Thumbprint -ine $thumb -or !$sig.TimeStamperCertificate){throw 'Authenticode chain/publisher/timestamp did not verify.'}
    }
    if(!$authenticode -and (Get-AuthenticodeSignature -LiteralPath $state.installer).Status -ne 'NotSigned'){throw 'Unexpected signature on manifest-only installer.'}
    if($Mode -eq 'Qa'){
        $devPath=Join-Path $run "WarePro-Setup-QA-$($receipt.version).exe"
        Move-Item -LiteralPath $state.installer -Destination $devPath
        $state.installer=$devPath
    }
    $receipt.artifact=[ordered]@{payloadManifestSha256=$manifestProof.sha256;payloadFileCount=$manifestProof.files;file=([IO.Path]::GetFileName($state.installer));version=$receipt.version;bytes=(Get-Item $state.installer).Length;sha256=(Get-FileHash $state.installer).Hash.ToLowerInvariant();signed=[bool]$authenticode;authenticode=$(if($authenticode){'Valid'}else{'NotSigned'});publisherThumbprint='';timestampThumbprint='';devOnly=($Mode -eq 'Qa')}
    if($authenticode){$receipt.artifact.publisherThumbprint=$sig.SignerCertificate.Thumbprint; $receipt.artifact.timestampThumbprint=$sig.TimeStamperCertificate.Thumbprint}
    if($Mode -eq 'ReleasePrep'){
        if(!$ReleaseNotesFile -or !(Test-Path -LiteralPath $ReleaseNotesFile)){Stop-WareProBlocked 'Approved release notes required to draft the manifest.'}
        $notes=Get-Content -LiteralPath $ReleaseNotesFile -Raw
        if($notes.Length -lt 1 -or $notes.Length -gt 8000){throw 'Release notes must contain 1–8000 characters.'}
        $policy=Get-Content installer/release-policy.json -Raw|ConvertFrom-Json
        $receipt.manifest=[ordered]@{schemaVersion=1;version=$receipt.version;minimumClientVersion=$policy.minimumClientVersion;minimumSchemaVersion=$policy.minimumSchemaVersion;maximumSchemaVersion=$policy.maximumSchemaVersion;installerAssetName='WarePro-Setup.exe';installerSize=$receipt.artifact.bytes;sha256=$receipt.artifact.sha256;mandatory=$false;backupRequired=$true;publishedAtUtc=$null;releaseNotes=$notes;state='draft-not-for-updater'}
        # Draft has no publishedAtUtc yet and is intentionally non-consumable.
        $receipt.manifest|ConvertTo-Json -Depth 6|Set-Content -LiteralPath (Join-Path $run 'manifest-draft.json') -Encoding utf8
    }
    $receipt.artifact
}
$actions.G5={
    if($Mode -ne 'ReleasePrep'){Stop-WareProBlocked 'QA artifact is not release eligible.'}
    if($receipt.artifact.signed){
        $sigtool=RequireTool signtool.exe $SignToolPath
        LocalCommand $sigtool @('verify','/pa','/all','/tw',$state.installer) 'g5-signature'
    }
    $hash=(Get-FileHash -LiteralPath $state.installer).Hash.ToLowerInvariant()
    $size=(Get-Item -LiteralPath $state.installer).Length
    if($hash -cne $receipt.artifact.sha256 -or $size -ne $receipt.artifact.bytes -or
       [string](Get-AuthenticodeSignature -LiteralPath $state.installer).Status -cne $receipt.artifact.authenticode){throw 'Artifact integrity or Authenticode state changed before VM test.'}
    if(!$ConfirmDisposableVm -or $VmName -notmatch '^WarePro-QA-[a-zA-Z0-9_-]+$' -or !$VmCredential -or !$PreviousInstaller -or !$VmPath -or $VmId -notmatch '^[a-fA-F0-9-]{36}$'){
        Stop-WareProBlocked 'Explicit approved disposable VM name, path, GUID, credential and previous installer required. Never install on developer machine.'
    }
    $runner=Join-Path $source 'installer/release/Invoke-WareProVmSmoke.ps1'
    if(!(Test-Path -LiteralPath $runner -PathType Leaf) -or !(git ls-files --error-unmatch 'installer/release/Invoke-WareProVmSmoke.ps1' 2>$null)){
        Stop-WareProBlocked 'Reviewed and tracked Windows VM smoke runner not integrated. See README contract.'
    }
    [ordered]@{runner='Invoke-WareProVmSmoke.ps1';runnerSha256=(Get-FileHash -LiteralPath $runner).Hash.ToLowerInvariant()}
    $oldInstaller=(Resolve-Path -LiteralPath $PreviousInstaller).Path
    $oldVersion=[version](Get-Item -LiteralPath $oldInstaller).VersionInfo.FileVersion
    if([version]($oldVersion.ToString(3)) -ge [version]$receipt.version){throw 'Previous installer must be an older stable version.'}
    $oldHash=(Get-FileHash -LiteralPath $oldInstaller).Hash.ToLowerInvariant()
    if($oldHash -ceq $receipt.artifact.sha256){throw 'Upgrade test cannot use the same installer twice.'}
    if($FirstReleaseBootstrap){
        if(!$PreviousBaselineCommit -or !$PreviousBaselineSha256 -or !$PreviousBaselineReceiptPath){Stop-WareProBlocked 'First-release bootstrap requires exact approved prior commit, hash and independent baseline QA build receipt.'}
        $baselineReceipt=Get-Content -LiteralPath $PreviousBaselineReceiptPath -Raw|ConvertFrom-Json
        Assert-WareProBootstrapBaseline $baselineReceipt $PreviousBaselineCommit $PreviousBaselineSha256 $oldHash $oldVersion.ToString(3)
        if($baselineReceipt.artifactBytes -ne (Get-Item -LiteralPath $oldInstaller).Length){throw 'Bootstrap artifact length mismatch.'}
        $baselineDir=Split-Path -Parent (Resolve-Path -LiteralPath $PreviousBaselineReceiptPath).Path
        foreach($lock in @($baselineReceipt.locks)){
            if($lock.file -cnotmatch '^WarePro\.(Core|Desktop|SetupHelper)\.packages\.lock\.json$'){throw 'Unexpected bootstrap lock filename.'}
            $from=Join-Path $baselineDir $lock.file
            if((Get-FileHash -LiteralPath $from).Hash.ToLowerInvariant() -cne $lock.sha256){throw 'Bootstrap lock digest mismatch.'}
            $to=Join-Path $run ("bootstrap-"+$lock.file)
            Copy-Item -LiteralPath $from -Destination $to
            [ordered]@{log=[IO.Path]::GetFileName($to);sha256=$lock.sha256}
        }
        & git merge-base --is-ancestor $PreviousBaselineCommit $receipt.sourceCommit *> $null
        if($LASTEXITCODE -ne 0){throw 'Bootstrap baseline commit is not an ancestor of the tested release.'}
        [xml]$oldProject=(& git show "${PreviousBaselineCommit}:WarePro.Desktop/WarePro.Desktop.csproj" | Out-String)
        if($LASTEXITCODE -ne 0 -or [string]$oldProject.Project.PropertyGroup.VersionPrefix -cne $oldVersion.ToString(3)){throw 'Previous baseline commit version does not match installer.'}
        $receipt.previousBaseline=[ordered]@{commit=$PreviousBaselineCommit;sha256=$oldHash;version=$oldVersion.ToString(3);baselineReceiptSha256=(Get-FileHash -LiteralPath $PreviousBaselineReceiptPath).Hash.ToLowerInvariant()}
        $copy=Join-Path $run 'bootstrap-baseline-receipt.json'
        Copy-Item -LiteralPath $PreviousBaselineReceiptPath -Destination $copy
        [ordered]@{log='bootstrap-baseline-receipt.json';sha256=(Get-FileHash -LiteralPath $copy).Hash.ToLowerInvariant()}
    }else{
        if(!$PreviousManifestPath -or !$PreviousManifestSignaturePath){Stop-WareProBlocked 'Previous stable installer requires a detached manifest signature verified by the same pinned public key.'}
        $oldManifest=Assert-WareProManifestArtifact $source $PreviousManifestPath $PreviousManifestSignaturePath ($oldVersion.ToString(3)) $oldHash (Get-Item -LiteralPath $oldInstaller).Length
        foreach($pair in @(@($PreviousManifestPath,'previous-warepro-update.json'),@($PreviousManifestSignaturePath,'previous-warepro-update.json.sig'))){
            $dest=Join-Path $run $pair[1]
            Copy-Item -LiteralPath $pair[0] -Destination $dest
            [ordered]@{log=$pair[1];sha256=(Get-FileHash -LiteralPath $dest).Hash.ToLowerInvariant()}
        }
        $receipt.previousRelease=[ordered]@{version=$oldManifest.version;sha256=$oldHash;bytes=(Get-Item -LiteralPath $oldInstaller).Length}
    }
    if(Test-Path -LiteralPath (Join-Path $run 'vm-smoke.json')){throw 'Refusing stale VM proof.'}
    # Credentials are PSCredential in this process; the isolated VMware VIX guest runner uses its synthetic QA account transiently in vmrun arguments. Never serialize credentials to receipts or use real accounts.
    $oldSize=(Get-Item -LiteralPath $oldInstaller).Length
    Assert-WareProG4PayloadBinding $receipt.artifact $run $receipt.version
    $receipt.vmId=([guid]$VmId).ToString()
    $historicalArgs=@{}
    $qaPriorSchema=if($FirstReleaseBootstrap){12}else{[int]$oldManifest.maximumSchemaVersion}
    if($FirstReleaseBootstrap){$historicalArgs=@{HistoricalBaselineReceiptPath=$PreviousBaselineReceiptPath;HistoricalPayloadManifestPath=$HistoricalPayloadManifestPath;HistoricalHelperDirectory=$HistoricalHelperDirectory;HistoricalCompilerLogPath=$HistoricalCompilerLogPath}}
    & $runner -VmName $VmName -VmPath $VmPath -VmId ([guid]$VmId) -VmCredential $VmCredential -InstallerPath $state.installer -PreviousInstallerPath $oldInstaller -ExpectedInstallerSha256 $hash -ExpectedPayloadManifestSha256 $receipt.artifact.payloadManifestSha256 -PreviousSchema $qaPriorSchema -CandidateSchema $receipt.manifest.maximumSchemaVersion -ExpectedPreviousInstallerSha256 $oldHash -InstallerAuthenticode $receipt.artifact.authenticode -OutputDirectory $run -Commit $receipt.sourceCommit -Version $receipt.version -ConfirmDisposableVm -FirstReleaseBootstrap:$FirstReleaseBootstrap -PreviousBaselineCommit $PreviousBaselineCommit -AllowQaMicrosoftSqlDownload:$AllowQaMicrosoftSqlDownload -AllowDisposableQaAutologon:$AllowDisposableQaAutologon -SqlMediaPath $SqlMediaPath @historicalArgs | Out-Null
    $vmEvidence=Join-Path $run 'vm-smoke.json'
    $proof=Get-Content -LiteralPath $vmEvidence -Raw|ConvertFrom-Json
    Assert-WareProVmEvidence $proof $receipt.sourceCommit $receipt.version $hash $oldHash $VmId $size $oldSize $receipt.artifact.authenticode -PreviousSchema $qaPriorSchema -FirstReleaseBootstrap:$FirstReleaseBootstrap -PreviousBaselineCommit $PreviousBaselineCommit -AllowDisposableQaAutologon:$AllowDisposableQaAutologon -EvidenceRoot $run
    if((Get-FileHash -LiteralPath $state.installer).Hash.ToLowerInvariant() -cne $hash){throw 'Installer changed during VM rehearsal.'}
    [ordered]@{vmEvidence='vm-smoke.json';sha256=(Get-FileHash -LiteralPath $vmEvidence).Hash.ToLowerInvariant()}
}
try{
    Push-Location -LiteralPath $source
    $null=Invoke-WareProStages $actions $receipt $receiptPath $Through
}finally{
    Pop-Location
    [Environment]::SetEnvironmentVariable($connectionVariable,$oldConnection)
    [Environment]::SetEnvironmentVariable($mutatingVariable,$oldMutating)
    $receipt.sqlCleanup=Remove-OwnedSql
    if($receipt.sqlCleanup -eq $false){$receipt.complete=$false}
    $receipt.publishAllowed=($Mode -eq 'ReleasePrep' -and $receipt.complete -and !$receipt.dirty -and $receipt.nugetLocked -and $receipt.nugetAudited -and $null -ne $receipt.artifact -and $receipt.manifestSigningRequired -and $receipt.manifestSignatureStatus -ceq 'PendingPublication' -and $receipt.sqlCleanup -eq $true)
    $receipt.finishedAtUtc=[datetime]::UtcNow.ToString('o')
    Save-WareProReceipt $receipt $receiptPath
    $state.password=$null;$state.sql=$null
}
Write-Output "Receipt: $receiptPath"
if(@($receipt.stages.Values|Where-Object { $_.status -in 'Failed','Blocked'}).Count -or $receipt.sqlCleanup -eq $false){exit 1}
exit 0
