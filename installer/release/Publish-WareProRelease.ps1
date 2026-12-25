#Requires -Version 7
# Explicit owner-approved publication only. This script is NOT called by preflight.
[CmdletBinding(SupportsShouldProcess,ConfirmImpact='High')]
param(
    [Parameter(Mandatory)][string]$ReceiptPath,
    [ValidatePattern('^[a-fA-F0-9]{40}$')][string]$ExpectedPublisherThumbprint,
    [Parameter(Mandatory)][ValidatePattern('^[a-zA-Z0-9-]+$')][string]$ExpectedGitHubLogin,
    [Parameter(Mandatory)][string]$ConfirmRepository,
    [string]$SignToolPath,
    [switch]$ApproveQaAutologonEvidence,
    [switch]$ApprovePublish
)
Set-StrictMode -Version Latest
$ErrorActionPreference='Stop'
$PSNativeCommandUseErrorActionPreference=$false
. "$PSScriptRoot/ReleaseStages.ps1"
$repo='TheGiver262/WareHousePro'
$qualifiedRepo="github.com/$repo"
if(!$ApprovePublish -or $ConfirmRepository -cne $repo){
    throw 'Publication requires explicit -ApprovePublish and exact approved repository. Nothing was sent.'
}
$source=Split-Path -Parent (Split-Path -Parent $PSScriptRoot)
$receiptFile=(Resolve-Path -LiteralPath $ReceiptPath).Path
$run=Split-Path -Parent $receiptFile
$receipt=Get-Content -LiteralPath $receiptFile -Raw|ConvertFrom-Json
$publicationReceipt=Join-Path $run 'publication-receipt.json'
if(Test-Path -LiteralPath $publicationReceipt){throw 'Publication already attempted. Reconcile the existing draft/release manually; never overwrite.'}
$head=(& git -C $source rev-parse HEAD).Trim()
if($LASTEXITCODE -ne 0 -or $head -notmatch '^[a-f0-9]{40}$' -or @(& git -C $source status --porcelain --untracked-files=normal).Count){throw 'Publishing requires the clean, tested Git checkout.'}
[xml]$app=Get-Content -LiteralPath (Join-Path $source 'WarePro.Desktop/WarePro.Desktop.csproj') -Raw
[xml]$helper=Get-Content -LiteralPath (Join-Path $source 'WarePro.SetupHelper/WarePro.SetupHelper.csproj') -Raw
$version=[string]$app.Project.PropertyGroup.VersionPrefix
if([string]$helper.Project.PropertyGroup.VersionPrefix -cne $version){throw 'Version mismatch in source.'}
$sdkPin=(Get-Content -LiteralPath (Join-Path $source 'global.json') -Raw|ConvertFrom-Json).sdk.version
$runtime=[string]$app.Project.PropertyGroup.RuntimeFrameworkVersion
if($receipt.sdkVersion -cne $sdkPin -or $receipt.runtimeVersion -cne $runtime -or $runtime -notmatch '^10\.0\.\d+$' -or [string]$helper.Project.PropertyGroup.RuntimeFrameworkVersion -cne $runtime){throw 'SDK/runtime proof does not match the approved source.'}
$policy=Get-Content -LiteralPath (Join-Path $source 'installer/release-policy.json') -Raw|ConvertFrom-Json
$settings=Get-Content -LiteralPath (Join-Path $source 'WarePro.Desktop/Configuration/WareProSettings.cs') -Raw
$iss=Get-Content -LiteralPath (Join-Path $source 'installer/WarePro.iss') -Raw
$client=Get-Content -LiteralPath (Join-Path $source 'WarePro.Desktop/Updates/GitHubReleaseClient.cs') -Raw
if(!$settings.Contains('= "'+$repo+'"') -or !$iss.Contains("AppUpdatesURL=https://github.com/$repo/releases") -or
   !$client.Contains('InstallerAssetName = "WarePro-Setup.exe"') -or !$client.Contains('ManifestAssetName = "warepro-update.json"') -or !$client.Contains('ManifestSignatureAssetName = "warepro-update.json.sig"')){
    throw 'Configured updater feed/assets do not match the approved publisher repository.'
}
$pin=([string]$ExpectedPublisherThumbprint).ToUpperInvariant()
$installer=Join-Path $run 'WarePro-Setup.exe'
if(!(Test-Path -LiteralPath $installer -PathType Leaf)){throw 'Canonical tested installer not present.'}
$size=(Get-Item -LiteralPath $installer).Length
$hash=(Get-FileHash -LiteralPath $installer).Hash.ToLowerInvariant()
Assert-WareProPublishReceipt $receipt $head $version $pin $hash $size
if($receipt.toolSha256 -cne (Get-FileHash -LiteralPath (Join-Path $PSScriptRoot 'Invoke-WareProRelease.ps1')).Hash.ToLowerInvariant()){throw 'Preflight tool changed since tested receipt.'}
if($receipt.manifest.minimumClientVersion -cne $policy.minimumClientVersion -or
   $receipt.manifest.minimumSchemaVersion -ne $policy.minimumSchemaVersion -or $receipt.manifest.maximumSchemaVersion -ne $policy.maximumSchemaVersion){throw 'Manifest release policy mismatch.'}
# Validate every referenced evidence digest and expected suites before external writes.
foreach($stage in 'G0','G1','G2','G3','G4','G5'){
    foreach($proof in $receipt.stages.$stage.evidence){
        foreach($kind in 'log','wpfEvidence','vmEvidence'){
            $value=$proof.PSObject.Properties[$kind]
            if(!$value){continue}
            $name=[string]$value.Value
            if(!$name -or $name -cne [IO.Path]::GetFileName($name)){throw 'Unexpected evidence path.'}
            $fp=Join-Path $run $name
            if(!(Test-Path -LiteralPath $fp -PathType Leaf) -or $proof.sha256 -cne (Get-FileHash -LiteralPath $fp).Hash.ToLowerInvariant()){throw "Evidence digest mismatch: $name"}
        }
    }
}
$requiredProofs=@{
    G0=@('g0-stage-contract.log','g0-publish-contract.log')
    G1=@('g1-unit.trx')
    G2=@('g2-sql-schema.trx','g2-setup-helper.trx','g2-sql-readiness.trx','g2-sql-permission.trx','g2-desktop-real-sql.trx')
    G3=@('g3-business-cycle.trx','g3-wpf-localization.trx','wpf-smoke.json')
    G5=@('vm-smoke.json')

}
if($receipt.bootstrap -isnot [bool]){throw 'Receipt bootstrap flag missing.'}
if($receipt.bootstrap){$requiredProofs.G5+=@('bootstrap-baseline-receipt.json','bootstrap-WarePro.Core.packages.lock.json','bootstrap-WarePro.Desktop.packages.lock.json','bootstrap-WarePro.SetupHelper.packages.lock.json')}
else{$requiredProofs.G5+=@('previous-warepro-update.json','previous-warepro-update.json.sig')}
if($receipt.artifact.signed){$requiredProofs.G5+=@('g5-signature.log')}
foreach($stage in $requiredProofs.Keys){
    foreach($name in $requiredProofs[$stage]){
        $found=@($receipt.stages.$stage.evidence|Where-Object {
            ($_.PSObject.Properties['log'] -and $_.log -ceq $name) -or
            ($_.PSObject.Properties['wpfEvidence'] -and $_.wpfEvidence -ceq $name) -or
            ($_.PSObject.Properties['vmEvidence'] -and $_.vmEvidence -ceq $name)
        })
        if($found.Count -ne 1){throw "Missing or duplicate receipt evidence: $stage $name"}
    }
}
foreach($entry in @{ 'g1-unit.trx'=1000; 'g2-sql-schema.trx'=25; 'g2-setup-helper.trx'=9; 'g2-sql-readiness.trx'=9; 'g2-sql-permission.trx'=7; 'g2-desktop-real-sql.trx'=9; 'g3-business-cycle.trx'=2; 'g3-wpf-localization.trx'=1 }.GetEnumerator()){
    $null=Read-WareProTrx (Join-Path $run $entry.Key) $entry.Value
}
Assert-WareProDesktopSqlCoverage (Join-Path $run 'g2-desktop-real-sql.trx') | Out-Null
$wpf=Get-Content -LiteralPath (Join-Path $run 'wpf-smoke.json') -Raw|ConvertFrom-Json
if($wpf.status -cne 'Passed' -or $wpf.commit -cne $head -or $wpf.version -cne $version -or $wpf.actualWpf -ne $true -or $wpf.languageSwitchVerified -ne $true -or $wpf.routeCount -ne 24){throw 'Full WPF smoke proof missing.'}
$vm=Get-Content -LiteralPath (Join-Path $run 'vm-smoke.json') -Raw|ConvertFrom-Json
if(($vm.previousInstallerSha256 -ceq $hash) -or $vm.previousInstallerSha256 -cnotmatch '^[0-9a-f]{64}$' -or $vm.vmId -notmatch '^[a-f0-9-]{36}$'){throw 'Invalid VM identity or previous installer digest.'}
$baselineCommit=''
$previousBytes=0
if($receipt.bootstrap){
    $baselineCommit=$receipt.previousBaseline.commit
    $baselineProof=Join-Path $run 'bootstrap-baseline-receipt.json'
    if((Get-FileHash -LiteralPath $baselineProof).Hash.ToLowerInvariant() -cne $receipt.previousBaseline.baselineReceiptSha256){throw 'Bootstrap baseline receipt digest mismatch.'}
    $b=Get-Content -LiteralPath $baselineProof -Raw|ConvertFrom-Json
    Assert-WareProBootstrapBaseline $b $baselineCommit $receipt.previousBaseline.sha256 $vm.previousInstallerSha256 $receipt.previousBaseline.version
    $previousBytes=$b.artifactBytes
    foreach($lock in @($b.locks)){
        if($lock.file -cnotmatch '^WarePro\.(Core|Desktop|SetupHelper)\.packages\.lock\.json$' -or (Get-FileHash -LiteralPath (Join-Path $run ("bootstrap-"+$lock.file))).Hash.ToLowerInvariant() -cne $lock.sha256){throw 'Copied bootstrap lock evidence does not match original receipt.'}
    }
    & git -C $source merge-base --is-ancestor $baselineCommit $head *> $null
    if($LASTEXITCODE -ne 0){throw 'Bootstrap source is not ancestor.'}
}
$qaPriorSchema=12
if(!$receipt.bootstrap){
    $previousBytes=$receipt.previousRelease.bytes
    $priorSigned=Assert-WareProManifestArtifact $source (Join-Path $run 'previous-warepro-update.json') (Join-Path $run 'previous-warepro-update.json.sig') $receipt.previousRelease.version $vm.previousInstallerSha256 $previousBytes
    $qaPriorSchema=[int]$priorSigned.maximumSchemaVersion
}
if($receipt.vmId -notmatch '^[a-fA-F0-9-]{36}$'){throw 'Approved VM ID absent in release receipt.'}
if($receipt.qaAutologonAllowed -isnot [bool] -or ($receipt.qaAutologonAllowed -and !$ApproveQaAutologonEvidence)){throw 'Publication requires explicit approval of the isolated QA autologon evidence mode.'}
Assert-WareProG4PayloadBinding $receipt.artifact $run $version
Assert-WareProVmEvidence $vm $head $version $hash $vm.previousInstallerSha256 $receipt.vmId $size $previousBytes $receipt.artifact.authenticode -PreviousSchema $qaPriorSchema -FirstReleaseBootstrap:$receipt.bootstrap -PreviousBaselineCommit $baselineCommit -AllowDisposableQaAutologon:$receipt.qaAutologonAllowed -EvidenceRoot $run
$compilerProof=@($receipt.stages.G4.evidence|Where-Object {$_.PSObject.Properties['compilerVersion'] -and $_.PSObject.Properties['probeLog']})
$compilerLog=Join-Path $run 'inno-compiler-probe.log'
if($compilerProof.Count -ne 1 -or [version]$compilerProof[0].compilerVersion -lt [version]'6.5.0' -or $compilerProof[0].signature -cne 'Valid' -or
   $compilerProof[0].probeLog -cne 'inno-compiler-probe.log' -or $compilerProof[0].probeLogSha256 -cne (Get-FileHash -LiteralPath $compilerLog).Hash.ToLowerInvariant()){throw 'Verified Inno compiler probe evidence missing or changed.'}
$payload=Join-Path $run 'app/WarePro.dll'
if((Get-WareProAssemblyPublisherPin $payload) -cne $pin){throw 'Tested application Authenticode pin mismatch.'}
$spki=Assert-WareProCompiledPublicKey $source $payload
$payloadEvidence=@($receipt.stages.G4.evidence|Where-Object { $_.PSObject.Properties['payload'] -and $_.payload -ceq 'WarePro.dll'})
if($payloadEvidence.Count -ne 1 -or $payloadEvidence[0].manifestPublicKeySha256 -cne $spki -or $payloadEvidence[0].sha256 -cne (Get-FileHash -LiteralPath $payload).Hash.ToLowerInvariant()){throw 'Application payload digest mismatch.'}
foreach($item in @(@{name='WarePro.runtimeconfig.json';dir='app';desktop=$true},@{name='WarePro.SetupHelper.runtimeconfig.json';dir='helper';desktop=$false})){
    $runtimePath=Join-Path (Join-Path $run $item.dir) $item.name
    $proof=@($receipt.stages.G4.evidence|Where-Object {$_.PSObject.Properties['payload'] -and $_.payload -ceq $item.name})
    if($proof.Count -ne 1 -or $proof[0].runtime -cne $runtime -or $proof[0].sha256 -cne (Get-FileHash -LiteralPath $runtimePath).Hash.ToLowerInvariant()){throw 'Runtime payload digest mismatch.'}
    $frameworks=@((Get-Content -LiteralPath $runtimePath -Raw|ConvertFrom-Json).runtimeOptions.includedFrameworks)
    $core=@($frameworks|Where-Object name -ceq 'Microsoft.NETCore.App')
    $desktop=@($frameworks|Where-Object name -ceq 'Microsoft.WindowsDesktop.App')
    if($core.Count -ne 1 -or $core[0].version -cne $runtime -or ($item.desktop -and ($desktop.Count -ne 1 -or $desktop[0].version -cne $runtime))){throw 'Unexpected runtime in publication payload.'}
}
$sig=Get-AuthenticodeSignature -FilePath $installer
if($receipt.artifact.signed){
    if($sig.Status -ne 'Valid' -or $sig.SignerCertificate.Thumbprint -ine $pin -or !$sig.TimeStamperCertificate -or $sig.TimeStamperCertificate.Thumbprint -ine $receipt.artifact.timestampThumbprint){throw 'Optional Authenticode publisher or timestamp verification failed.'}
    $signTool=(Resolve-Path -LiteralPath $SignToolPath).Path
    & $signTool verify /pa /all /tw $installer *> $null
    if($LASTEXITCODE -ne 0){throw 'Independent SignTool verification failed.'}
}elseif($sig.Status -ne 'NotSigned' -or $SignToolPath){throw 'Manifest-only installer must accurately remain unsigned.'}
if(([version](Get-Item -LiteralPath $installer).VersionInfo.FileVersion).ToString(3) -cne $version){throw 'Installer version changed.'}
$runnerEvidence=@($receipt.stages.G5.evidence|Where-Object {$_.PSObject.Properties['runner'] -and $_.runner -ceq 'Invoke-WareProVmSmoke.ps1'})
$runner=Join-Path $PSScriptRoot 'Invoke-WareProVmSmoke.ps1'
if($runnerEvidence.Count -ne 1 -or !(Test-Path -LiteralPath $runner -PathType Leaf) -or $runnerEvidence[0].runnerSha256 -cne (Get-FileHash -LiteralPath $runner).Hash.ToLowerInvariant()){throw 'Reviewed VM runner proof missing or changed.'}
Assert-WareProLocalReleaseKey $source
$manifest=New-WareProPublicationManifest $receipt.manifest ([datetimeoffset]::UtcNow)
if(!$PSCmdlet.ShouldProcess("$repo release v$version from $head","Create draft, verify its downloaded assets, and publish")){return}
# Check actual authorized CLI account and public release feed. No token is read, written or displayed.
$nativeGh=(Get-Command gh.exe -CommandType Application -ErrorAction Stop).Source
function Gh {
    param([string[]]$Arguments)
    $result=& $nativeGh @Arguments 2>$null
    if($LASTEXITCODE -ne 0){throw "GitHub CLI failed ($($Arguments[0]) $($Arguments[1])). Review account/repo access or draft state."}
    return ($result -join [Environment]::NewLine)
}
$login=(Gh @('api','user','--hostname','github.com','--jq','.login')).Trim()
if($login -cne $ExpectedGitHubLogin){throw 'Authenticated GitHub user is not the explicitly approved account.'}
$remote=(Gh @('repo','view',$qualifiedRepo,'--json','nameWithOwner,visibility,viewerPermission,defaultBranchRef,isArchived'))|ConvertFrom-Json
if($remote.nameWithOwner -cne $repo -or $remote.visibility -ne 'PUBLIC' -or $remote.isArchived -or $remote.viewerPermission -notin @('ADMIN','MAINTAIN','WRITE') -or !$remote.defaultBranchRef.name){throw 'Approved release feed is not a writable public repository.'}
$tag="v$version"
$branch=$remote.defaultBranchRef.name
$remoteHead=(Gh @('api',"repos/$repo/commits/$branch",'--hostname','github.com','--jq','.sha')).Trim()
if($remoteHead -cne $head){throw 'Remote default branch is not the exact tested source commit. Synchronize and rerun preflight if needed.'}
# Paginate every release, including drafts; a first-release decision must not overlook old public releases.
$releaseLines=Gh @('api',"repos/$repo/releases?per_page=100",'--hostname','github.com','--paginate','--jq','.[] | {tagName: .tag_name, isDraft: .draft, isPrerelease: .prerelease}')
$releases=@($releaseLines -split '\r?\n'|Where-Object {!([string]::IsNullOrWhiteSpace($_))}|ForEach-Object {$_|ConvertFrom-Json})
Assert-WareProFeedVersion $releases $version -FirstReleaseBootstrap:$receipt.bootstrap
if(!$receipt.bootstrap){
    $latestStable=@($releases|Where-Object {!$_.isDraft -and !$_.isPrerelease -and $_.tagName -match '^v\d+\.\d+\.\d+$'}|Sort-Object { [version]$_.tagName.Substring(1) } -Descending|Select-Object -First 1)
    if($latestStable.Count -ne 1 -or $latestStable[0].tagName -cne "v$($receipt.previousRelease.version)"){throw 'Test previous installer does not match current prior stable feed.'}
    # Prove the VM used the actual published prior release, not another locally signed build of that version.
    $previousTag=$latestStable[0].tagName
    $prior=Join-Path $run 'verified-previous-public-download'
    [IO.Directory]::CreateDirectory($prior)|Out-Null
    foreach($name in 'WarePro-Setup.exe','warepro-update.json','warepro-update.json.sig'){
        Invoke-WebRequest -Uri "https://github.com/$repo/releases/download/$previousTag/$name" -OutFile (Join-Path $prior $name) -TimeoutSec 300
    }
    $priorExe=Join-Path $prior 'WarePro-Setup.exe'
    $null=Assert-WareProManifestArtifact $source (Join-Path $prior 'warepro-update.json') (Join-Path $prior 'warepro-update.json.sig') $receipt.previousRelease.version $receipt.previousRelease.sha256 $receipt.previousRelease.bytes
    if((Get-FileHash -LiteralPath $priorExe).Hash.ToLowerInvariant() -cne $receipt.previousRelease.sha256 -or (Get-Item -LiteralPath $priorExe).Length -ne $receipt.previousRelease.bytes){throw 'Prior public installer differs from VM baseline.'}
    foreach($name in 'warepro-update.json','warepro-update.json.sig'){
        if((Get-FileHash -LiteralPath (Join-Path $prior $name)).Hash -cne (Get-FileHash -LiteralPath (Join-Path $run ("previous-"+$name))).Hash){throw 'Prior public signed manifest differs from the VM rehearsal evidence.'}
    }
}
$refs=@((Gh @('api',"repos/$repo/git/matching-refs/tags/$tag",'--hostname','github.com'))|ConvertFrom-Json)
if(@($refs|Where-Object ref -ceq "refs/tags/$tag").Count){throw 'Existing tag cannot be reused automatically.'}
$pub=[ordered]@{repository=$repo;sourceCommit=$head;version=$version;installerSha256=$hash;status='PreparingDraft';published=$false;manifestSigned=$false;installerAuthenticode=$receipt.artifact.authenticode}
Save-WareProReceipt $pub $publicationReceipt
try{
    $notes=Join-Path $run 'publication-notes.md'
    ($receipt.manifest.releaseNotes+[Environment]::NewLine+[Environment]::NewLine+"Source commit: $head"+[Environment]::NewLine+"Installer SHA-256: $hash") | Set-Content -LiteralPath $notes -Encoding utf8
    # Timestamp is the declared publishing time immediately before upload/publication, never minted during QA.
    $manifest=New-WareProPublicationManifest $receipt.manifest ([datetimeoffset]::UtcNow)
    $manifestFile=Join-Path $run 'warepro-update.json'
    $signatureFile=Join-Path $run 'warepro-update.json.sig'
    Write-WareProSignedManifest $source $manifest $manifestFile $signatureFile
    $null=Assert-WareProManifestArtifact $source $manifestFile $signatureFile $version $hash $size
    $manifestHash=(Get-FileHash -LiteralPath $manifestFile).Hash.ToLowerInvariant()
    $signatureHash=(Get-FileHash -LiteralPath $signatureFile).Hash.ToLowerInvariant()
    # Bind the release tag to the tested commit, not a moving branch name.
    $null=Gh @('release','create',$tag,$installer,$manifestFile,$signatureFile,'--repo',$qualifiedRepo,'--draft','--target',$head,'--title',"WarePro $version",'--notes-file',$notes)
    $pub.status='DraftUploaded';$pub.manifestSha256=$manifestHash;$pub.manifestSignatureSha256=$signatureHash;$pub.manifestSigned=$true;Save-WareProReceipt $pub $publicationReceipt
    function Assert-Assets($Release,[bool]$Draft){
        if($Release.isDraft -ne $Draft -or $Release.isPrerelease -or $Release.tagName -cne $tag -or @($Release.assets).Count -ne 3){throw 'Unexpected release metadata or asset count.'}
        foreach($name in 'WarePro-Setup.exe','warepro-update.json','warepro-update.json.sig'){
            $matches=@($Release.assets|Where-Object name -ceq $name)
            if($matches.Count -ne 1 -or !$matches[0].id){throw "Missing or duplicate release asset: $name"}
            $local=Join-Path $run $name
            if($matches[0].size -ne (Get-Item -LiteralPath $local).Length){throw "Wrong release asset size: $name"}
        }
    }
    function Assert-Downloaded($Directory){
        $exe=Join-Path $Directory 'WarePro-Setup.exe'
        $json=Join-Path $Directory 'warepro-update.json'
        $signature=Join-Path $Directory 'warepro-update.json.sig'
        if((Get-FileHash -LiteralPath $exe).Hash.ToLowerInvariant() -cne $hash -or (Get-Item -LiteralPath $exe).Length -ne $size -or
           (Get-FileHash -LiteralPath $json).Hash.ToLowerInvariant() -cne $manifestHash -or
           (Get-FileHash -LiteralPath $signature).Hash.ToLowerInvariant() -cne $signatureHash){throw 'Downloaded installer, manifest or detached signature bytes differ from locally signed assets.'}
        $null=Assert-WareProManifestArtifact $source $json $signature $version $hash $size
    }
    # Before visibility changes, verify exact tag commit and all three downloaded draft assets.
    $draft=(Gh @('release','view',$tag,'--repo',$qualifiedRepo,'--json','tagName,isDraft,isPrerelease,assets,url,targetCommitish'))|ConvertFrom-Json
    Assert-Assets $draft $true
    $draftAssetIds=@($draft.assets|Sort-Object name|ForEach-Object { "$($_.name):$($_.id)" })
    if($draft.targetCommitish -cne $head){throw 'Draft release target is not the exact tested commit.'}
    $draftRefs=@((Gh @('api',"repos/$repo/git/matching-refs/tags/$tag",'--hostname','github.com'))|ConvertFrom-Json)|Where-Object ref -ceq "refs/tags/$tag"
    if(@($draftRefs).Count){
        $tagCommit=(Gh @('api',"repos/$repo/commits/$tag",'--hostname','github.com','--jq','.sha')).Trim()
        if($tagCommit -cne $head){throw 'Draft tag does not dereference the tested commit.'}
    }
    $download=Join-Path $run 'verified-draft-download'
    [IO.Directory]::CreateDirectory($download)|Out-Null
    $null=Gh @('release','download',$tag,'--repo',$qualifiedRepo,'--dir',$download,'--pattern','WarePro-Setup.exe','--pattern','warepro-update.json','--pattern','warepro-update.json.sig')
    Assert-Downloaded $download
    $pub.status='DraftAssetsVerified';Save-WareProReceipt $pub $publicationReceipt
    # A GitHub draft may not create its ref yet. Refuse a conflicting tag or retargeted draft.
    $currentDraft=(Gh @('release','view',$tag,'--repo',$qualifiedRepo,'--json','tagName,isDraft,isPrerelease,assets,url,targetCommitish'))|ConvertFrom-Json
    Assert-Assets $currentDraft $true
    if((@($currentDraft.assets|Sort-Object name|ForEach-Object { "$($_.name):$($_.id)" }) -join "|") -cne ($draftAssetIds -join "|")){throw "Draft asset identity changed after verification."}
    if($currentDraft.targetCommitish -cne $head){throw 'Draft target was changed after verification.'}
    $refsNow=@((Gh @('api',"repos/$repo/git/matching-refs/tags/$tag",'--hostname','github.com'))|ConvertFrom-Json)|Where-Object ref -ceq "refs/tags/$tag"
    if(@($refsNow).Count -and (Gh @('api',"repos/$repo/commits/$tag",'--hostname','github.com','--jq','.sha')).Trim() -cne $head){throw 'Tag changed before publication.'}
    $null=Gh @('release','edit',$tag,'--repo',$qualifiedRepo,'--target',$head,'--draft=false','--latest')
    $pub.status='PublicChangeRequested';Save-WareProReceipt $pub $publicationReceipt
    $live=(Gh @('release','view',$tag,'--repo',$qualifiedRepo,'--json','tagName,isDraft,isPrerelease,assets,url,targetCommitish'))|ConvertFrom-Json
    Assert-Assets $live $false
    if((Gh @('api',"repos/$repo/commits/$tag",'--hostname','github.com','--jq','.sha')).Trim() -cne $head){throw 'Public release tag does not resolve to tested commit.'}
    $latest=(Gh @('release','view','--repo',$qualifiedRepo,'--json','tagName,isDraft,isPrerelease'))|ConvertFrom-Json
    if($latest.tagName -cne $tag -or $latest.isDraft -or $latest.isPrerelease){throw 'Release is not the confirmed stable latest update feed.'}
    # Verify the public asset endpoints anonymously, without CLI credentials or access token.
    $public=Join-Path $run 'verified-public-download'
    [IO.Directory]::CreateDirectory($public)|Out-Null
    foreach($name in 'WarePro-Setup.exe','warepro-update.json','warepro-update.json.sig'){
        Invoke-WebRequest -Uri "https://github.com/$repo/releases/download/$tag/$name" -OutFile (Join-Path $public $name) -TimeoutSec 300
    }
    Assert-Downloaded $public
    $pub.status='PublishedVerified';$pub.published=$true;$pub.url=$live.url;Save-WareProReceipt $pub $publicationReceipt
    Write-Output "Published and verified: $($pub.url)"
}catch{
    # Never delete or overwrite a release on failure. A draft/partial public transition may exist.
    $pub.error='Publication may be incomplete; review the GitHub draft/release before retrying.'
    Save-WareProReceipt $pub $publicationReceipt
    throw
}
