#Requires -Version 7
$ErrorActionPreference = 'Stop'
Add-Type -TypeDefinition (Get-Content -Raw (Join-Path $PSScriptRoot 'ReadOnlyPdhProcessArray.cs.txt'))
$child = $null
$query = $null
try {
    $query = [ReadOnlyPdhProcessArray]::new()
    $baseline = $query.Collect(0)
    $start = [System.Diagnostics.ProcessStartInfo]::new()
    $start.FileName = (Get-Command python -CommandType Application | Select-Object -First 1).Source
    $start.UseShellExecute = $false
    $start.CreateNoWindow = $true
    $start.ArgumentList.Add('-c')
    $start.ArgumentList.Add('import time; time.sleep(20)')
    $child = [System.Diagnostics.Process]::Start($start)
    if ($null -eq $child -or $child.HasExited) { throw 'CPU child did not start.' }
    Start-Sleep -Seconds 1
    if ($child.HasExited) { throw 'CPU child exited before collection.' }
    $live = $query.Collect($child.Id)
    if ($child.HasExited) { throw 'CPU child exited during collection.' }
    $child.Kill()
    if (-not $child.WaitForExit(5000)) { throw 'CPU child did not stop.' }
    Start-Sleep -Seconds 1
    $stopped = $query.Collect($child.Id)
    $observed = $baseline[0] -gt 0 -and $baseline[1] -eq 0 -and $live[1] -eq 0 -and $stopped[1] -eq 0 -and $live[2] -eq 1 -and $stopped[2] -eq 0
    [pscustomobject]@{
        outcome = if ($observed) { 'OBSERVED_CPU_START_AND_EXIT' } else { 'INCONCLUSIVE' }
        powerShellVersion = $PSVersionTable.PSVersion.ToString()
        counter = 'Process(*)\ID Process'
        baselineCount = $baseline[0]
        baselineInvalid = $baseline[1]
        liveCount = $live[0]
        liveInvalid = $live[1]
        childObservedWhileLive = $live[2] -eq 1
        stoppedCount = $stopped[0]
        stoppedInvalid = $stopped[1]
        childObservedAfterExit = $stopped[2] -eq 1
        note = 'CPU-process raw counter only; does not validate GPU counters, formatted values, intervals or GPU safety.'
    } | ConvertTo-Json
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
    finally {
        if ($null -ne $query) { $query.Dispose() }
    }
}
