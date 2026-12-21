# Fetch the pinned Windows x64 build into the ignored build directory only.
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$dir = Join-Path $root 'build\deps'
New-Item -ItemType Directory -Path $dir -Force | Out-Null
$build = 'ffmpeg-n9.1-7-gb19b76de55-win64-gpl-shared-9.1'
$zip = Join-Path $dir "$build.zip"
if (!(Test-Path -LiteralPath $zip)) {
    $ProgressPreference = 'SilentlyContinue'
    [Net.ServicePointManager]::SecurityProtocol = 'Tls12'
    Invoke-WebRequest "https://github.com/BtbN/FFmpeg-Builds/releases/download/autobuild-2026-11-30-12-45/$build.zip" -UseBasicParsing -OutFile $zip
}
if ((Get-FileHash -LiteralPath $zip).Hash -ne '65B78C3DD8E2885E1AC98F8FF39AE04FDE4D88E9373FE30F24B87A4644FF3DF4') {
    throw "Unexpected archive hash. Check the download at $zip"
}
Add-Type -AssemblyName System.IO.Compression.FileSystem
$archive = [IO.Compression.ZipFile]::OpenRead($zip)
try {
    foreach ($entry in $archive.Entries) {
        $file = if ($entry.FullName -eq "$build/LICENSE.txt") { 'FFmpeg-LICENSE.txt' }
            elseif ($entry.FullName -match "/bin/[^/]+$" -and $entry.Name -ne 'ffplay.exe') { $entry.Name } else { continue }
        [IO.Compression.ZipFileExtensions]::ExtractToFile($entry,(Join-Path $dir $file),$true)
    }
} finally { $archive.Dispose() }
Write-Host "FFmpeg and FFprobe ready in $dir"
