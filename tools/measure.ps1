# Local synthetic workload. Always enter through the inactive desktop worker.
$ErrorActionPreference = 'Stop'
$repo = Split-Path $PSScriptRoot -Parent
if (-not ('DesktopTest' -as [type]) -or !$env:TEST_RUN_DIR) {
    & "$PSScriptRoot\hidden-desktop\Invoke-TestDesktop.ps1" -Script $PSCommandPath -OutputRoot "$repo\build\measure" -RequireWindow -TimeoutSeconds 600 -Suite measure
    exit $LASTEXITCODE
}
$work = $env:TEST_RUN_DIR
[DesktopTest]::Verify((Split-Path $work -Leaf))
Get-ChildItem Env:COBALT_* | ForEach-Object { Remove-Item -LiteralPath "Env:$($_.Name)" }
$null = New-Item -ItemType Directory -Path "$work\app","$work\seq","$work\other","$work\exr"
$exe = "$work\app\Cobalt.exe"
& powershell -NoProfile -ExecutionPolicy Bypass -File "$repo\build.ps1" -Out $exe -TestHarness
if ($LASTEXITCODE) { throw 'Build failed' }
$main = Split-Path (git -C $repo rev-parse --path-format=absolute --git-common-dir) -Parent
$bin = New-Item -ItemType Directory -Path "$work\extracted\bin" -Force
foreach ($name in 'ffmpeg.exe','ffprobe.exe') {
    Copy-Item -LiteralPath "$main\bin\$name" -Destination $bin.FullName
}
$ff = Join-Path $bin.FullName "ffmpeg.exe"
@($env:PROCESSOR_IDENTIFIER, (Get-CimInstance Win32_Processor).Name, [Environment]::OSVersion.VersionString, (& $ff -version)[0], $env:TEST_PROFILE) | Set-Content "$work\hardware.txt"
function Start-MeasurementProcess($program,$arguments) {
    $info = New-Object Diagnostics.ProcessStartInfo
    $info.FileName = $program
    $info.WorkingDirectory = $work
    $info.UseShellExecute = $false
    $info.Arguments = $arguments
    $info.CreateNoWindow = $true
    $p = [Diagnostics.Process]::Start($info)
    $null = $p.Handle
    $p
}
function Wait-MeasurementProcess($p) {
    if (!$p.WaitForExit(25000) -or $p.ExitCode -ne 0) { throw 'Workload failed or timed out' }
}
Add-Type @"
using System;
using System.Runtime.InteropServices;
public static class Timing {
    [DllImport("kernel32.dll")]
    static extern bool GetProcessTimes(IntPtr h, out long start, out long end, out long kernel, out long user);
    public static double Cpu(IntPtr h) {
        long s,e,k,u;
        if (!GetProcessTimes(h,out s,out e,out k,out u)) throw new InvalidOperationException();
        return (k+u)/10000.0;
    }
}
"@
function Measure-Decode($count,$workers) {
    $frames = $count / $workers
    $watch = [Diagnostics.Stopwatch]::StartNew()
    $jobs = foreach($j in 0..($workers-1)){
        Start-MeasurementProcess $ff ("-nostdin -v error -y -threads 1 -start_number {0} -i exr/frame_%04d.exr -frames:v {1} -threads 1 -pix_fmt gbrpf32le -f framemd5 hash{2}.txt" -f (1+$j*$frames),$frames,$j)
    }
    $peak = 0
    do {
        $ram = 0
        $active = $false
        foreach($p in $jobs){
            $p.Refresh()
            if (!$p.HasExited) { $active = $true; $ram += $p.WorkingSet64 }
        }
        $peak = [Math]::Max([long]$peak,[long]$ram)
        Start-Sleep -Milliseconds 5
    } while ($active)
    $ms = $watch.ElapsedMilliseconds
    $cpu = 0
    $hashes = foreach($p in $jobs){
        Wait-MeasurementProcess $p
        $cpu += [Timing]::Cpu($p.Handle)
    }
    $hashes = foreach($j in 0..($workers-1)){
        Get-Content "$work\hash$j.txt" | Where-Object { $_ -match '^\s*0,' } | ForEach-Object { $_.Split(',')[-1].Trim() }
    }
    if ($hashes.Count -ne $count) { throw 'Frame count mismatch' }
    if ($workers -eq 1) { $script:reference = $hashes -join ',' }
    elseif ($script:reference -ne ($hashes -join ',')) { throw 'Decoded frames differ' }
    "$count,$workers,$ms,$([int]($peak/1MB)),$([int]$cpu)" | Add-Content "$work\decode.csv"
}
& $ff -v error -nostdin -f lavfi -i testsrc2=size=960x540:rate=24 -frames:v 24 -compression zip1 "$work\exr\frame_%04d.exr"
if ($LASTEXITCODE) { throw 'EXR fixture failed' }
'frames,workers,ms,peakMB,cpuMs' | Set-Content "$work\decode.csv"
foreach($n in 2,24){
    foreach($i in 1..3){ Measure-Decode $n 1; Measure-Decode $n 2 }
}
$env:COBALT_MEASURE = '1'
$env:COBALT_SHOT_PLAY = '1.25'
$env:COBALT_SHOT_WAIT = '4'
'size,mode,repeat,startMs,scanUs,drops,seekUs,peakMB,index,streams,encodeMs' | Set-Content "$work\results.csv"
foreach ($size in '640x360','1280x720') {
    & $ff -v error -y -nostdin -f lavfi -i "testsrc2=size=$($size):rate=24" -frames:v 48 "$work\seq\shot_%04d.png"
    if ($LASTEXITCODE) { throw 'PNG fixture failed' }
    Copy-Item "$work\seq\*.png" "$work\other" -Force
    foreach($mode in 'single','compare','encode') {
        foreach($i in 1..3) {
            $env:COBALT_SHOT_COMPARE = if ($mode -eq 'compare') { 'side' } else { $null }
            $argsText = ('"{0}\seq" ' -f $work) + $(if ($mode -eq 'compare') { '"{0}\other" ' -f $work }) + '-Screenshot "' + $work + '\view.png" -ScreenshotPage player'
            $csv = "$work\view.png.csv"
            if (Test-Path $csv) { Remove-Item -LiteralPath $csv }
            $app = Start-MeasurementProcess $exe $argsText
            $ms = 0
            if ($mode -eq 'encode') {
                Start-Sleep -Milliseconds 1250
                $encoder = Start-MeasurementProcess $ff '-v error -nostdin -stream_loop 2 -i seq/shot_%04d.png -threads 2 -c:v libx264 -preset veryfast -f null -'
                Wait-MeasurementProcess $encoder
                $ms = [int]($encoder.ExitTime - $encoder.StartTime).TotalMilliseconds
            }
            Wait-MeasurementProcess $app
            $row = Get-Content $csv
            if (($row -split ',')[-1] -ne $(if ($mode -eq 'compare') { 2 } else { 1 })) { throw 'Playback mode mismatch' }
            "$size,$mode,$i,$row,$ms" | Add-Content "$work\results.csv"
        }
    }
}
Write-DesktopCheck 'Synthetic workload' $true
