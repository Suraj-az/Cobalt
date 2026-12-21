# Show a real window at normal coordinates without any physical input.
$ErrorActionPreference = 'Stop'
if (!$env:TEST_RUN_DIR) { throw 'Use Invoke-TestDesktop.ps1' }
[DesktopTest]::Verify((Split-Path $env:TEST_RUN_DIR -Leaf))
Add-Type -AssemblyName System.Windows.Forms
$form = New-Object System.Windows.Forms.Form
$form.Text = 'Desktop test'
$timer = New-Object System.Windows.Forms.Timer
$timer.Interval = 1200
$timer.Add_Tick({ $timer.Stop(); $form.Close() })
try {
    $timer.Start()
    [void]$form.ShowDialog()
    Write-DesktopCheck 'modal probe' $true
    'PASS  Modal test window opened and closed'
} finally {
    $timer.Dispose()
    $form.Dispose()
}
exit 0
