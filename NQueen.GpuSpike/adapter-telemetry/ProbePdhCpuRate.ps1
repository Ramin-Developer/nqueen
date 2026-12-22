#Requires -Version 7
$ErrorActionPreference = 'Stop'
Add-Type -TypeDefinition (Get-Content -Raw (Join-Path $PSScriptRoot 'ReadOnlyPdhCpuRate.cs.txt'))
$query = [ReadOnlyPdhCpuRate]::new()
try {
    $samples = @($query.Collect(); Start-Sleep -Milliseconds 1100; $query.Collect(); Start-Sleep -Milliseconds 1100; $query.Collect())
    [pscustomobject]@{
        counter = '\Processor(_Total)\% Processor Time'
        frequency = [System.Diagnostics.Stopwatch]::Frequency
        samples = $samples
        note = 'CPU rate control only; host call brackets and raw timestamps do not establish GPU measurement intervals or authorize GPU work. Query time describes the first counter, not each instance.'
    } | ConvertTo-Json -Depth 4
}
finally { $query.Dispose() }
