param([string]$Name,[string]$Script,[string]$RunDirectory,[ValidateSet('Quiet','Benchmark')][string]$Profile)
$ErrorActionPreference = 'Stop'
$log = Join-Path $RunDirectory 'test.log'
try {
    $env:TEST_PROFILE = if ($Profile -eq 'Benchmark') { 'Benchmark' } else { 'Quiet' }
    $env:TEST_RUN_DIR = $RunDirectory
    $env:TEMP = $env:TMP = (New-Item -ItemType Directory -Path "$RunDirectory\temp").FullName
    Add-Type -Path "$PSScriptRoot\DesktopTest.cs"
    [DesktopTest]::Verify($Name)
    "Worker desktop verified: $Name" | Set-Content -LiteralPath $log -Encoding UTF8
    $process = [Diagnostics.Process]::GetCurrentProcess()
    $cores = [Convert]::ToString($process.ProcessorAffinity.ToInt64(),2).Replace('0','').Length
    if ($Profile -eq 'Quiet' -and ($cores -gt 2 -or $process.PriorityClass -ne 'BelowNormal')) { throw 'Quiet limits missing' }
    "Profile $Profile, priority $($process.PriorityClass), logical processors $cores" | Add-Content -LiteralPath $log -Encoding UTF8
    . "$PSScriptRoot\Results.ps1"
    $global:LASTEXITCODE = 0
    & $Script *>&1 | Out-File -LiteralPath $log -Encoding UTF8 -Append
    exit $LASTEXITCODE
} catch {
    "$_ at $($_.ScriptStackTrace)" | Out-File -LiteralPath $log -Encoding UTF8 -Append
    exit 1
}
