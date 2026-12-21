# Run in Windows PowerShell. Keep the protected signing key outside the checkout.
param([Parameter(Mandatory)][string]$KeyFile, [switch]$Initialize,
      [string]$Setup, [string]$Out)
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Security
$key = [Security.Cryptography.RSACryptoServiceProvider]::new(3072)
$key.PersistKeyInCsp = $false
try {
    if ($Initialize) {
        $stream = [IO.File]::Open($KeyFile,'CreateNew','Write','None')
        try {
            $bytes = [Security.Cryptography.ProtectedData]::Protect($key.ExportCspBlob($true),$null,'CurrentUser')
            $stream.Write($bytes,0,$bytes.Length)
        } finally { $stream.Dispose() }
        $key.ToXmlString($false)
        return
    }
    $key.ImportCspBlob([Security.Cryptography.ProtectedData]::Unprotect([IO.File]::ReadAllBytes($KeyFile),$null,'CurrentUser'))
    if (!(Get-Content "$PSScriptRoot\..\src\Updates.cs" -Raw).Contains($key.ToXmlString($false))) { throw 'Wrong signing key' }
    $file = Get-Item -LiteralPath $Setup
    $v = [version]$file.VersionInfo.FileVersion
    if ($file.Name -ne ('CobaltSetup-' + $v.ToString(3) + '.exe')) { throw 'Unexpected installer name or version' }
    $line = 'Cobalt ' + $v.ToString(3) + ' ' + $file.Length + ' ' + (Get-FileHash -LiteralPath $file.FullName).Hash
    $sig = $key.SignData([Text.Encoding]::ASCII.GetBytes($line),'SHA256')
    [IO.File]::WriteAllText($Out, $line + [char]10 + [Convert]::ToBase64String($sig), [Text.Encoding]::ASCII)
} finally { $key.Dispose() }
