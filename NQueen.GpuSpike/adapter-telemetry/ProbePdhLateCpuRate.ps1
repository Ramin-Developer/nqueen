#Requires -Version 7
$ErrorActionPreference = 'Stop'
Add-Type -TypeDefinition (Get-Content -Raw (Join-Path $PSScriptRoot 'ReadOnlyPdhLateCpuRate.cs.txt'))
$query = $null
$child = $null
try {
    $query = [ReadOnlyPdhLateCpuRate]::new()
    $baseline = $query.Collect(0)
    $start = [System.Diagnostics.ProcessStartInfo]::new()
    $start.FileName = (Get-Command python -CommandType Application | Select-Object -First 1).Source
    $start.UseShellExecute = $false
    $start.CreateNoWindow = $true
    $start.ArgumentList.Add('-c')
    $start.ArgumentList.Add('import time; time.sleep(20)')
    $child = [System.Diagnostics.Process]::Start($start)
    if ($null -eq $child -or $child.HasExited) { throw 'CPU child did not start.' }
    $creationTime = $child.StartTime.ToUniversalTime().Ticks
    Start-Sleep -Milliseconds 1100
    if ($child.HasExited) { throw 'CPU child exited before the first sample.' }
    $first = $query.Collect($child.Id)
    Start-Sleep -Milliseconds 1100
    if ($child.HasExited -or $child.StartTime.ToUniversalTime().Ticks -ne $creationTime) { throw 'CPU child identity changed.' }
    $second = $query.Collect($child.Id)
    if ($child.HasExited -or $child.StartTime.ToUniversalTime().Ticks -ne $creationTime) { throw 'CPU child exited during sampling.' }
    $child.Kill()
    if (-not $child.WaitForExit(5000)) { throw 'CPU child did not stop.' }
    Start-Sleep -Milliseconds 1100
    $after = $query.Collect($child.Id)
    [pscustomobject]@{
        counter = '\Process V2(*)\% Processor Time'
        frequency = [System.Diagnostics.Stopwatch]::Frequency
        baseline = $baseline
        first = $first
        second = $second
        afterExit = $after
        note = 'CPU-process control only: first-seen formatted data must not be assumed to have a valid baseline. No GPU work or authorization.'
    } | ConvertTo-Json -Depth 4
}
finally {
    try {
        if ($null -ne $child) {
            try {
                if (-not $child.HasExited) {
                    $child.Kill()
                    if (-not $child.WaitForExit(5000)) { throw 'CPU child cleanup failed.' }
                }
            }
            finally { $child.Dispose() }
        }
    }
    finally { if ($null -ne $query) { $query.Dispose() } }
}
