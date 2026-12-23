#Requires -Version 7
function Get-AdapterIdentity {
    $nvidiaSmi = Join-Path ([Environment]::GetFolderPath([Environment+SpecialFolder]::System)) 'nvidia-smi.exe'
    if (-not (Test-Path -LiteralPath $nvidiaSmi -PathType Leaf)) { throw 'Fixed system NVIDIA metadata executable is missing.' }
    $gpu = @(& $nvidiaSmi --query-gpu=index,name,uuid,pci.bus_id,pci.device_id --format=csv,noheader)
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
