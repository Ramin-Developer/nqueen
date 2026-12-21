#Requires -Version 7
$ErrorActionPreference = 'Stop'
$child = $null
$observations = [System.Collections.Generic.List[object]]::new()
$freshFound = $false
try {
    Get-Counter '\Process(*)\ID Process' -SampleInterval 1 -MaxSamples 5 | ForEach-Object {
        $sample = $_
        $number = $observations.Count + 1
        $found = $false
        if ($null -ne $child) {
            $found = @($sample.CounterSamples | Where-Object { $_.Status -eq 0 -and $_.CookedValue -eq $child.Id }).Count -gt 0
        }
        $observations.Add([pscustomobject]@{ sample = $number; childObserved = $found })
        if ($number -eq 1) {
            $start = [System.Diagnostics.ProcessStartInfo]::new()
            $start.FileName = (Get-Command python -CommandType Application | Select-Object -First 1).Source
            $start.UseShellExecute = $false
            $start.CreateNoWindow = $true
            $start.ArgumentList.Add('-c')
            $start.ArgumentList.Add('import time; time.sleep(20)')
            $child = [System.Diagnostics.Process]::Start($start)
            if ($null -eq $child -or $child.HasExited) { throw 'CPU child did not start.' }
            Start-Sleep -Seconds 1
            $fresh = Get-Counter '\Process(*)\ID Process' -MaxSamples 1
            $freshFound = @($fresh.CounterSamples | Where-Object { $_.Status -eq 0 -and $_.CookedValue -eq $child.Id }).Count -gt 0
            if ($child.HasExited) { throw 'CPU child exited during the fresh query.' }
        }
        if ($number -eq 3) {
            if ($child.HasExited) { throw 'CPU child exited before the planned stop.' }
            $child.Kill()
            if (-not $child.WaitForExit(5000)) { throw 'CPU child did not stop.' }
        }
    }
    if ($observations.Count -ne 5) { throw 'Expected five counter samples.' }
    [pscustomobject]@{
        powerShellVersion = $PSVersionTable.PSVersion.ToString()
        counter = 'Process(*)\ID Process'
        freshQueryObservedChild = $freshFound
        samples = @($observations)
        note = 'CPU-process counter only; does not validate GPU counter behavior or authorize GPU work.'
    } | ConvertTo-Json -Depth 4
}
finally {
    if ($null -ne $child) {
        if (-not $child.HasExited) {
            $child.Kill()
            if (-not $child.WaitForExit(5000)) { throw 'CPU child cleanup failed.' }
        }
        $child.Dispose()
    }
}
