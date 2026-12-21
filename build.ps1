# Builds Cobalt.exe from the C# sources in .\src with the C# compiler that ships with Windows (.NET Framework 4.8).
# Usage:  powershell -ExecutionPolicy Bypass -File build.ps1 [-Out path] [-Debug] [-Bundle] [-UpdateApp]
# Builds the installer to build\Cobalt.exe. It downloads FFmpeg from its publisher during setup (src\MediaTools.cs).
# -Bundle packs FFmpeg into the installer instead. Keep that one private: see THIRD-PARTY.md before you share it.
# -UpdateApp then also replaces the Cobalt.exe in this folder, if you maintain a local setup copy.
param([string]$Out = (Join-Path $PSScriptRoot 'build\Cobalt.exe'), [switch]$Debug, [switch]$UpdateApp, [switch]$Bundle, [switch]$TestHarness)
$ErrorActionPreference = 'Stop'
if ($TestHarness -and ($UpdateApp -or !$env:TEST_RUN_DIR -or [IO.Path]::GetFullPath($Out) -ne (Join-Path $env:TEST_RUN_DIR 'app\Cobalt.exe'))) { throw 'Test builds require the test runner output directory.' }
if ($UpdateApp -and (Test-Path (Join-Path $PSScriptRoot '.git') -PathType Leaf)) { throw 'This is a ticket worktree. Run -UpdateApp in the main Cobalt folder, after the change is on dev.' }
$Out = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($Out)
$fw = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319'
if (-not (Test-Path "$fw\csc.exe")) { $fw = Join-Path $env:WINDIR 'Microsoft.NET\Framework\v4.0.30319' }
$csc = Join-Path $fw 'csc.exe'
if (-not (Test-Path $csc)) { throw 'The .NET Framework C# compiler (csc.exe) was not found.' }
$src = Join-Path $PSScriptRoot 'src'
$refs = @("$fw\WPF\PresentationFramework.dll", "$fw\WPF\PresentationCore.dll", "$fw\WPF\WindowsBase.dll", "$fw\System.Xaml.dll",
    "$fw\System.Net.Http.dll", 'System.dll', 'System.Core.dll', 'System.Drawing.dll', 'System.Windows.Forms.dll', "$fw\System.IO.Compression.dll", "$fw\System.IO.Compression.FileSystem.dll")
$icon = Join-Path $PSScriptRoot 'Cobalt.ico'
$tmp = "$Out.building"
New-Item -ItemType Directory -Path (Split-Path -Parent $Out) -Force | Out-Null
$argv = @('/nologo', '/target:winexe', '/platform:anycpu', '/utf8output', '/codepage:65001', '/nowarn:1591,0649,0169,0414', "/out:$tmp")
$argv += if ($Debug) { '/debug+', '/optimize-' } else { '/optimize+', '/debug-' }
if (Test-Path $icon) { $argv += "/win32icon:$icon" }
foreach ($r in $refs) { $argv += "/r:$r" }
$argv += "/resource:$PSScriptRoot\CHANGELOG.md,CHANGELOG.md", "/resource:$src\coffee.png,coffee.png"
foreach ($x in Get-ChildItem "$src\xaml" -Filter *.xaml) { $argv += "/resource:$($x.FullName),$($x.Name)" }
$argv += (Get-ChildItem $src -Filter *.cs | ForEach-Object { $_.FullName })
if ($TestHarness) { $argv += '/define:TEST_HARNESS', "$PSScriptRoot\tools\Smoke.cs", "$PSScriptRoot\tools\Regression.cs" }
$cscOut = @((& $csc @argv 2>&1 | Out-String) -split "`r?`n")
$errs = @($cscOut | Where-Object { $_ -match ': error ' })
$cscOut | Where-Object { $_ -match ': (error|warning) ' } | ForEach-Object { $_ -replace [regex]::Escape($src + '\'), '' } | Select-Object -First 60 | ForEach-Object { Write-Output $_ }
if ($LASTEXITCODE -ne 0 -or $errs.Count) { Remove-Item $tmp -ErrorAction SilentlyContinue; Write-Host "BUILD FAILED ($($errs.Count) errors)" -ForegroundColor Red; exit 1 }
# Only setup carries the compressed payload.
if (!$TestHarness) {
    Add-Type -AssemblyName System.IO.Compression.FileSystem
    $zip = "$tmp.$([Guid]::NewGuid()).zip"
    $pins = @{}
    if ($Bundle) {
        $pins = @{
            'ffmpeg.exe' = 'ED8F66CB877087A96F5BBB40A2944F0E764F2AD8870D5CB647360D912E62BC07'
            'ffprobe.exe' = 'DF0199F606FAA88E9AD192732A7C3987ACFB647663534C297772E17730611A08'
            'FFmpeg-LICENSE.txt' = '8CEB4B9EE5ADEDDE47B31E975C1D90C73AD27B6B165A1DCD80C7C545EB65B903'
        }
        $bin = Join-Path $PSScriptRoot 'build\deps'
        if (!(Test-Path (Join-Path $bin 'ffmpeg.exe'))) { throw 'Run tools\fetch-deps.ps1 before building setup with -Bundle.' }
    }
    $archive = [IO.Compression.ZipFile]::Open($zip, 'Create')
    try {
        foreach ($name in $pins.Keys) {
            $file = Join-Path $bin $name
            if ((Get-FileHash -LiteralPath $file).Hash -ne $pins[$name]) { throw "Unexpected dependency: $name" }
            $null = [IO.Compression.ZipFileExtensions]::CreateEntryFromFile($archive,$file,$name,'Fastest')
        }
        $null = [IO.Compression.ZipFileExtensions]::CreateEntryFromFile($archive,$tmp,'Cobalt.exe')
    } finally { $archive.Dispose() }
    & $csc @argv "/resource:$zip,Cobalt.payload"
    if ($LASTEXITCODE) { throw 'Could not build the installer.' }
    Remove-Item -LiteralPath $zip
}
Move-Item $tmp $Out -Force
Write-Host "Built $Out" -ForegroundColor Green
if ($UpdateApp) {
    $app = Join-Path $PSScriptRoot 'Cobalt.exe'
    if ($Out -eq $app) { throw 'Build to another path when using -UpdateApp.' }
    if (Test-Path $app) {
        # a running exe can be moved but not overwritten, so an open Cobalt keeps working until it is closed
        $old = Join-Path $PSScriptRoot 'build\previous'
        New-Item -ItemType Directory -Path $old -Force | Out-Null
        $old = Join-Path $old ('Cobalt-{0:yyyyMMdd-HHmmss}.exe' -f (Get-Date))
        Move-Item $app $old
        Write-Host "Kept the previous version as $old"
    }
    Copy-Item $Out $app
    Write-Host "Updated $app" -ForegroundColor Green
}
