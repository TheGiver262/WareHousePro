#Requires -Version 7
# Pure local wrapper regression: no publishing, account, token or repo API call.
$ErrorActionPreference='Stop'
Set-StrictMode -Version Latest
$tokens=$null;$errors=$null
$ast=[Management.Automation.Language.Parser]::ParseFile((Join-Path $PSScriptRoot 'Publish-WareProRelease.ps1'),[ref]$tokens,[ref]$errors)
if($errors.Count){throw 'Publisher script has parser errors.'}
$resolve=@($ast.FindAll({param($node) $node -is [Management.Automation.Language.AssignmentStatementAst] -and $node.Left.Extent.Text -ceq '$nativeGh'},$true))
$wrapper=@($ast.FindAll({param($node) $node -is [Management.Automation.Language.FunctionDefinitionAst] -and $node.Name -ceq 'Gh'},$true))
if($resolve.Count -ne 1 -or $wrapper.Count -ne 1){throw 'Missing exact native CLI resolution or wrapper.'}
if($resolve[0].Extent.Text -cne '$nativeGh=(Get-Command gh.exe -CommandType Application -ErrorAction Stop).Source'){throw 'Native CLI resolution must not resolve a function or alias.'}
$commands=@($wrapper[0].Body.FindAll({param($node) $node -is [Management.Automation.Language.CommandAst]},$true))
$nativeCall=@($commands|Where-Object {$_.InvocationOperator -eq 'Ampersand' -and $_.CommandElements[0].Extent.Text -ceq '$nativeGh'})
if($nativeCall.Count -ne 1 -or $nativeCall[0].Extent.Text -cne '& $nativeGh @Arguments 2>$null'){throw 'The wrapper must invoke the resolved native executable.'}
# Execute only the two verified AST fragments, never the whole publisher. All
# calls below are local CLI parsing/version commands, not requests to GitHub.
& {
    $PSNativeCommandUseErrorActionPreference=$false
    function gh.exe { throw 'Shadow function was invoked instead of native gh.exe.' }
    . ([scriptblock]::Create($resolve[0].Extent.Text))
    . ([scriptblock]::Create($wrapper[0].Extent.Text))
    $resolved=Get-Command gh.exe -CommandType Application -ErrorAction Stop
    if($nativeGh -cne $resolved.Source -or ![IO.Path]::IsPathRooted($nativeGh)){throw 'Resolved CLI path does not identify an application.'}
    $output=Gh @('--version')
    if($output -notmatch '(?m)^gh version\s+\d+\.\d+'){throw 'Actual local CLI version command failed.'}
    $rejected=$false
    try { Gh @('--warepro-test-invalid-local-flag','--version') | Out-Null } catch { $rejected=$_.Exception.Message -like 'GitHub CLI failed*' }
    if(!$rejected){throw 'Wrapper did not fail closed on a native CLI nonzero exit.'}
}
Write-Output 'Native GitHub CLI wrapper passed local version, shadowing and nonzero-exit regression.'
