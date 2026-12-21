# Run the build and smoke checks on an inactive Windows desktop.
param([ValidateSet('Quiet','Benchmark')][string]$Profile = 'Quiet')
$ErrorActionPreference = 'Stop'
$repo = Split-Path $PSScriptRoot -Parent
if (-not ('DesktopTest' -as [type]) -or !$env:TEST_RUN_DIR) {
    & "$PSScriptRoot\hidden-desktop\Invoke-TestDesktop.ps1" -Script $PSCommandPath -OutputRoot "$repo\build\test" -RequireWindow -TimeoutSeconds 600 -Profile $Profile -Suite smoke-v6
    exit $LASTEXITCODE
}
$Profile = $env:TEST_PROFILE
$work = $env:TEST_RUN_DIR
[DesktopTest]::Verify((Split-Path $work -Leaf))
Get-ChildItem Env:COBALT_* | ForEach-Object { Remove-Item -LiteralPath "Env:$($_.Name)" }
$null = New-Item -ItemType Directory -Path "$work\app", "$work\seq", "$work\out", "$work\shots"
function Start-TestApp([string]$Arguments, [string]$File = $exe) {
    $info = New-Object System.Diagnostics.ProcessStartInfo
    $info.FileName = $File
    $info.Arguments = $Arguments
    $info.WorkingDirectory = Split-Path $File -Parent
    $info.UseShellExecute = $false
    [System.Diagnostics.Process]::Start($info)
}
$exe = "$work\app\Cobalt.exe"
$script:failed = 0
$stage = [Diagnostics.Stopwatch]::StartNew()
function Write-Check([string]$Name, [bool]$Ok, [string]$Detail, [long]$Duration = -1) {
    Write-DesktopCheck ($Name.Replace(':','-')) $Ok $Duration
    if (-not $Ok) { $script:failed++ }
    Write-Output ('{0}  {1}{2}' -f $(if ($Ok) { 'PASS' } else { 'FAIL' }), $Name, $(if ($Detail) { "  ($Detail)" }))
}
function Find-Tool([string]$Name) {
    $p = Join-Path $repo "build\deps\$Name"
    if (Test-Path -LiteralPath $p) { return $p }
    # A linked checkout can also use the local bin folder from the main checkout.
    $main = Split-Path (git -C $repo rev-parse --path-format=absolute --git-common-dir) -Parent
    $p = Join-Path $main "bin\$Name"
    if (Test-Path $p) { return $p }
    throw "$Name was not found. Run tools\fetch-deps.ps1 first."
}

# Compile the ordinary application too. Only run the instrumented copy.
& powershell -NoProfile -ExecutionPolicy Bypass -File (Join-Path $repo 'build.ps1') -Out "$work\release-check\Cobalt.exe" -Bundle
Write-Check 'standard build' ($LASTEXITCODE -eq 0) -Duration $stage.ElapsedMilliseconds
if ($script:failed) { exit 1 }
$stage.Restart()
& powershell -NoProfile -ExecutionPolicy Bypass -File (Join-Path $repo 'build.ps1') -Out $exe -TestHarness
if ($LASTEXITCODE) { Write-Check 'build' $false; exit 1 }
Write-Check 'build' $true -Duration $stage.ElapsedMilliseconds

# Simulate two independently running copies, each with its own second launch.
$env:COBALT_FIXTURE = '1'
$owners = foreach ($tag in 'alpha','beta') {
    $dir = (New-Item -ItemType Directory -Path "$work\$tag").FullName
    Copy-Item -LiteralPath $exe -Destination $dir
    Start-TestApp '' "$dir\Cobalt.exe"
}
$wait = [Diagnostics.Stopwatch]::StartNew()
while (!(Test-Path "$work\alpha\ready") -or !(Test-Path "$work\beta\ready")) {
    if ($wait.Elapsed.TotalSeconds -gt 8) { throw 'Concurrent fixture startup failed' }
    Start-Sleep -Milliseconds 50
}
foreach ($tag in 'alpha','beta') {
    $sender = Start-TestApp $(if ($tag -eq "beta") { "-Scan beta" } else { $tag }) "$work\$tag\Cobalt.exe"
    if (!$sender.WaitForExit(5000) -or $sender.ExitCode) { throw 'Second launch failed' }
    $sender.Dispose()
}
foreach ($owner in $owners) {
    if (!$owner.WaitForExit(12000) -or $owner.ExitCode) { throw 'Handoff mismatch' }
    $owner.Dispose()
}
foreach ($tag in 'alpha','beta') {
    $markers = @(Get-ChildItem "$work\$tag" -File -Recurse -Filter marker)
    Write-Check "isolated $tag state and handoff" ($markers.Count -eq 6 -and !($markers | Where-Object { (Get-Content $_.FullName -Raw) -ne $tag }))
}
Remove-Item Env:COBALT_FIXTURE
$ffmpeg = Find-Tool 'ffmpeg.exe'; $ffprobe = Find-Tool 'ffprobe.exe'
# Exercise the shipping archive reader without installing or registering anything.
$shipping = [Reflection.Assembly]::Load([IO.File]::ReadAllBytes("$work\release-check\Cobalt.exe"))
$stream = $shipping.GetManifestResourceStream('Cobalt.payload')
$folder = "$work\extracted"
$method = $shipping.GetType('Cobalt.Installer').GetMethod('Deploy', [Reflection.BindingFlags]'NonPublic,Static')
try { $method.Invoke($null,@($stream,$folder)) } finally { $stream.Dispose() }
Write-Check 'setup has separate app and license' ((Test-Path "$folder\bin\FFmpeg-LICENSE.txt") -and (Test-Path "$folder\Cobalt.exe"))
foreach ($name in 'ffmpeg.exe','ffprobe.exe') {
    Write-Check "bundled $([IO.Path]::GetFileNameWithoutExtension($name))" ((Get-FileHash "$folder\bin\$name").Hash -eq (Get-FileHash (Find-Tool $name)).Hash)
}

# 24 small PNG frames -> H.264 -> count the frames that came out
& $ffmpeg -v error -f lavfi -i 'testsrc2=size=320x180:rate=24' -frames:v 24 "$work\seq\shot_%04d.png"
if ($LASTEXITCODE) { throw 'Cannot generate sample sequence' }
Add-Type -AssemblyName System.Drawing
# Encode a machine-readable frame number in the luma of the top-left patch.
for ($i=1; $i -le 24; $i++) {
    $file = "$work\seq\shot_{0:0000}.png" -f $i
    $source = [Drawing.Bitmap]::new($file)
    $bitmap = [Drawing.Bitmap]::new($source)
    $source.Dispose()
    $g = [Drawing.Graphics]::FromImage($bitmap)
    $v = 10 * $i
    $brush = [Drawing.SolidBrush]::new([Drawing.Color]::FromArgb($v,$v,$v))
    $g.FillRectangle($brush,0,0,32,32)
    $brush.Dispose()
    $g.Dispose()
    $bitmap.Save($file,[Drawing.Imaging.ImageFormat]::Png)
    $bitmap.Dispose()
}
function Test-FrameOrder([byte[]]$Samples) {
    if ($Samples.Length -ne 24) { return $false }
    for ($i=0; $i -lt 24; $i++) {
        if ([Math]::Abs([int]$Samples[$i] - 10 * ($i+1)) -gt 4) { return $false }
    }
    return $true
}
$env:COBALT_FIXTURE = '1'
$checks = Start-TestApp ''
Remove-Item Env:COBALT_FIXTURE
if (!$checks.WaitForExit(120000)) { $checks.Kill(); throw 'Regression checks timed out' }
foreach ($check in Get-Content "$work\app\regression.log") {
    if ($check.StartsWith('PASS ')) { Write-Check $check.Substring(5) $true }
    else { Write-Output $check }
}
Write-Check 'regression suite completed' ($checks.ExitCode -eq 0)
$checks.Dispose()
$stage.Restart()
$p = Start-TestApp "-Cli -NoInstall -Path `"$work\seq`" -OutDir `"$work\out`""
$null = $p.Handle
if (-not $p.WaitForExit(120000)) { $p.Kill(); Write-Check 'headless encode' $false 'no result after 120 s' }
else {
    $encodeMs = $stage.ElapsedMilliseconds
    $video = @(Get-ChildItem "$work\out" -File -Filter *.mp4)
    $frames = if ($video.Count) { & $ffprobe -v error -count_frames -select_streams v:0 -show_entries stream=nb_read_frames -of csv=p=0 $video[0].FullName }
    Write-Check 'headless encode' ($p.ExitCode -eq 0 -and "$frames".Trim(',') -eq '24') "exit $($p.ExitCode), $frames of 24 frames" $encodeMs
    if ($video.Count) {
        & $ffmpeg -v error -nostdin -i $video[0].FullName -vf 'crop=16:16:8:8,scale=1:1' -pix_fmt gray -f rawvideo "$work\order.bin"
        if ($LASTEXITCODE) { throw 'Could not decode frame identifiers' }
        $samples = [IO.File]::ReadAllBytes("$work\order.bin")
        Write-Check 'decoded frame order' (Test-FrameOrder $samples)
        if ($samples.Length -eq 24) {
            $duplicate = $samples.Clone()
            $duplicate[8] = $duplicate[7]
            $swap = $samples.Clone()
            $swap[7],$swap[8] = $swap[8],$swap[7]
            Write-Check 'reject dropped, duplicated and swapped frames' (!(Test-FrameOrder $samples[1..23]) -and !(Test-FrameOrder $duplicate) -and !(Test-FrameOrder $swap))
        }
    }
}

# Decode real pixels. A blank or corrupt PNG must fail even if it passes the size threshold.
Add-Type -AssemblyName System.Drawing
function Test-PageImage([string]$File) {
    try {
        $image = [Drawing.Bitmap]::new($File)
        if ($image.Width -lt 350 -or $image.Height -lt 250) { return $false }
        $colors = New-Object 'Collections.Generic.HashSet[int]'
        for ($y=0; $y -lt $image.Height; $y+=11) {
            for ($x=0; $x -lt $image.Width; $x+=11) {
                [void]$colors.Add($image.GetPixel($x,$y).ToArgb())
            }
        }
        return $colors.Count -ge 20
    } catch { return $false }
    finally { if ($image) { $image.Dispose() } }
}
# every page drawn off-screen; these runs never save settings
foreach ($page in 'empty', 'welcome', 'finished', 'queue', 'player', 'settings:general', 'settings:appearance', 'settings:shortcuts', 'settings:system', 'settings:about', 'settings:changes', 'guide', 'log') {
    $png = "$work\shots\$($page.Replace(':', '-')).png"
    $env:COBALT_SHOT_WELCOME = if ($page -in 'welcome','finished') { '1' } else { $null }
    $env:COBALT_SHOT_SETUP = if ($page -eq 'finished') { 'done' } elseif ($page -eq 'welcome') { 'install' } else { $null }
    $arg = "-Screenshot `"$png`" -ScreenshotPage $(if ($page -in 'welcome','finished') { 'queue' } else { $page })"
    if ($page -eq 'queue') { $arg = "-Scan `"$work\seq\shot_0001.png`" " + $arg }
    if ($page -eq 'player') { $arg = "-Scan `"$work\seq\.`" " + $arg }
    $env:COBALT_TEST_SAVEDIR = "$work\out"
    $env:COBALT_SHOT_EXPORT = if ($page -eq 'player') { 'mp4' } else { $null }
    $env:COBALT_SHOT_FRAME = if ($page -eq 'player') { '7' } else { $null }
    $stage.Restart()
    $proc = Start-TestApp $arg
    $null = $proc.Handle
    $seen = [DesktopTest]::ObserveWindow($proc, 15000)
    $startupMs = $stage.ElapsedMilliseconds
    $done = $proc.WaitForExit(60000)
    Write-Check "first window $page" $seen -Duration $startupMs
    if (-not $done) { $proc.Kill() }
    $size = if (Test-Path $png) { (Get-Item $png).Length } else { 0 }
    Write-Check "page $page" ($seen -and $done -and $proc.ExitCode -eq 0 -and $size -gt 15000 -and (Test-PageImage $png) -and -not (Test-Path "$png.err.txt")) "hidden desktop=$seen, $([math]::Round($size / 1kb)) KB" $stage.ElapsedMilliseconds
    if ($page -in 'queue','player') {
        $scanMs = if (Test-Path "$png.scan") { [long](Get-Content "$png.scan" -Raw) } else { -1 }
        Write-Check "scan and probe $page" ($scanMs -ge 0) -Duration $scanMs
    }
    if ($page -eq 'player') {
        $quick = Get-ChildItem "$work\out" -File -Filter '*_quick.mp4' | Select-Object -First 1
        $decoded = if ($quick) { & $ffprobe -v error -count_frames -select_streams v:0 -show_entries stream=nb_read_frames -of csv=p=0 $quick.FullName }
        Write-Check 'player mp4 export' ("$decoded".Trim(',') -eq '24')
    }
    if ($page -notin 'welcome','finished') { Write-Check "state $page" (Test-Path "$png.state") }
    if ($page -eq 'queue') {
        Write-Check 'queue search, keyboard, cancellation and settings' (Test-Path "$png.actions")
        Write-Check 'light queue at 125 percent' (Test-PageImage "$png.light.png")
    }
    $proc.Dispose()
}
$env:COBALT_SHOT_WELCOME = $null; $env:COBALT_SHOT_SETUP = $null
Write-Check 'no crash log' (-not (Test-Path "$work\app\cobalt-crash.log"))
Write-Check 'screenshots saved no settings' (-not (Test-Path "$work\app\settings.json"))
Write-Output "Pictures to look at: $work\shots"
exit $script:failed
