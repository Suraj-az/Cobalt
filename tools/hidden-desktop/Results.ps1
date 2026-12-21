# Keep raw log output and paths out of the shareable report.
function Write-DesktopCheck {
    param([ValidatePattern('^[a-zA-Z0-9 ,_-]+$')][string]$Id, [bool]$Passed, [long]$Milliseconds = -1)
    $row = [ordered]@{ id=$Id; passed=$Passed; ms=$Milliseconds }
    $line = ($row | ConvertTo-Json -Compress) + [Environment]::NewLine
    for ($attempt=0; ; $attempt++) {
        try {
            [IO.File]::AppendAllText("$env:TEST_RUN_DIR\checks.jsonl", $line, [Text.UTF8Encoding]::new($false))
            break
        } catch [IO.IOException] {
            if ($attempt -ge 4) { throw }
            Start-Sleep -Milliseconds 50
        }
    }
}
function Save-DesktopReport {
    param($Directory,$Profile,$ExitCode,$Elapsed,$Suite)
    $items = @()
    if (Test-Path -LiteralPath "$Directory\checks.jsonl") {
        foreach ($line in Get-Content -LiteralPath "$Directory\checks.jsonl" -Encoding UTF8) {
            try { $item = ConvertFrom-Json -InputObject $line -ErrorAction Stop } catch { continue }
            if ($item.id -notmatch '^[a-zA-Z0-9 ,_-]+$') { continue }
            $items += [pscustomobject]@{ id=[string]$item.id; passed=[bool]$item.passed; ms=[long]$item.ms }
        }
    }
    $machine = [ordered]@{ windows=[Environment]::OSVersion.Version.ToString(); processors=[Environment]::ProcessorCount; bits=[IntPtr]::Size * 8 }
    $key = "$Suite-$Profile-$($machine.windows)-$($machine.processors)-$($machine.bits)"
    $baseline = $null
    $root = Split-Path $Directory -Parent
    foreach ($previous in (Get-ChildItem -LiteralPath $root -Filter 'Test-*' -Directory | Sort-Object CreationTimeUtc -Descending)) {
        $file = Join-Path $previous.FullName 'report.json'
        if (!(Test-Path -LiteralPath $file) -or $previous.FullName -eq $Directory) { continue }
        try { $candidate = Get-Content -LiteralPath $file -Raw -Encoding UTF8 | ConvertFrom-Json -ErrorAction Stop } catch { continue }
        if ($candidate.utc -is [datetime]) { $candidate.utc = $candidate.utc.ToUniversalTime().ToString('o') }
        if ($candidate.compatibility -eq $key -and $candidate.passed -and $candidate.utc -match '^[0-9T:.Z+-]+$') { $baseline = $candidate; break }
    }
    $ok = $ExitCode -eq 0 -and !($items | Where-Object { !$_.passed })
    $status = if ($ok) { 'PASS' } else { 'FAIL' }
    $report = [ordered]@{
        schema=1; compatibility=$key; utc=[DateTime]::UtcNow.ToString('o'); profile=$Profile
        environment=$machine; passed=$ok; exitCode=$ExitCode; totalMs=$Elapsed; checks=$items
        baselineUtc=if ($baseline) { $baseline.utc } else { $null }
    }
    $summary = @("# $status - $Profile", '', "Elapsed $Elapsed ms. Exit $ExitCode. Windows $($machine.windows), $($machine.processors) logical processors.", '')
    if ($baseline) { $summary += "Compared with the last passing run at $($baseline.utc). Positive deltas mean longer elapsed times." }
    else { $summary += 'No compatible passing baseline yet.' }
    if (!$ok) { $summary += 'Inspect the private test.log, shots and app logs in the run folder. A missing check may indicate interrupted execution.' }
    $summary += '', '| Check | Result | ms | Delta ms |', '| --- | --- | ---: | ---: |'
    foreach ($item in $items) {
        $old = $baseline.checks | Where-Object { $_.id -eq $item.id } | Select-Object -First 1
        $result = if ($item.passed) { 'PASS' } else { 'FAIL' }
        $time = if ($item.ms -ge 0) { $item.ms } else { '-' }
        $delta = if ($old -and $old.ms -ge 0 -and $item.ms -ge 0) { $item.ms - $old.ms } else { '-' }
        $summary += "| $($item.id) | $result | $time | $delta |"
    }
    $summary | Set-Content -LiteralPath "$Directory\report.md" -Encoding UTF8
    $report | ConvertTo-Json -Depth 5 | Set-Content -LiteralPath "$Directory\report.json" -Encoding UTF8
    Write-Output "Report: $Directory\report.md"
    if (!$ok -and $ExitCode -eq 0) { throw 'A registered check failed' }
}
