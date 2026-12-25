# Shared with the isolated Windows PowerShell 5.1 guest. No traversal through links.
function Assert-WareProTreeRelativePath([string]$Relative) {
    if (!$Relative -or $Relative.Length -gt 1024 -or $Relative -cmatch '[\\:\x00-\x1f"*?<>|]' -or $Relative.StartsWith('/')) { throw 'Unsafe payload path.' }
    foreach ($name in $Relative.Split('/')) {
        if (!$name -or $name -in '.', '..' -or $name -match '[ .]$|^(?:CON|PRN|AUX|NUL|COM[1-9\u00b9\u00b2\u00b3]|LPT[1-9\u00b9\u00b2\u00b3])(?:\.|$)') { throw 'Unsafe payload name.' }
    }
}
function Assert-WareProPlainPath([string]$Path) {
    $item=Get-Item -LiteralPath $Path -Force -ErrorAction Stop
    while ($null -ne $item) {
        if ($item.Attributes -band [IO.FileAttributes]::ReparsePoint) { throw 'Reparse point in payload/evidence path.' }
        if ($item -is [IO.FileInfo]) { $item=$item.Directory } else { $item=$item.Parent }
    }
}
function Get-WareProFileTree([string]$Root) {
    Assert-WareProPlainPath $Root
    $rootInfo=Get-Item -LiteralPath $Root -Force -ErrorAction Stop
    if (!$rootInfo.PSIsContainer){throw 'Expected payload directory.'}
    $prefix=$rootInfo.FullName.TrimEnd('\')+'\'
    $dirs=[Collections.Generic.Stack[string]]::new();$dirs.Push($rootInfo.FullName)
    $seen=[Collections.Generic.HashSet[string]]::new([StringComparer]::OrdinalIgnoreCase)
    $rows=[Collections.Generic.SortedDictionary[string,object]]::new([StringComparer]::Ordinal)
    while($dirs.Count){
        $dir=$dirs.Pop()
        foreach($f in (Get-ChildItem -LiteralPath $dir -Force -ErrorAction Stop)){
            if($f.Attributes -band [IO.FileAttributes]::ReparsePoint){throw 'Linked payload entry prohibited.'}
            $relative=$f.FullName.Substring($prefix.Length).Replace('\','/')
            Assert-WareProTreeRelativePath $relative
            if(!$seen.Add($relative)){throw 'Case-insensitive duplicate payload path.'}
            if($f.PSIsContainer){$dirs.Push($f.FullName);continue}
            $rows.Add($relative,[ordered]@{path=$relative;bytes=[long]$f.Length;sha256=(Get-FileHash -LiteralPath $f.FullName -Algorithm SHA256 -ErrorAction Stop).Hash.ToLowerInvariant()})
        }
    }
    return ,$rows
}
function Get-WareProTreeFingerprint($Tree) {
    $buffer=[IO.MemoryStream]::new()
    $writer=[IO.BinaryWriter]::new($buffer,[Text.UTF8Encoding]::new($false),$true)
    try{
        foreach($p in $Tree.Keys){
            $entry=$Tree[$p]
            $writer.Write([string]$p);$writer.Write([long]$entry.bytes);$writer.Write([string]$entry.sha256)
        }
        $writer.Flush();$buffer.Position=0;$hash=[Security.Cryptography.SHA256]::Create()
        try{return [BitConverter]::ToString($hash.ComputeHash($buffer)).Replace('-','').ToLowerInvariant()}finally{$hash.Dispose()}
    }finally{$writer.Dispose();$buffer.Dispose()}
}
function ConvertFrom-WareProTreeEvidence($Entries) {
    if($Entries -isnot [array] -or $Entries.Count -lt 1 -or $Entries.Count -gt 20000){throw 'Invalid file-tree evidence count.'}
    $map=[Collections.Generic.SortedDictionary[string,object]]::new([StringComparer]::Ordinal)
    $seen=[Collections.Generic.HashSet[string]]::new([StringComparer]::OrdinalIgnoreCase)
    $prev=''
    foreach($e in $Entries){
        if($null -eq $e -or (@($e.PSObject.Properties.Name|Sort-Object) -join ',') -cne 'bytes,path,sha256' -or
            $e.path -isnot [string] -or $e.sha256 -isnot [string] -or $e.sha256 -cnotmatch '^[a-f0-9]{64}$' -or
            (($e.bytes -isnot [int]) -and ($e.bytes -isnot [long])) -or $e.bytes -lt 0){throw 'Invalid file-tree evidence row.'}
        Assert-WareProTreeRelativePath $e.path
        if([string]::CompareOrdinal($prev,$e.path) -ge 0 -or !$seen.Add($e.path)){throw 'File-tree order or case-collision violation.'}
        $map.Add($e.path,$e);$prev=$e.path
    }
    return ,$map
}
function Assert-WareProFileTreeEqual($Before,$After) {
    if($Before.Count -ne $After.Count){throw 'Installed file count changed during rollback.'}
    foreach($p in $Before.Keys){
        if(!$After.ContainsKey($p) -or $Before[$p].sha256 -cne $After[$p].sha256 -or $Before[$p].bytes -ne $After[$p].bytes){throw "Installed file missing or changed during rollback: $p"}
    }
}
