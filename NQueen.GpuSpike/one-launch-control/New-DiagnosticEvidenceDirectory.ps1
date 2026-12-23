#Requires -Version 7
[CmdletBinding()]
param(
    [Parameter(Mandatory)]
    [string] $Path
)

$ErrorActionPreference = 'Stop'
if (-not [OperatingSystem]::IsWindows()) { throw 'Windows is required.' }
if (-not [IO.Path]::IsPathFullyQualified($Path)) { throw 'An absolute directory path is required.' }
$target = [IO.Path]::GetFullPath($Path)
$parent = [IO.Path]::GetDirectoryName($target)
if (-not $parent -or -not [IO.Directory]::Exists($parent)) { throw 'The parent directory must exist.' }

$identity = [Security.Principal.WindowsIdentity]::GetCurrent()
try {
    if (-not $identity.User) { throw 'The current user SID is unavailable.' }
    $sid = $identity.User.Value
}
finally { $identity.Dispose() }

$security = [Security.AccessControl.DirectorySecurity]::new()
$security.SetSecurityDescriptorSddlForm("O:${sid}D:P(A;OICI;FA;;;$sid)(A;OICI;FA;;;SY)")
$descriptor = $security.GetSecurityDescriptorBinaryForm()

Add-Type -TypeDefinition @'
using System;
using System.ComponentModel;
using System.Runtime.InteropServices;

public static class NQueenEvidenceDirectoryNative
{
    [StructLayout(LayoutKind.Sequential)]
    private struct SecurityAttributes
    {
        public int Length;
        public IntPtr SecurityDescriptor;
        [MarshalAs(UnmanagedType.Bool)] public bool InheritHandle;
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CreateDirectoryW(string path, ref SecurityAttributes attributes);

    public static void Create(string path, byte[] descriptor)
    {
        GCHandle pinned = GCHandle.Alloc(descriptor, GCHandleType.Pinned);
        try
        {
            var attributes = new SecurityAttributes {
                Length = Marshal.SizeOf<SecurityAttributes>(),
                SecurityDescriptor = pinned.AddrOfPinnedObject(),
                InheritHandle = false
            };
            if (!CreateDirectoryW(path, ref attributes))
                throw new Win32Exception(Marshal.GetLastWin32Error(), "Cannot create diagnostic evidence directory.");
        }
        finally { pinned.Free(); }
    }
}
'@

[NQueenEvidenceDirectoryNative]::Create($target, $descriptor)
$actual = Get-Acl -LiteralPath $target
$owner = $actual.GetOwner([Security.Principal.SecurityIdentifier]).Value
$rules = @($actual.GetAccessRules($true, $true, [Security.Principal.SecurityIdentifier]))
$expectedSids = @($sid, 'S-1-5-18') | Sort-Object -Unique
$actualSids = @($rules | ForEach-Object { $_.IdentityReference.Value }) | Sort-Object -Unique
if (-not $actual.AreAccessRulesProtected -or $owner -ne $sid -or
    $rules.Count -ne $expectedSids.Count -or (Compare-Object $actualSids $expectedSids) -or
    @($rules | Where-Object {
        $_.IsInherited -or $_.AccessControlType -ne 'Allow' -or
        ($_.FileSystemRights -band [Security.AccessControl.FileSystemRights]::FullControl) -ne [Security.AccessControl.FileSystemRights]::FullControl -or
        ($_.InheritanceFlags -band [Security.AccessControl.InheritanceFlags]'ContainerInherit, ObjectInherit') -ne [Security.AccessControl.InheritanceFlags]'ContainerInherit, ObjectInherit'
    }).Count -ne 0) {
    throw 'Directory was created but its access policy could not be verified; do not use it for evidence.'
}
Write-Output $target
