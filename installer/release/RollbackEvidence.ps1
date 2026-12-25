# Host-only validation. Guest JSON isn't used as a source of truth for the G4 input.
function Assert-WareProStrictEvidenceJson([string]$File){
 $doc=[Text.Json.JsonDocument]::Parse([IO.File]::ReadAllText($File))
 try{
    function VisitJson([Text.Json.JsonElement]$e){
        if($e.ValueKind -eq [Text.Json.JsonValueKind]::Object){
            $keys=[Collections.Generic.HashSet[string]]::new([StringComparer]::OrdinalIgnoreCase)
            foreach($p in $e.EnumerateObject()){if(!$keys.Add($p.Name)){throw 'Duplicate evidence property.'};VisitJson $p.Value}
        }elseif($e.ValueKind -eq [Text.Json.JsonValueKind]::Array){foreach($v in $e.EnumerateArray()){VisitJson $v}}
    }
    VisitJson $doc.RootElement
 }finally{$doc.Dispose()}
}
function Assert-WareProReleaseDbState($State,[string]$Version,[int]$Schema){
 if(($State.schema -isnot [int] -and $State.schema -isnot [long]) -or $State.schema -ne $Schema -or ($State.journalSchema -isnot [int] -and $State.journalSchema -isnot [long]) -or $State.journalSchema -ne $Schema -or $State.appliedBy -cne $Version -or $State.minimumClient -cne $Version -or $State.preparedBy -cne $Version -or $State.journal -cne 'Finalized' -or $State.dbStatus -cne 'ONLINE' -or $State.accessMode -cne 'MULTI_USER' -or $State.updateability -cne 'READ_WRITE'){throw 'DB schema, finalization and writable state not proven for this app version.'}
 foreach($stamp in 'schemaStamp','preparedStamp','completedStamp'){
    $value=$State.$stamp;$parsed=[datetime]::MinValue
    if($value -isnot [datetime] -and ($value -isnot [string] -or ![datetime]::TryParse($value,[Globalization.CultureInfo]::InvariantCulture,[Globalization.DateTimeStyles]::RoundtripKind,[ref]$parsed))){throw 'Missing DB receipt timestamp.'}
 }
}
function Assert-WareProPreservedDbState($Old,$New){
 foreach($key in 'schema','minimumClient','appliedBy','schemaStamp','journal','journalSchema','preparedBy','preparedStamp','completedStamp','dbStatus','accessMode','updateability'){
    if($Old.$key -cne $New.$key){throw "Historical database release receipt changed: $key"}
 }
}
function Assert-WareProArpConfigState($r,[string]$Version,[bool]$IsUninstall){
 if($r.arp.present -isnot [bool] -or $r.arp.present -eq $IsUninstall){throw 'Incorrect Apps & Features/ARP registration.'}
 if(!$IsUninstall -and ($r.arp.version -cne $Version -or $r.arp.uninstallTargetVerified -isnot [bool] -or !$r.arp.uninstallTargetVerified -or $r.arp.valuesSha256 -cnotmatch '^[a-f0-9]{64}$')){throw 'Incorrect registered version or uninstall command.'}
 foreach($key in 'fileSha256','aclSha256'){if($r.config.$key -isnot [string] -or $r.config.$key -cnotmatch '^[a-f0-9]{64}$'){throw 'Configuration and ACL must be fingerprinted.'}}
}
function Assert-WareProOrderedPhasePositions($Positions,[int]$Count){
 if($Positions -isnot [array] -or $Positions.Count -ne $Count){throw 'Incomplete transaction lifecycle evidence.'}
 $last=-1;foreach($position in $Positions){if(($position -isnot [int] -and $position -isnot [long]) -or $position -le $last){throw 'Unordered transaction lifecycle evidence.'};$last=$position}
}
function Get-WareProG4PayloadEvidence([string]$Directory,[string]$Version) {
 $file=Join-Path $Directory 'warepro-payload.json';Assert-WareProPlainPath $file
 Assert-WareProStrictEvidenceJson $file
 $m=Get-Content -LiteralPath $file -Raw|ConvertFrom-Json
 if((@($m.PSObject.Properties.Name|Sort-Object) -join ',') -cne 'appVersion,files,schemaVersion' -or ($m.schemaVersion -isnot [int] -and $m.schemaVersion -isnot [long]) -or $m.schemaVersion -ne 1 -or $m.appVersion -cne $Version){throw 'Invalid expected G4 payload metadata.'}
 $tree=ConvertFrom-WareProTreeEvidence $m.files
 foreach($p in 'WarePro.exe','WarePro.Core.dll','Setup/WarePro.SetupHelper.exe'){if(!$tree.ContainsKey($p)){throw "G4 missing product input: $p"}}
 return [pscustomobject]@{sha256=(Get-FileHash -LiteralPath $file).Hash.ToLowerInvariant();files=$tree.Count;tree=$tree;version=$Version}
}
function Assert-WareProUpgradedTree($Receipt,$Historical,$Rollback,$G4,[string]$RunId,[bool]$PinnedBootstrap) {
 $actual=ConvertFrom-WareProTreeEvidence $Receipt.treeAfterUpgrade
 foreach($p in $G4.tree.Keys){
    if(!$actual.ContainsKey($p) -or $actual[$p].bytes -ne $G4.tree[$p].bytes -or $actual[$p].sha256 -cne $G4.tree[$p].sha256){throw "Installed upgrade tree differs from G4 input: $p"}
 }
 if(!$actual.ContainsKey('warepro-payload.json') -or $actual['warepro-payload.json'].sha256 -cne $G4.sha256){throw 'Installed ownership manifest is not the compiler input.'}
 $old=$Rollback.tree;$approved=[Collections.Generic.HashSet[string]]::new([StringComparer]::OrdinalIgnoreCase)
 if($Historical.installedVersion.Split('+')[0] -ceq '1.2.0'){
   $legacy=Get-Content -LiteralPath (Join-Path $PSScriptRoot '../../WarePro.SetupHelper/Resources/legacy-1.2.0-payload.json') -Raw|ConvertFrom-Json
   if($legacy.appVersion -cne '1.2.0' -or $legacy.schemaVersion -ne 1 -or $legacy.appSha256 -cne '951b1a842e536fd3e3837d56012c3d5d4746276c03712a8bf435bb350f325dd0'){throw 'Unsupported legacy ownership table.'}
   if($PinnedBootstrap -and $old['WarePro.exe'].sha256 -cne $legacy.appSha256){throw 'Bootstrap requires the original v1.2 installer PE.'}
   if($old['WarePro.exe'].sha256 -ceq $legacy.appSha256){
      $owned=ConvertFrom-WareProTreeEvidence $legacy.files
      if($owned.Count -ne 732){throw 'Unexpected legacy ownership table size.'}
      foreach($p in $owned.Keys){
         if($G4.tree.ContainsKey($p)){continue}
         if($old.ContainsKey($p) -and $old[$p].bytes -eq $owned[$p].bytes -and $old[$p].sha256 -ceq $owned[$p].sha256){[void]$approved.Add($p)}
         elseif($PinnedBootstrap){throw "Clean historical bootstrap is missing or has a modified expected legacy payload: $p"}
      }
      if($PinnedBootstrap -and ($approved.Count -lt 1 -or ($G4.version -ceq '1.3.0' -and $approved.Count -ne 81))){throw 'Incomplete pristine obsolete-file exercise for expected 1.2 to candidate cutover.'}
   }
 }else{
   $prior=ConvertFrom-WareProTreeEvidence $Historical.priorOwnedFiles
   foreach($p in $prior.Keys){if(!$old.ContainsKey($p) -or $old[$p].sha256 -cne $prior[$p].sha256 -or $old[$p].bytes -ne $prior[$p].bytes){throw 'Historical ownership receipt/table mismatch.'};if(!$G4.tree.ContainsKey($p)){[void]$approved.Add($p)}}
 }
 foreach($p in $approved){if($actual.ContainsKey($p)){throw "Obsolete owned file remains after upgrade: $p"}}
 # Legacy files without trusted ownership are not ours to remove. Installer-owned mutable metadata is the only exception.
 foreach($p in $old.Keys){
    if($G4.tree.ContainsKey($p) -or $approved.Contains($p) -or $p -ceq 'warepro-payload.json' -or $p -cmatch '^unins000\.(exe|dat|msg)$'){continue}
    if(!$actual.ContainsKey($p) -or $actual[$p].bytes -ne $old[$p].bytes -or $actual[$p].sha256 -cne $old[$p].sha256){throw "Upgrade changed a file without ownership: $p"}
 }
 foreach($p in $actual.Keys){
    if(!$old.ContainsKey($p) -and !$G4.tree.ContainsKey($p) -and $p -cne 'warepro-payload.json' -and $p -cnotmatch '^unins000\.(exe|dat|msg)$'){throw "Unexpected new file after upgrade: $p"}
 }
 foreach($p in 'unins000.exe','unins000.dat',"warepro-qa-unmanaged-$RunId.txt"){if(!$actual.ContainsKey($p) -or $actual[$p].bytes -lt 1){throw 'Uninstaller or unmanaged sentinel absent after upgrade.'}}
}
function Assert-WareProG4PayloadBinding($Artifact,[string]$Run,[string]$Version) {
 $m=Get-WareProG4PayloadEvidence $Run $Version
 if($Artifact.payloadManifestSha256 -cne $m.sha256 -or ($Artifact.payloadFileCount -isnot [int] -and $Artifact.payloadFileCount -isnot [long]) -or $Artifact.payloadFileCount -ne $m.files){throw 'Stored G4 input manifest does not match compile receipt.'}
}
function Assert-WareProHistoricalCompilerApp($Manifest,[string]$CompilerLog) {
 # The exact compiler log is already hash-bound to the historical build receipt. No paths from it are opened.
 $paths=[Collections.Generic.List[string]]::new()
 foreach($line in [IO.File]::ReadLines($CompilerLog)){
   if($line -match '^\s*Compressing:\s+(.+?)(?:\s{3,}\(.+\))?\s*$'){$paths.Add($Matches[1].Replace('/','\'))}
 }
 $roots=@($paths|Where-Object {$_ -imatch '\\app\\WarePro\.exe$'})
 if($roots.Count -ne 1){throw 'Expected one unambiguous historical compiler app root.'}
 $prefix=$roots[0].Substring(0,$roots[0].Length-'WarePro.exe'.Length)
 $compilerPaths=[Collections.Generic.HashSet[string]]::new([StringComparer]::OrdinalIgnoreCase)
 foreach($file in $paths){
   if(!$file.StartsWith($prefix,[StringComparison]::OrdinalIgnoreCase)){continue}
   $rel=$file.Substring($prefix.Length).Replace('\','/');Assert-WareProTreeRelativePath $rel
   if(!$compilerPaths.Add($rel)){throw 'Duplicate historical compiler app input.'}
 }
 $rows=$Manifest.app.files
 if($rows -isnot [array] -or ($Manifest.app.count -isnot [int] -and $Manifest.app.count -isnot [long]) -or $rows.Count -ne $Manifest.app.count -or $rows.Count -ne $compilerPaths.Count -or @($Manifest.app.missingCompilerInput).Count){throw 'Historical app manifest is incomplete or differs from original compiler log.'}
 $required=[Collections.Generic.HashSet[string]]::new([StringComparer]::Ordinal)
 foreach($p in 'WarePro.exe','WarePro.Core.dll','WarePro.dll','coreclr.dll','hostfxr.dll','hostpolicy.dll'){[void]$required.Add($p)}
 $oldProfile=Get-Content -LiteralPath (Join-Path $PSScriptRoot '../../WarePro.SetupHelper/Resources/legacy-1.2.0-payload.json') -Raw|ConvertFrom-Json
 $original=ConvertFrom-WareProTreeEvidence $oldProfile.files
 $expectedApps=@($original.Keys|Where-Object {!$_.StartsWith('Setup/',[StringComparison]::Ordinal)})
 if($expectedApps.Count -ne 520 -or $rows.Count -ne $expectedApps.Count){throw 'Pristine historical app inventory does not contain all 520 original compiler inputs.'}
 $sum=[long]0
 foreach($row in $rows){
   $p=$row.file.Replace('\','/');Assert-WareProTreeRelativePath $p
   if(!$compilerPaths.Remove($p) -or $row.compilerLogInput -isnot [bool] -or !$row.compilerLogInput -or $row.sha256 -isnot [string] -or $row.sha256 -cnotmatch '^[a-f0-9]{64}$' -or ($row.bytes -isnot [int] -and $row.bytes -isnot [long]) -or $row.bytes -lt 0){throw 'Invalid historical app manifest row.'}
   if($p.StartsWith('Setup/',[StringComparison]::OrdinalIgnoreCase) -or !$original.ContainsKey($p) -or $original[$p].bytes -ne $row.bytes -or $original[$p].sha256 -cne $row.sha256){throw "Historical compiler app row differs from pinned original payload: $p"}
   if($p -ceq 'WarePro.exe' -and ($row.sha256 -cne '951b1a842e536fd3e3837d56012c3d5d4746276c03712a8bf435bb350f325dd0' -or $row.bytes -ne 156160)){throw 'Historical v1.2 bootstrap PE is not the exact approved binary.'}
   $sum+=$row.bytes;[void]$required.Remove($p)
 }
 if($compilerPaths.Count -or $required.Count -or ($Manifest.app.bytes -isnot [int] -and $Manifest.app.bytes -isnot [long]) -or $Manifest.app.bytes -ne $sum){throw 'Missing historical app/compiler/runtime coverage.'}
}
function Assert-WareProHistoricalRollback($r,$Anchor,[string]$RunId,$HistoricalManifest) {
 foreach($field in 'bootstrapAuthChallenge','historicalBootstrapLogin','credentialsNotLeaked','settingsAclPreserved','windowCreated','databaseIntegrity'){
   if($r.$field -isnot [bool] -or !$r.$field){throw "Incomplete rollback evidence: $field"}
 }
 if(($r.installedHelperConnectionExit -isnot [int] -and $r.installedHelperConnectionExit -isnot [long]) -or $r.installedHelperConnectionExit -ne 0){throw 'Historical helper did not verify real DB connection.'}
 if(($r.cutoverExit -isnot [int] -and $r.cutoverExit -isnot [long]) -or $r.cutoverExit -le 0 -or $r.cutoverExit -eq 3010){throw 'Missing real installer failure.'}
 if($r.databaseRollbackCommand -cne 'rollback-database-bound'){throw 'Configuration-bound database rollback evidence is missing.'};Assert-WareProOrderedPhasePositions $r.logSequence 4
 if($r.noPendingCutover -isnot [bool] -or !$r.noPendingCutover -or $r.arp.valuesSha256 -cne $Anchor.arp.valuesSha256 -or $r.config.fileSha256 -cne $Anchor.config.fileSha256 -or $r.config.aclSha256 -cne $Anchor.config.aclSha256){throw 'Pending recovery, ARP or configuration/ACL rollback differs from historical state.'}
 Assert-WareProPreservedDbState $Anchor.databaseRelease $r.databaseRelease
 $a=ConvertFrom-WareProTreeEvidence $r.treeBefore;$b=ConvertFrom-WareProTreeEvidence $r.treeAfter
 Assert-WareProFileTreeEqual $a $b
 if($a.Count -ne $Anchor.historicalTreeCount -or (Get-WareProTreeFingerprint $a) -cne $Anchor.historicalTreeSha256){throw 'Rollback tree differs from separately observed historical installation.'}
 $sentinel="warepro-qa-unmanaged-$RunId.txt"
 foreach($path in 'WarePro.exe','WarePro.dll','WarePro.Core.dll','coreclr.dll','hostfxr.dll','hostpolicy.dll','Setup/WarePro.SetupHelper.exe','unins000.exe','unins000.dat',$sentinel){
   if(!$a.ContainsKey($path) -or $a[$path].bytes -lt 1){throw "Missing historical installed component: $path"}
 }
 if($a['WarePro.exe'].sha256 -cne $r.historicalAppSha256 -or $a['WarePro.Core.dll'].sha256 -cne $r.historicalCoreSha256){throw 'Historical executable evidence differs from full tree.'}
 if($HistoricalManifest){
   foreach($row in $HistoricalManifest.app.files){
      $p=$row.file.Replace('\','/')
      if(!$a.ContainsKey($p) -or $a[$p].bytes -ne $row.bytes -or $a[$p].sha256 -cne $row.sha256){throw "Installed historical app payload differs from original compiler-bound file: $p"}
   }
   foreach($row in $HistoricalManifest.helper.files){
      $p='Setup/'+$row.file.Replace('\','/')
      if(!$a.ContainsKey($p) -or $a[$p].sha256 -cne $row.sha256 -or $a[$p].bytes -ne $row.bytes){throw "Legacy helper payload differs from independently verified fixture: $p"}
   }
 }
 return [pscustomobject]@{sentinelSha256=$a[$sentinel].sha256;tree=$a}
}
