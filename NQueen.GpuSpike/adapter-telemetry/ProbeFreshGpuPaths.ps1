#Requires -Version 7
$ErrorActionPreference = 'Stop'
Add-Type -TypeDefinition (Get-Content -Raw (Join-Path $PSScriptRoot 'ReadOnlyDxgiAdapters.cs.txt'))
. (Join-Path $PSScriptRoot 'GetAdapterIdentity.ps1')

$before = Get-AdapterIdentity
$pattern = '^pid_\d+_luid_' + [regex]::Escape($before.luid) + '_phys_(\d+)_eng_\d+_engtype_.+$'
$previous = $null
$observations = @()
$anyChange = $false
$anyInvalid = $false
for ($i = 0; $i -lt 8; $i++) {
    $start = [DateTimeOffset]::UtcNow
    $sample = Get-Counter '\GPU Engine(*)\Utilization Percentage' -MaxSamples 1
    $end = [DateTimeOffset]::UtcNow
    $timestamp = [DateTimeOffset]$sample.Timestamp.ToUniversalTime()
    if ($timestamp -lt $start -or $timestamp -gt $end) { throw 'Counter timestamp outside fresh query.' }
    $current = [System.Collections.Generic.HashSet[string]]::new([StringComparer]::OrdinalIgnoreCase)
    $invalid = 0
    foreach ($counter in $sample.CounterSamples) {
        $name = $counter.InstanceName
        if ($name -match $pattern) {
            if ([int]$Matches[1] -ne $before.physical) { continue }
            if (-not $current.Add($name)) { throw 'Duplicate selected-adapter counter instance.' }
            if ($counter.Status -ne 0) { $invalid++ }
        } elseif ($name -like "*luid_$($before.luid)*") {
            throw 'Unrecognized selected-adapter instance identity.'
        }
    }
    if ($current.Count -eq 0) { throw 'No selected-adapter counter instances.' }
    $added = $null
    $removed = $null
    if ($null -ne $previous) {
        $added = @($current | Where-Object { -not $previous.Contains($_) }).Count
        $removed = @($previous | Where-Object { -not $current.Contains($_) }).Count
        if ($added -gt 0 -or $removed -gt 0) { $anyChange = $true }
    }
    if ($invalid -gt 0) { $anyInvalid = $true }
    $observations += [pscustomobject]@{
        utc = $timestamp.ToString('o'); selectedCount = $current.Count; invalidStatus = $invalid
        added = $added; removed = $removed
    }
    $previous = $current
}
$after = Get-AdapterIdentity
if ($before.uuid -ne $after.uuid -or $before.pci -ne $after.pci -or $before.luid -ne $after.luid -or $before.physical -ne $after.physical) {
    throw 'Adapter identity changed during sampling.'
}
$outcome = if ($anyInvalid) { 'INCONCLUSIVE_INVALID_STATUS' } elseif ($anyChange) { 'OBSERVED_RETURNED_PATH_CHANGES' } else { 'NO_RETURNED_PATH_CHANGES' }
[pscustomobject]@{
    outcome = $outcome
    adapter = $before
    observations = $observations
    note = 'Fresh queries only; no GPU workload. Path changes do not validate native PDH arrays, CUDA coverage, process ownership or safety.'
} | ConvertTo-Json -Depth 4
