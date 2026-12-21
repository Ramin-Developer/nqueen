#Requires -Version 7
param(
    [Parameter(Mandatory)][ValidateRange(1, 2147483647)][int]$OwnedPid
)
$ErrorActionPreference = 'Stop'
Add-Type -TypeDefinition (Get-Content -Raw (Join-Path $PSScriptRoot 'ReadOnlyDxgiAdapters.cs.txt'))

function Get-AdapterIdentity {
    $gpu = @(nvidia-smi.exe --query-gpu=index,name,uuid,pci.bus_id,pci.device_id --format=csv,noheader)
    if ($LASTEXITCODE -ne 0 -or $gpu.Count -ne 1) { throw 'Expected exactly one NVIDIA device.' }
    $fields = @($gpu[0] -split ',' | ForEach-Object { $_.Trim() })
    if ($fields.Count -ne 5 -or $fields[4] -notmatch '^0x([0-9a-fA-F]{4})([0-9a-fA-F]{4})$') {
        throw 'Invalid NVIDIA device identity.'
    }
    $device = $Matches[1].ToUpperInvariant()
    $vendor = $Matches[2].ToUpperInvariant()
    $matched = @([ReadOnlyDxgiAdapters]::List() | Where-Object {
        $_.Name -eq $fields[1] -and $_.VendorId -eq $vendor -and $_.DeviceId -eq $device -and $_.Flags -eq 0
    })
    if ($matched.Count -ne 1) { throw 'Ambiguous adapter identity.' }
    return [pscustomobject]@{ uuid = $fields[2]; pci = $fields[3]; luid = $matched[0].Luid; physical = 0 }
}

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
