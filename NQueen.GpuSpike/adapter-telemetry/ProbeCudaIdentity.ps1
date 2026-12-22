#Requires -Version 7
$ErrorActionPreference = 'Stop'
Add-Type -TypeDefinition (Get-Content -Raw (Join-Path $PSScriptRoot 'ReadOnlyDxgiAdapters.cs.txt'))
. (Join-Path $PSScriptRoot 'GetAdapterIdentity.ps1')
Get-AdapterIdentity | ConvertTo-Json -Compress
