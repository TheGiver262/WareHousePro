#Requires -Version 7
# PUBLIC AppVeyor worker only. Do not run on a personal PC.
# Produces a single unsigned artifact for origin verification. Never signs
# or installs WarePro, publishes a GitHub release, or claims full release QA.
Set-StrictMode -Version Latest
$ErrorActionPreference='Stop'
$PSNativeCommandUseErrorActionPreference=$false

if($env:APPVEYOR -ine 'True' -or $env:APPVEYOR_REPO_NAME -ine 'TheGiver262/WareHousePro' -or
   $env:APPVEYOR_REPO_BRANCH -cne 'main' -or
   ![string]::IsNullOrWhiteSpace($env:APPVEYOR_PULL_REQUEST_NUMBER) -or $env:APPVEYOR_REPO_TAG -ieq 'true'){
    throw 'Only a public WareHousePro AppVeyor main-branch job (no PR or tag) is allowed.'
}
$source=(Resolve-Path -LiteralPath (Join-Path $PSScriptRoot '../..')).Path
if((Resolve-Path -LiteralPath $env:APPVEYOR_BUILD_FOLDER).Path -ine $source){throw 'Build folder mismatch.'}
$commit=[string]$env:APPVEYOR_REPO_COMMIT
if($commit -cnotmatch '^[0-9a-f]{40}$'){throw 'Expected complete immutable AppVeyor commit SHA.'}
$policy=Get-Content -LiteralPath (Join-Path $PSScriptRoot 'trusted-build.json') -Raw|ConvertFrom-Json
if($policy.schemaVersion -ne 1 -or $policy.repository -cne 'TheGiver262/WareHousePro' -or $policy.branch -cne 'main'){
    throw 'Unexpected source-controlled build policy.'
}
if($policy.targetFramework -cne 'net10.0-windows' -or $policy.sdk.version -cne '10.0.405' -or $policy.sdk.runtimeVersion -cne '10.0.16'){
    throw 'Review and re-pin the supported toolchain before changing targets.'
}
if($policy.sdk.url -cne "https://builds.dotnet.microsoft.com/dotnet/Sdk/$($policy.sdk.version)/dotnet-sdk-$($policy.sdk.version)-win-x64.zip" -or
   $policy.sdk.sha512 -notmatch '^[a-fA-F0-9]{128}$' -or
   $policy.inno.version -cne '6.7.3' -or
   $policy.inno.url -cne 'https://github.com/jrsoftware/issrc/releases/download/is-6_7_3/innosetup-6.7.3.exe' -or
   $policy.inno.sha256 -notmatch '^[a-fA-F0-9]{64}$'){throw 'Unexpected pinned vendor metadata.'}
$pin=[string]$policy.publisherThumbprint
$signingReady=$policy.releaseSigningReady -eq $true
if($signingReady){
    if($pin -notmatch '^[a-fA-F0-9]{40}$'){throw 'Approved certificate pin is required before release signing intake.'}
} elseif(![string]::IsNullOrWhiteSpace($pin)){throw 'Do not set release pin before signing policy approval.'}

function Git-Read([string[]]$Arguments){
    $output=@(& git -C $source @Arguments)
    if($LASTEXITCODE -ne 0){throw "Git check failed: $($Arguments[0])"}
    return $output
}
function Assert-ImmutablePublicSource {
    $head=[string](Git-Read @('rev-parse','HEAD'))
    $origin=[string](Git-Read @('remote','get-url','origin'))
    if($head.Trim() -cne $commit -or $origin.Trim() -inotmatch '^https://github\.com/TheGiver262/WareHousePro(\.git)?/?$'){
        throw 'Unexpected public origin or source commit.'
    }
    if(@(Git-Read @('status','--porcelain','--untracked-files=normal')).Count){throw 'Source tree is not clean.'}
}
function Download-Pinned([string]$Url,[string]$Path,[string]$Hash,[string]$Algorithm){
    if(([uri]$Url).Scheme -cne 'https'){throw 'Only vendor HTTPS downloads are allowed.'}
    Invoke-WebRequest -Uri $Url -OutFile $Path -TimeoutSec 600
    if((Get-FileHash -LiteralPath $Path -Algorithm $Algorithm).Hash -ine $Hash){throw 'Pinned toolchain checksum mismatch.'}
}
function Run-Checked([string]$Command,[string[]]$Arguments,[string]$Label){
    Write-Host "Running $Label"
    & $Command @Arguments
    if($LASTEXITCODE -ne 0){throw "$Label failed ($LASTEXITCODE)."}
}
function Project-Property([string]$Project,[string]$Property){
    [xml]$xml=Get-Content -LiteralPath (Join-Path $source $Project) -Raw
    $values=@($xml.Project.PropertyGroup|ForEach-Object { $_.ChildNodes }|Where-Object LocalName -eq $Property|ForEach-Object InnerText)
    if($values.Count -ne 1){throw "Invalid $Property in $Project"}
    return [string]$values[0]
}
function Assert-Payload([string]$Directory,[string]$AssemblyName,[bool]$WindowsDesktop){
    $exe=Join-Path $Directory "$AssemblyName.exe"
    $info=(Get-Item -LiteralPath $exe).VersionInfo
    if(([version]$info.FileVersion).ToString(3) -cne $version -or $info.ProductVersion -cne "$version+$commit"){
        throw 'Published payload version or commit mismatch.'
    }
    $runtime=Get-Content -LiteralPath (Join-Path $Directory "$AssemblyName.runtimeconfig.json") -Raw|ConvertFrom-Json
    $frameworks=@($runtime.runtimeOptions.includedFrameworks)
    $core=@($frameworks|Where-Object name -ceq 'Microsoft.NETCore.App')
    $desktop=@($frameworks|Where-Object name -ceq 'Microsoft.WindowsDesktop.App')
    if($core.Count -ne 1 -or $core[0].version -cne $policy.sdk.runtimeVersion -or
       ($WindowsDesktop -and ($desktop.Count -ne 1 -or $desktop[0].version -cne $policy.sdk.runtimeVersion))){
        throw 'Published runtime versions do not match the reviewed self-contained runtime.'
    }
}

Assert-ImmutablePublicSource
$app='WarePro.Desktop/WarePro.Desktop.csproj'
$helper='WarePro.SetupHelper/WarePro.SetupHelper.csproj'
$version=Project-Property $app 'VersionPrefix'
if($version -cnotmatch '^(0|[1-9]\d*)\.(0|[1-9]\d*)\.(0|[1-9]\d*)$' -or (Project-Property $helper 'VersionPrefix') -cne $version){
    throw 'Stable application/helper version mismatch.'
}
foreach($project in @($app,$helper)){
    if((Project-Property $project 'TargetFramework') -cne $policy.targetFramework){throw 'Unexpected runtime target.'}
}

$temp=Join-Path ([IO.Path]::GetTempPath()) ("WarePro-Public-Origin-"+[guid]::NewGuid().ToString('N'))
$output=Join-Path $source 'artifacts/appveyor'
if(Test-Path -LiteralPath $output){throw 'Unexpected existing output.'}
[IO.Directory]::CreateDirectory($temp)|Out-Null
[IO.Directory]::CreateDirectory($output)|Out-Null
$sdkZip=Join-Path $temp 'sdk.zip'
$sdkDir=Join-Path $temp 'sdk'
$innoExe=Join-Path $temp 'innosetup.exe'
$innoDir=Join-Path $temp 'inno'
Download-Pinned $policy.sdk.url $sdkZip $policy.sdk.sha512 SHA512
Expand-Archive -LiteralPath $sdkZip -DestinationPath $sdkDir
$dotnet=Join-Path $sdkDir 'dotnet.exe'
$env:DOTNET_ROOT=$sdkDir
$env:DOTNET_MULTILEVEL_LOOKUP='0'
$env:DOTNET_CLI_HOME=Join-Path $temp 'dotnet-home'
$env:DOTNET_CLI_TELEMETRY_OPTOUT='1'
$env:DOTNET_NOLOGO='1'
$env:NUGET_PACKAGES=Join-Path $temp 'nuget-packages'
$env:NUGET_HTTP_CACHE_PATH=Join-Path $temp 'nuget-http'
$env:NUGET_PLUGINS_CACHE_PATH=Join-Path $temp 'nuget-plugins'
$env:NUGET_CREDENTIALPROVIDER_SESSIONTOKENCACHE_ENABLED='false'
$actualSdk=(& $dotnet --version).Trim()
if($LASTEXITCODE -ne 0 -or $actualSdk -cne $policy.sdk.version){throw 'Pinned SDK version check failed.'}

Download-Pinned $policy.inno.url $innoExe $policy.inno.sha256 SHA256
$signature=Get-AuthenticodeSignature -LiteralPath $innoExe
if($signature.Status -ne 'Valid' -or !$signature.SignerCertificate -or
   $signature.SignerCertificate.GetNameInfo([Security.Cryptography.X509Certificates.X509NameType]::SimpleName,$false) -notin @('Pyrsys B.V.','Jordan Russell')){
    throw 'Unexpected Inno Setup vendor signature.'
}
# Install only the hash-pinned compiler on this disposable AppVeyor worker.
$process=Start-Process -FilePath $innoExe -ArgumentList @('/VERYSILENT','/SUPPRESSMSGBOXES','/NORESTART','/NOICONS',('/DIR="'+$innoDir+'"')) -Wait -PassThru -WindowStyle Hidden
if($process.ExitCode -ne 0){throw "Inno compiler installation failed ($($process.ExitCode))."}
$iscc=Join-Path $innoDir 'ISCC.exe'
. (Join-Path $source 'installer/release/ReleaseStages.ps1')
$compiler=Test-WareProInnoCompiler -IsccPath $iscc -EvidenceDirectory (Join-Path $temp 'compiler-probe')
if(([version]$compiler.compilerVersion).ToString(3) -cne $policy.inno.version){throw 'Unexpected Inno engine version.'}

$nugetConfig=Join-Path $temp 'NuGet.Config'
@('<configuration>',
  '  <packageSources><clear /><add key="nuget.org" value="https://api.nuget.org/v3/index.json" /></packageSources>',
  '  <auditSources><clear /><add key="nuget.org" value="https://api.nuget.org/v3/index.json" /></auditSources>',
  '</configuration>')|Set-Content -LiteralPath $nugetConfig -Encoding utf8
$lockPaths=@(Git-Read @('ls-files','*packages.lock.json'))
if($lockPaths.Count -lt 6){throw 'Required dependency lockfiles not tracked.'}
$locks=@($lockPaths|ForEach-Object{[ordered]@{path=$_;sha256=(Get-FileHash -LiteralPath (Join-Path $source $_) -Algorithm SHA256).Hash.ToLowerInvariant()}})
$restoreArgs=@('--locked-mode','--no-http-cache','--configfile',$nugetConfig,'--disable-parallel','-m:1','-nr:false',
  '-p:RuntimeIdentifiers=win-x64',"-p:RuntimeFrameworkVersion=$($policy.sdk.runtimeVersion)",
  '-p:NuGetAudit=true','-p:NuGetAuditMode=all','-p:NuGetAuditLevel=low','-warnaserror:NU1900,NU1901,NU1902,NU1903,NU1904,NU1905')

Push-Location -LiteralPath $source
try{
    Run-Checked $dotnet (@('restore','WarePro.sln')+$restoreArgs) 'locked solution restore with online vulnerability audit'
    Run-Checked $dotnet (@('restore','WarePro.SetupHelper.SqlRegressionTests/WarePro.SetupHelper.SqlRegressionTests.csproj')+$restoreArgs) 'locked setup regression restore with online audit'
    Run-Checked $dotnet @('build','WarePro.sln','-c','Release','--no-restore','-m:1','-p:RuntimeIdentifiers=win-x64',
      "-p:RuntimeFrameworkVersion=$($policy.sdk.runtimeVersion)",'-p:ContinuousIntegrationBuild=true','-p:Deterministic=true') 'Release compile'
    $appOut=Join-Path $temp 'app'
    $helperOut=Join-Path $temp 'helper'
    $publishArgs=@('-c','Release','-r','win-x64','--self-contained','true','--no-restore','-p:RestoreLockedMode=true',
      '-p:RuntimeIdentifiers=win-x64',"-p:RuntimeFrameworkVersion=$($policy.sdk.runtimeVersion)",
      '-p:ContinuousIntegrationBuild=true','-p:Deterministic=true',"-p:SourceRevisionId=$commit","-p:WareProPublisherThumbprint=$pin",
      '-p:PublishReadyToRun=false','-p:DebugType=None','-p:DebugSymbols=false')
    Run-Checked $dotnet (@('publish',$app)+$publishArgs+@('-o',$appOut)) 'publish application'
    Run-Checked $dotnet (@('publish',$helper)+$publishArgs+@('-o',$helperOut)) 'publish setup helper'
    Assert-Payload $appOut 'WarePro' $true
    Assert-Payload $helperOut 'WarePro.SetupHelper' $false
    if([string](Get-WareProAssemblyPublisherPin (Join-Path $appOut 'WarePro.dll')) -ine $pin){throw 'Publisher pin mismatch in published application.'}
    $releasePolicy=Get-Content -LiteralPath 'installer/release-policy.json' -Raw|ConvertFrom-Json
    $compileDir=Join-Path $temp 'compiled'
    [IO.Directory]::CreateDirectory($compileDir)|Out-Null
    Run-Checked $iscc @("/O$compileDir","/DMyAppVersion=$version","/DMySchemaRelease=$($releasePolicy.maximumSchemaVersion)",
      "/DPublishDir=$appOut","/DSetupHelperDir=$helperOut",(Join-Path $source 'installer/WarePro.iss')) 'compile unsigned installer'
    $installer=Join-Path $compileDir 'WarePro-Setup.exe'
    $info=(Get-Item -LiteralPath $installer).VersionInfo
    if($info.ProductName -cne 'WarePro' -or $info.ProductVersion -cne $version -or ([version]$info.FileVersion).ToString(3) -cne $version){
        throw 'Installer product metadata mismatch.'
    }
    if((Get-AuthenticodeSignature -LiteralPath $installer).Status -ne 'NotSigned'){throw 'Expected unsigned signing input.'}
    Assert-ImmutablePublicSource
    foreach($lock in $locks){
        if((Get-FileHash -LiteralPath (Join-Path $source $lock.path) -Algorithm SHA256).Hash -ine $lock.sha256){throw 'Dependency lockfile changed.'}
    }
    $staging=Join-Path $temp 'signing-input'
    [IO.Directory]::CreateDirectory($staging)|Out-Null
    $unsigned=Join-Path $staging 'WarePro-Setup-UNSIGNED-CI.exe'
    Copy-Item -LiteralPath $installer -Destination $unsigned
    [ordered]@{
        purpose='Unsigned origin evidence only; no public release or G0-G5 certification'
        artifact='WarePro-Setup-UNSIGNED-CI.exe'; artifactSha256=(Get-FileHash -LiteralPath $unsigned -Algorithm SHA256).Hash.ToLowerInvariant()
        artifactBytes=(Get-Item -LiteralPath $unsigned).Length; repository=$policy.repository; branch=$policy.branch
        sourceCommit=$commit; version=$version; schema=$releasePolicy.maximumSchemaVersion
        buildId=[string]$env:APPVEYOR_BUILD_ID; jobId=[string]$env:APPVEYOR_JOB_ID
        sdkVersion=$actualSdk; runtimeVersion=$policy.sdk.runtimeVersion; sdkSha512=$policy.sdk.sha512
        innoCompilerVersion=$compiler.compilerVersion; innoInstallerSha256=$policy.inno.sha256; compilerComponents=$compiler.binaries
        packageLocks=$locks; lockedOnlineAudit=$true; scope='compile and package only; SQL/WPF/Windows VM QA separate'
        publisherPin=$pin; releaseSigningReady=$signingReady; published=$false
    }|ConvertTo-Json -Depth 9|Set-Content -LiteralPath (Join-Path $staging 'origin.json') -Encoding utf8
    "UNSIGNED CI INPUT; NOT FOR INSTALLATION OR REDISTRIBUTION. Commit $commit. Only for approved origin-verification intake; no public release or full QA implied."|
        Set-Content -LiteralPath (Join-Path $staging 'UNSIGNED_CI_ONLY.txt') -Encoding utf8
    $zip=Join-Path $output 'WarePro-SignPath-Unsigned-CI.zip'
    Compress-Archive -LiteralPath @($unsigned,(Join-Path $staging 'origin.json'),(Join-Path $staging 'UNSIGNED_CI_ONLY.txt')) -DestinationPath $zip -CompressionLevel Optimal
    Write-Host "Unsigned signing-input ZIP: SHA256 $((Get-FileHash -LiteralPath $zip -Algorithm SHA256).Hash)"
} finally { Pop-Location }
