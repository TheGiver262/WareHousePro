[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$OutputDirectory,
    [Parameter(Mandatory)][ValidatePattern('^[a-f0-9]{40}$')][string]$Commit,
    [Parameter(Mandatory)][ValidatePattern('^[0-9]+\.[0-9]+\.[0-9]+(?:[-.][A-Za-z0-9.-]+)?$')][string]$Version
)
$ErrorActionPreference = 'Stop'
if (!$IsWindows) { throw 'WarePro WPF smoke requires Windows.' }
if ([string]::IsNullOrWhiteSpace($env:WAREPRO_SQLSERVER_TEST_CONNECTION_STRING)) { throw 'Set the disposable SQL Server master connection before running WPF smoke.' }
$source = Split-Path -Parent (Split-Path -Parent $PSScriptRoot)
$out = [IO.Path]::GetFullPath($OutputDirectory)
if (!(Test-Path -LiteralPath $out -PathType Container)) { throw 'WPF evidence directory must already exist.' }
$receipt = Join-Path $out 'wpf-smoke.json'
if (Test-Path -LiteralPath $receipt) { throw 'Refusing stale wpf-smoke.json; use a new run directory.' }
$head = (& git -C $source rev-parse HEAD).Trim()
if ($LASTEXITCODE -ne 0 -or $head -cne $Commit) { throw 'WPF smoke commit does not match checkout HEAD.' }
$envNames = @('WAREPRO_WPF_SMOKE_OUTPUT','WAREPRO_WPF_SMOKE_COMMIT','WAREPRO_WPF_SMOKE_VERSION')
$previous = @{}
foreach ($name in $envNames) { $previous[$name]=[Environment]::GetEnvironmentVariable($name,'Process') }
try {
    $env:WAREPRO_WPF_SMOKE_OUTPUT=$out
    $env:WAREPRO_WPF_SMOKE_COMMIT=$Commit
    $env:WAREPRO_WPF_SMOKE_VERSION=$Version
    $project = Join-Path $source 'WarePro.Desktop.Tests/WarePro.Desktop.Tests.csproj'
    & dotnet test $project -c Release --no-restore --no-build --nologo --filter 'FullyQualifiedName~ReleaseWpfSmokeTests.Real_main_navigation_switches_both_languages_without_recreating_forms' --verbosity minimal
    if ($LASTEXITCODE -ne 0) { throw 'Actual WPF route smoke failed.' }
    if (!(Test-Path -LiteralPath $receipt -PathType Leaf)) { throw 'WPF smoke did not emit fresh evidence.' }
    $result=Get-Content -LiteralPath $receipt -Raw | ConvertFrom-Json
    if ($result.status -cne 'Passed' -or $result.commit -cne $Commit -or $result.version -cne $Version -or $result.actualWpf -ne $true -or $result.languageSwitchVerified -ne $true -or $result.routeCount -ne 24) { throw 'WPF evidence failed validation.' }
    Write-Output ('WPF verified: {0} actual menu routes; max switch {1} ms' -f $result.routeCount,$result.maxSwitchMilliseconds)
} finally {
    foreach ($name in $envNames) { [Environment]::SetEnvironmentVariable($name,$previous[$name],'Process') }
}
