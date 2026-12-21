# Offline checks against a local Cobalt build and the checked-in signed notice.
param([string]$Build = "$PSScriptRoot\..\build\Cobalt.exe")
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Net.Http
$assembly = [Reflection.Assembly]::LoadFile((Get-Item -LiteralPath $Build).FullName)
$type = $assembly.GetType('Cobalt.Release', $true)
$lookup = $type.GetMethod('Lookup', [Reflection.BindingFlags]'Static,NonPublic')
$notice = [IO.File]::ReadAllText("$PSScriptRoot\..\.github\cobalt-update.txt")
$raw = 'https://raw.githubusercontent.com/Suraj-az/Cobalt/main/.github/cobalt-update.txt'
$asset = 'https://github.com/Suraj-az/Cobalt/releases/latest/download/cobalt-update.txt'

foreach ($case in 'primary','missing','timeout','tampered','badFallback','offline') {
    $calls = [Collections.Generic.List[string]]::new()
    $read = [Func[string,Threading.Tasks.Task[string]]] {
        param($url)
        $calls.Add($url)
        $reply = [Threading.Tasks.TaskCompletionSource[string]]::new()
        if ($case -eq 'offline' -or ($url -eq $raw -and $case -in 'missing','badFallback')) {
            $reply.SetException([Net.Http.HttpRequestException]::new())
            return $reply.Task
        }
        if ($url -eq $raw -and $case -eq 'timeout') { $reply.SetCanceled(); return $reply.Task }
        $data = $notice
        if ($case -in 'tampered','badFallback') { $data = $notice -replace '^Cobalt ', 'Cobalt 9' }
        return [Threading.Tasks.Task]::FromResult($data)
    }
    $task = $lookup.Invoke($null, @($read))
    $route = if ($case -in 'primary','tampered') { $raw } else { "$raw,$asset" }
    if (($calls -join ',') -cne $route) { throw "Wrong request sequence for $case ($calls)" }
    if ($case -in 'tampered','badFallback','offline') {
        if (!$task.IsFaulted) { throw "Accepted $case" }
    } else {
        $result = $task.GetAwaiter().GetResult()
        $version = $type.GetField('Version','Instance,NonPublic').GetValue($result)
        if ($version.ToString() -ne $notice.Split(' ')[1]) { throw "Wrong version for $case" }
    }
    Write-Host "PASS $case"
}
