#Requires -Version 7
$ErrorActionPreference = 'Stop'
if ($args.Count -ne 0) { throw 'Adapter observation takes no arguments.' }
Add-Type -TypeDefinition (Get-Content -Raw (Join-Path $PSScriptRoot 'ReadOnlyDxgiAdapters.cs.txt'))
. (Join-Path $PSScriptRoot 'GetAdapterIdentity.ps1')
Get-AdapterIdentity | ConvertTo-Json -Compress
