#Requires -Version 7
$ErrorActionPreference = 'Stop'

Add-Type -TypeDefinition (Get-Content -Raw (Join-Path $PSScriptRoot 'ReadOnlyDxgiAdapters.cs.txt'))
$adapters = @([ReadOnlyDxgiAdapters]::List())
$gpu = @(nvidia-smi.exe --query-gpu=index,name,uuid,pci.bus_id,pci.device_id --format=csv,noheader)
if ($LASTEXITCODE -ne 0 -or $gpu.Count -ne 1) {
    throw 'Expected exactly one NVIDIA device and a successful nvidia-smi query.'
}
$fields = @($gpu[0] -split ',' | ForEach-Object { $_.Trim() })
if ($fields.Count -ne 5 -or $fields[4] -notmatch '^0x([0-9a-fA-F]{4})([0-9a-fA-F]{4})$') {
    throw 'Unexpected NVIDIA identity output.'
}
$deviceId = $Matches[1].ToUpperInvariant()
$vendorId = $Matches[2].ToUpperInvariant()
$selected = @($adapters | Where-Object { $_.Name -eq $fields[1] -and $_.VendorId -eq $vendorId -and $_.DeviceId -eq $deviceId -and $_.Flags -eq 0 })
if ($selected.Count -ne 1) {
    throw 'The DXGI to NVIDIA identity match is missing or ambiguous.'
}

Write-Output "DXGI: $($selected[0].Name), vendor=$vendorId, device=$deviceId, luid=$($selected[0].Luid)"
Write-Output "NVIDIA: index=$($fields[0]), uuid=$($fields[2]), pci=$($fields[3])"
$pattern = 'luid_' + [regex]::Escape($selected[0].Luid) + '_phys_(\d+)_eng_(\d+)_engtype_(.+)$'
$samples = @(Get-Counter '\GPU Engine(*)\Utilization Percentage' -SampleInterval 1 -MaxSamples 2)
if ($samples.Count -ne 2) { throw 'Expected two GPU Engine samples.' }
foreach ($sample in $samples) {
    $selectedSamples = @($sample.CounterSamples | Where-Object { $_.InstanceName -match $pattern })
    if ($selectedSamples.Count -eq 0) { throw 'No counter instances matched the selected adapter.' }
    $invalid = @($selectedSamples | Where-Object { $_.Status -ne 0 })
    $active = @($selectedSamples | Where-Object { $_.CookedValue -gt 0 })
    $types = @($selectedSamples | ForEach-Object { if ($_.InstanceName -match $pattern) { $Matches[3] } } | Sort-Object -Unique)
    [pscustomobject]@{
        Time = $sample.Timestamp.ToUniversalTime().ToString('o')
        SelectedInstances = $selectedSamples.Count
        InvalidStatus = $invalid.Count
        PositiveInstances = $active.Count
        EngineTypes = $types -join ', '
    }
}
Write-Output 'Diagnostic only: this observation does not establish CUDA coverage, attribution, idleness or GPU safety.'
