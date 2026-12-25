#Requires -Version 7.2
# Offline synthetic publication tests. No production files, credentials, install or VM.
$ErrorActionPreference='Stop'
Set-StrictMode -Version Latest
. "$PSScriptRoot/WareProPayloadTree.ps1"
$fixture=Join-Path ([IO.Path]::GetTempPath()) ('warepro-payload-test-'+[guid]::NewGuid().ToString('N'))
$root=[IO.Directory]::CreateDirectory($fixture).FullName
$app=[IO.Directory]::CreateDirectory((Join-Path $root 'app')).FullName
$helper=[IO.Directory]::CreateDirectory((Join-Path $root 'helper')).FullName
function Make([string]$dir,[string]$name){
 foreach($f in "$name.dll","$name.exe","$name.runtimeconfig.json",'approved.dll','WarePro.Core.dll','hostfxr.dll','hostpolicy.dll','coreclr.dll'){
  [IO.File]::WriteAllText((Join-Path $dir $f),'Synthetic nonexecutable test file.')
 }
 if($name -ceq 'WarePro'){$folder=[IO.Directory]::CreateDirectory((Join-Path $dir 'Database'));[IO.File]::WriteAllText((Join-Path $folder.FullName 'warepro_database_seed.xlsx'),'synthetic')}
 $lib=@{};$lib["$name/1.3.0"]=@{runtime=@{"$name.dll"=@{};'approved.dll'=@{};'WarePro.Core.dll'=@{}};native=@{'hostfxr.dll'=@{};'hostpolicy.dll'=@{};'coreclr.dll'=@{}}}
 @{runtimeTarget=@{name='test-runtime'};targets=@{'test-runtime'=$lib}}|ConvertTo-Json -Depth 9|Set-Content -LiteralPath (Join-Path $dir "$name.deps.json")
}
function Build([string]$out){& "$PSScriptRoot/New-WareProPayloadManifest.ps1" -AppDirectory $app -HelperDirectory $helper -AppVersion 1.3.0 -OutputFile $out}
function Reject([scriptblock]$action,[string]$why){
 $rejected=$false;try{& $action|Out-Null}catch{$rejected=$true}
 if(!$rejected){throw "Expected manifest rejection: $why"};Write-Output "Payload gate rejected $why"
}
try{
 Make $app 'WarePro';Make $helper 'WarePro.SetupHelper'
 $ast=Get-WareProFileTree $app;$null=Assert-WareProFileTreeEqual $ast $ast
 $m1=Build (Join-Path $root 'one.json');$m2=Build (Join-Path $root 'two.json')
 if($m1.sha256 -cne $m2.sha256 -or $m1.files -ne 19){throw 'Manifest not deterministic or incomplete.'}
 $raw=[IO.File]::ReadAllBytes((Join-Path $root 'one.json'));if($raw[0] -ne 123){throw 'Manifest should be UTF-8 JSON without BOM.'}
 $decoded=[Text.Encoding]::UTF8.GetString($raw)|ConvertFrom-Json
 $map=ConvertFrom-WareProTreeEvidence $decoded.files
 foreach($required in 'approved.dll','Setup/approved.dll','WarePro.exe','Setup/WarePro.SetupHelper.exe'){if(!$map.ContainsKey($required)){throw 'Incorrect install destination.'}}
 [IO.File]::AppendAllText((Join-Path $app 'approved.dll'),'Changed');$m3=Build (Join-Path $root 'three.json');if($m3.sha256 -ceq $m1.sha256){throw 'Manifest did not bind content.'}
 foreach($bad in '../escape','NUL.dat','folder/trailing.','c:/drive','folder\other','stream:other','a//b','foo?','con','lpt1.xls'){
    Reject {Assert-WareProTreeRelativePath $bad} "unsafe path $bad"
 }
 Reject {Build (Join-Path $root 'one.json')} 'overwriting manifest'
 Reject {Build (Join-Path $app 'manifest.json')} 'self-inclusion'
 foreach($bad in 'WareProQaProbe.dll','settings.local.json','id_rsa','export.pfx','unins000.exe','other-unlisted-module.dll'){
  $f=Join-Path $helper $bad;[IO.File]::WriteAllText($f,'synthetic')
  try{Reject {Build (Join-Path $root 'bad.json')} "unexpected/QA file $bad"}finally{[IO.File]::Delete($f)}
 }
 foreach($p in (Join-Path $app 'Database/warepro_database_seed.xlsx'),(Join-Path $helper 'hostfxr.dll'),(Join-Path $app 'WarePro.Core.dll')){
    $saved=[IO.File]::ReadAllBytes($p);[IO.File]::Delete($p);try{Reject {Build (Join-Path $root 'bad.json')} 'missing required released product file'}finally{[IO.File]::WriteAllBytes($p,$saved)}
 }
 $collision=[IO.Directory]::CreateDirectory((Join-Path $app 'Setup')).FullName
 [IO.File]::WriteAllText((Join-Path $collision 'WarePro.SetupHelper.exe'),'test');Reject {Build (Join-Path $root 'bad.json')} 'reserved directory/destination collision'
 [IO.File]::Delete((Join-Path $collision 'WarePro.SetupHelper.exe'));[IO.Directory]::Delete($collision)
 $outside=[IO.Directory]::CreateDirectory((Join-Path $root 'outside')).FullName
 $junction=Join-Path $app 'junction'
 [void](New-Item -Path $junction -ItemType Junction -Target $outside)
 try{Reject {Build (Join-Path $root 'bad.json')} 'linked directory'}finally{[IO.Directory]::Delete($junction)}
 Write-Output 'Payload manifest deterministic content ownership, unrelated input and path guards passed.'
}finally{
 $expectedPrefix=([IO.Path]::GetTempPath().TrimEnd('\')+'\warepro-payload-test-')
 if(!$root.StartsWith($expectedPrefix,[StringComparison]::OrdinalIgnoreCase) -or [IO.Path]::GetFileName($root) -cnotmatch '^warepro-payload-test-[0-9a-f]{32}$'){throw 'Refuse cleanup outside owned fixture root.'}
 if(Test-Path -LiteralPath $root){Remove-Item -LiteralPath $root -Recurse -Force}
}
