# Inactive desktop tests for Windows

Copy this whole folder into another Windows project's tools directory. The launcher uses the Windows APIs and Windows PowerShell 5.1 with .NET Framework. Run from an interactive Windows session. No module, service, elevated account or desktop switch is required.

## Check the machine

From the project root, run the self-closing dialog probe.

~~~powershell
& .\tools\hidden-desktop\Invoke-TestDesktop.ps1
~~~

Expect a verified worker, at least one visible window on the test desktop, and exit code zero. If Windows denies access or the desktop becomes active during a sample, the launcher fails. It never switches desktops or sends input.

## Adapt a project

Create a PowerShell test script such as tools\smoke.ps1. Here is an example for an app with its own screenshot command and automatic exit. Adapt the executable and switches to your test build. Keep its profile and interprocess communication separate from everyday copies.

~~~powershell
$ErrorActionPreference = 'Stop'
if (!$env:TEST_RUN_DIR) { throw 'Launch via Invoke-TestDesktop.ps1' }
[DesktopTest]::Verify((Split-Path $env:TEST_RUN_DIR -Leaf))
$png = Join-Path $env:TEST_RUN_DIR 'screen.png'
$info = New-Object System.Diagnostics.ProcessStartInfo
$info.FileName = Join-Path $PSScriptRoot '..\build\Example.exe'
$info.WorkingDirectory = $env:TEST_RUN_DIR
$info.Arguments = '--test-profile "{0}" --screenshot "{1}"' -f $env:TEST_RUN_DIR,$png
$info.UseShellExecute = $false
$p = [System.Diagnostics.Process]::Start($info)
try {
    if (![DesktopTest]::ObserveWindow($p,15000)) { throw 'Window missing on test desktop' }
    if (!$p.WaitForExit(30000)) { throw 'App timed out' }
    if ($p.ExitCode -ne 0 -or !(Test-Path -LiteralPath $png)) { throw 'Capture failed' }
} finally { $p.Dispose() }
exit 0
~~~

Run the script from the project root.

~~~powershell
& .\tools\hidden-desktop\Invoke-TestDesktop.ps1 -Script .\tools\smoke.ps1 -RequireWindow -TimeoutSeconds 90 -Suite example-v1
if ($LASTEXITCODE) { throw "Smoke test failed ($LASTEXITCODE)" }
~~~

The worker starts in the script directory. Write artifacts to TEST_RUN_DIR. TEMP and TMP point to a fresh subfolder there. Each invocation keeps its own test.log and artifacts under build\desktop-runs unless you set -OutputRoot. Remove old run folders when no longer needed. Exit explicitly with zero or a failure code. Use terminating errors. The launcher returns the script exit code and throws on infrastructure failures or timeout.

## Profiles and reports

Quiet is the default. It limits the job to at most two logical processors and below-normal priority. Use -Profile Benchmark only for an explicitly requested performance run. This lifts both limits. The worker exposes TEST_PROFILE to the project script. Disable app sounds, notifications, power actions, downloads and automatic handoffs in the project itself.

Call this helper inside the project script to add a row to report.md and report.json. Use constant check names without paths, media names or private identifiers. The last argument is an optional duration in milliseconds.

~~~powershell
Write-DesktopCheck 'capture' $true 120
~~~

Use a distinct -Suite identifier per workflow and change it when fixtures change. Comparisons use the latest passing report under the output root with matching suite, profile, Windows version, processor count and host bitness. Keep the output root local to one machine. Only the two reports are intended for sharing. Review them before sending. Logs, raw results, screenshots and dumps remain private.

## Boundaries

- Run trusted tests only. The desktop separates windows. The Windows account, files, registry, network, clipboard, audio, notifications and hardware remain shared. Avoid shell activation, single-instance handoffs, user settings and elevation prompts.
- The launcher starts the worker suspended, attaches it to a kill-on-close job and resumes at the selected priority. The worker verifies its desktop before invoking tests. Closing the job stops remaining descendants. External brokers and services can be outside that job.
- The host checks the input desktop approximately every 100 ms. Window sampling can miss short-lived windows. Use app-side rendering for screenshots. Foreground focus, real mouse interaction, exact presentation timing and hardware acceleration require separate validation.
