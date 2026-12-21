# Stage a stable release locally. Publish the installer before updating main.
param([Parameter(Mandatory)][string]$Setup, [Parameter(Mandatory)][string]$KeyFile)
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$previous = Get-Content -LiteralPath "$root\.github\cobalt-update.txt" -TotalCount 1
if ($previous -cnotmatch '^Cobalt (\d+\.\d+\.\d+) \d+ [A-F0-9]{64}$') { throw 'Invalid repository notice' }
$published = [version]$Matches[1]
$file = Get-Item -LiteralPath $Setup
$version = ([version]$file.VersionInfo.FileVersion).ToString(3)
if ([version]$version -le $published) { throw "Expected a newer version than $published" }
if ($file.Name -cne "CobaltSetup-$version.exe") { throw 'Unexpected installer name' }

# A fresh directory prevents leftover attachments from an earlier release.
$stage = Join-Path $root "build\release-$version"
$null = New-Item -ItemType Directory -Path $stage
$pending = New-Item -ItemType Directory -Path "$stage\pending"
$copy = Copy-Item -LiteralPath $file.FullName -Destination $pending.FullName -PassThru
$notice = Join-Path $stage 'cobalt-update.txt'
& "$PSScriptRoot\sign-release.ps1" -KeyFile $KeyFile -Setup $copy.FullName -Out $notice
if ($published -eq [version]'1.0.0') {
    # Only the first release after 1.0.0 must also serve legacy clients.
    Copy-Item -LiteralPath $notice -Destination $pending.FullName
}
$assets = Rename-Item -LiteralPath $pending.FullName -NewName 'assets' -PassThru
Write-Host "Upload only the files in $assets"
Write-Host "After verifying the live installer, copy $notice to .github\cobalt-update.txt on main."
