#Requires -Version 7.2
[CmdletBinding()]
param([Parameter(Mandatory)][string]$AppDirectory,[Parameter(Mandatory)][string]$HelperDirectory,
      [Parameter(Mandatory)][ValidatePattern('^(0|[1-9]\d*)\.(0|[1-9]\d*)\.(0|[1-9]\d*)$')][string]$AppVersion,
      [Parameter(Mandatory)][string]$OutputFile)
$ErrorActionPreference='Stop'
Set-StrictMode -Version Latest
. "$PSScriptRoot/WareProPayloadTree.ps1"
$out=[IO.Path]::GetFullPath($OutputFile)
Assert-WareProPlainPath (Split-Path -Parent $out)
if(Test-Path -LiteralPath $out){throw 'Refusing to replace an existing manifest.'}
$roots=@(($AppDirectory,$HelperDirectory)|ForEach-Object {(Get-Item -LiteralPath $_).FullName.TrimEnd('\')+'\'})
if($roots[0].StartsWith($roots[1],[StringComparison]::OrdinalIgnoreCase) -or $roots[1].StartsWith($roots[0],[StringComparison]::OrdinalIgnoreCase)){throw 'Publication roots overlap.'}
$all=[Collections.Generic.SortedDictionary[string,object]]::new([StringComparer]::Ordinal)
$unique=[Collections.Generic.HashSet[string]]::new([StringComparer]::OrdinalIgnoreCase)
for($index=0;$index -lt 2;$index++){
    $root=$roots[$index];$name=@('WarePro','WarePro.SetupHelper')[$index]
    if($out.StartsWith($root,[StringComparison]::OrdinalIgnoreCase)){throw 'Manifest must be outside payload roots.'}
    $tree=Get-WareProFileTree $root
    $mustHave=@("$name.dll","$name.exe","$name.deps.json","$name.runtimeconfig.json",'WarePro.Core.dll','hostfxr.dll','hostpolicy.dll','coreclr.dll')
    if(!$index){$mustHave+='Database/warepro_database_seed.xlsx'}
    foreach($required in $mustHave) { if(!$tree.ContainsKey($required)){throw "Missing managed publication file: $required"} }
    # An arbitrary DLL or JSON dropped into a publish directory must never become an installer input.
    $deps=Get-Content -LiteralPath (Join-Path $root "$name.deps.json") -Raw|ConvertFrom-Json -AsHashtable
    $libraries=$deps.targets[$deps.runtimeTarget.name];if(!$libraries -or !$libraries.Contains("$name/$AppVersion")){throw "Unexpected .deps.json entry point: $name"}
    $allowed=[Collections.Generic.HashSet[string]]::new([StringComparer]::Ordinal)
    foreach($p in "$name.exe","$name.deps.json","$name.runtimeconfig.json"){[void]$allowed.Add($p)}
    if(!$index){[void]$allowed.Add('Database/warepro_database_seed.xlsx')}
    foreach($lib in $libraries.Values){
        foreach($g in 'runtime','native','resources'){
            if(!$lib.Contains($g)){continue}
            foreach($key in $lib[$g].Keys){
                $p=$key.Replace('\','/');$leaf=($p -split '/')[-1];$v=$lib[$g][$key]
                if($leaf -cnotmatch '\.dll$' -and $leaf -cne 'createdump.exe'){continue}
                if($v.Contains('locale')){$p=($v['locale']+'/'+$leaf)}
                elseif($leaf -like '*.resources.dll' -and $p -match '([^/]+)/[^/]+$'){$p=($Matches[1]+'/'+$leaf)}
                else{$p=$leaf}
                [void]$allowed.Add($p)
            }
        }
    }
    foreach($pair in $tree.GetEnumerator()){
        $p=$pair.Key
        if($p -imatch '(^|/)(?:Setup(?:/|$)|unins\d+\.(?:exe|dat|msg)$|warepro-payload\.json$)|(?:^|[./_-])(?:qa|testhost|tests?|smoke|authprobe)(?:[./_-]|$)|^WareProQa'){throw "Reserved or test-only publish entry: $p"}
        if(!$allowed.Contains($p)){
            # WPF runtime pack omits these satellite rows from .deps. Limit to real neutral WPF runtime assemblies and cultures.
            if($p -cnotmatch '^([a-z]{2,3}(?:-[A-Za-z]{2,4})?)/([A-Za-z0-9.]+)\.resources\.dll$'){throw "File absent from approved publish inputs: $p"}
            $culture=$Matches[1];$parent=$Matches[2]+'.dll'
            $wpf='runtimepack.Microsoft.WindowsDesktop.App.Runtime.win-x64/'
            $isWpf=$false
            foreach($pkg in $libraries.Keys){if($pkg.StartsWith($wpf,[StringComparison]::Ordinal) -and $libraries[$pkg].runtime.Contains($parent)){$isWpf=$true}}
            if(!$isWpf -or [Globalization.CultureInfo]::GetCultureInfo($culture).Name -cne $culture){throw "Unrecognized satellite assembly: $p"}
        }
        $path=if($index){'Setup/'+$p}else{$p}
        if(!$unique.Add($path)){throw "Payload destination collision: $path"}
        $all.Add($path,[ordered]@{path=$path;bytes=$pair.Value.bytes;sha256=$pair.Value.sha256})
    }
}
$json=[ordered]@{schemaVersion=1;appVersion=$AppVersion;files=@($all.Values)}|ConvertTo-Json -Depth 6 -Compress
$bytes=[Text.UTF8Encoding]::new($false).GetBytes($json)
$stream=[IO.File]::Open($out,[IO.FileMode]::CreateNew,[IO.FileAccess]::Write,[IO.FileShare]::None)
try{$stream.Write($bytes,0,$bytes.Length)}finally{$stream.Dispose()}
[pscustomobject]@{file=[IO.Path]::GetFileName($out);files=$all.Count;sha256=(Get-FileHash -LiteralPath $out).Hash.ToLowerInvariant()}
