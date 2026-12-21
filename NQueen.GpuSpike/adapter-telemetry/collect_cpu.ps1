#Requires -Version 7
param(
    [Parameter(Mandatory)][ValidateRange(1, 2147483647)][int]$OwnedPid
)
$ErrorActionPreference = 'Stop'
Add-Type -TypeDefinition (Get-Content -Raw (Join-Path $PSScriptRoot 'ReadOnlyDxgiAdapters.cs.txt'))
. (Join-Path $PSScriptRoot 'GetAdapterIdentity.ps1')

$before = Get-AdapterIdentity
$startUtc = [DateTimeOffset]::UtcNow
$startMono = [System.Diagnostics.Stopwatch]::GetTimestamp()
$samples = @(Get-Counter '\GPU Engine(*)\Utilization Percentage' -SampleInterval 1 -MaxSamples 3 | ForEach-Object {
    [pscustomobject]@{ sample = $_; arrivalTicks = [System.Diagnostics.Stopwatch]::GetTimestamp() }
})
$endMono = [System.Diagnostics.Stopwatch]::GetTimestamp()
$endUtc = [DateTimeOffset]::UtcNow
$after = Get-AdapterIdentity
if ($samples.Count -ne 3) { throw 'Expected three counter samples.' }
if ($before.uuid -ne $after.uuid -or $before.pci -ne $after.pci -or $before.luid -ne $after.luid) {
    throw 'Adapter identity changed during sampling.'
}
$pattern = '^pid_(\d+)_luid_' + [regex]::Escape($before.luid) + '_phys_(\d+)_eng_(\d+)_engtype_(.+)$'
$previous = $null
$records = @()
foreach ($observation in $samples) {
    $sample = $observation.sample
    $current = [System.Collections.Generic.HashSet[string]]::new([StringComparer]::OrdinalIgnoreCase)
    $owned = @()
    foreach ($counter in $sample.CounterSamples) {
        $name = $counter.InstanceName
        if ($name -match $pattern) {
            $processId = [int64]$Matches[1]
            $physical = [int]$Matches[2]
            $engine = [int]$Matches[3]
            $kind = $Matches[4]
            if ($physical -ne $before.physical) { continue }
            if (-not $current.Add($name)) { throw 'Duplicate selected-adapter counter instance.' }
            if ($processId -eq $OwnedPid) {
                $owned += [pscustomobject]@{ instance = $name; physical = $physical; engine = $engine; kind = $kind; status = [uint32]$counter.Status; value = [double]$counter.CookedValue }
            }
        } elseif ($name -like "*luid_$($before.luid)*") {
            throw 'Unrecognized selected-adapter instance identity.'
        }
    }
    if ($current.Count -eq 0) { throw 'No selected-adapter instances.' }
    $added = $null; $removed = $null
    if ($null -ne $previous) {
        $added = @($current | Where-Object { -not $previous.Contains($_) }).Count
        $removed = @($previous | Where-Object { -not $current.Contains($_) }).Count
    }
    $records += [pscustomobject]@{ utc = $sample.Timestamp.ToUniversalTime().ToString('o'); arrivalTicks = $observation.arrivalTicks; selectedCount = $current.Count; added = $added; removed = $removed; owned = $owned }
    $previous = $current
}
[pscustomobject]@{
    identity = $before
    queryStartUtc = $startUtc.ToString('o')
    queryEndUtc = $endUtc.ToString('o')
    queryStartTicks = $startMono
    queryEndTicks = $endMono
    tickFrequency = [System.Diagnostics.Stopwatch]::Frequency
    samples = $records
} | ConvertTo-Json -Depth 7 -Compress
