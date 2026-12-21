# Fetch the pinned Windows x64 build into the ignored build directory only.
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$dir = Join-Path $root 'build\deps'
New-Item -ItemType Directory -Path $dir -Force | Out-Null
$zip = Join-Path $dir 'ffmpeg-9.1-essentials_build.zip'
if (!(Test-Path -LiteralPath $zip)) {
    $ProgressPreference = 'SilentlyContinue'
    Invoke-WebRequest 'https://github.com/GyanD/codexffmpeg/releases/download/9.1/ffmpeg-9.1-essentials_build.zip' -UseBasicParsing -OutFile $zip
}
if ((Get-FileHash -LiteralPath $zip).Hash -ne 'B9BBBB3ACECE000CBEEC994F856649354E52C773807841E78908374B24D658FD') {
    throw "Unexpected archive hash. Check the download at $zip"
}
Add-Type -AssemblyName System.IO.Compression.FileSystem
$archive = [IO.Compression.ZipFile]::OpenRead($zip)
try {
    foreach ($path in 'bin/ffmpeg.exe','bin/ffprobe.exe','LICENSE') {
        $file = if ($path -eq 'LICENSE') { 'FFmpeg-LICENSE.txt' } else { Split-Path -Leaf $path }
        $entry = $archive.GetEntry("ffmpeg-9.1-essentials_build/$path")
        if (!$entry) { throw "Missing dependency $path" }
        [IO.Compression.ZipFileExtensions]::ExtractToFile($entry,(Join-Path $dir $file),$true)
    }
} finally { $archive.Dispose() }
Write-Host "FFmpeg and FFprobe ready in $dir"
