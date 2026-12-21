# Run a trusted PowerShell test script on a fresh, inactive Windows desktop.
[CmdletBinding()]
param(
    [string]$Script,
    [string]$OutputRoot = (Join-Path $PWD 'build\desktop-runs'),
    [ValidateRange(1,86400)][int]$TimeoutSeconds = 180,
    [ValidateSet('Quiet','Benchmark')][string]$Profile = 'Quiet',
    [ValidatePattern('^[a-zA-Z0-9_-]+$')][string]$Suite = 'probe',
    [switch]$RequireWindow
)
$ErrorActionPreference = 'Stop'
if (!$Script) { $Script = Join-Path $PSScriptRoot 'Probe.ps1' }
$target = Get-Item -LiteralPath $Script
if ($target.Extension -ne '.ps1') { throw 'Expected a .ps1 test script' }
$name = 'Test-' + [guid]::NewGuid().ToString('N')
$run = (New-Item -ItemType Directory -Path (Join-Path $OutputRoot $name)).FullName
Write-Output "Test artifacts: $run"
if (-not ('DesktopTest' -as [type])) { Add-Type -Path "$PSScriptRoot\DesktopTest.cs" }
$exe = "$env:SystemRoot\System32\WindowsPowerShell\v1.0\powershell.exe"
$arguments = '-NoProfile -NonInteractive -STA -ExecutionPolicy Bypass -File "{0}\Worker.ps1" "{1}" "{2}" "{3}" "{4}"' -f $PSScriptRoot,$name,$target.FullName,$run,$Profile
$watch = [Diagnostics.Stopwatch]::StartNew()
$code = -1
. "$PSScriptRoot\Results.ps1"
try {
    $code = [DesktopTest]::Run($exe,$arguments,$target.DirectoryName,$name,$TimeoutSeconds,($RequireWindow -or !$PSBoundParameters.ContainsKey('Script')),($Profile -ne 'Benchmark'))
} finally {
    $watch.Stop()
    Save-DesktopReport $run $Profile $code $watch.ElapsedMilliseconds $Suite
    if (Test-Path -LiteralPath "$run\test.log") { Get-Content -LiteralPath "$run\test.log" -Encoding UTF8 }
}
exit $code
