using System.Buffers.Binary;
using System.Runtime.InteropServices;
using ILGPU.Runtime.Cuda;

namespace NQueen.GpuSpike.OneLaunchControl;

internal readonly record struct SelectedCudaIdentity(Guid Uuid, ulong Luid, uint NodeMask);

internal interface ICudaIdentityApi
{
    int GetDeviceCount(out int count);
    int GetDevice(out int device, int ordinal);
    int GetUuid(byte[] uuid, int device);
    int GetLuid(byte[] luid, out uint nodeMask, int device);
}

internal static class SelectedCudaIdentityReader
{
    internal static SelectedCudaIdentity Read(CudaDevice device)
    {
        ArgumentNullException.ThrowIfNull(device);
        return Read(device.DeviceId, new NativeCudaIdentityApi());
    }

    internal static SelectedCudaIdentity Read(int selectedDevice, ICudaIdentityApi api)
    {
        ArgumentNullException.ThrowIfNull(api);
        ArgumentOutOfRangeException.ThrowIfNegative(selectedDevice);
        Check(api.GetDeviceCount(out int count), "cuDeviceGetCount");
        if (count != 1)
            throw new InvalidOperationException("Expected exactly one visible CUDA device.");
        Check(api.GetDevice(out int device, 0), "cuDeviceGet");
        if (device != selectedDevice)
            throw new InvalidOperationException("Selected ILGPU and CUDA device handles differ.");

        byte[] uuid = new byte[16];
        byte[] luid = new byte[8];
        Check(api.GetUuid(uuid, selectedDevice), "cuDeviceGetUuid");
        Check(api.GetLuid(luid, out uint nodeMask, selectedDevice), "cuDeviceGetLuid");
        var identity = new SelectedCudaIdentity(new Guid(uuid, bigEndian: true),
            BinaryPrimitives.ReadUInt64LittleEndian(luid), nodeMask);
        if (identity.Uuid == Guid.Empty || identity.Luid == 0 || identity.NodeMask == 0)
            throw new InvalidOperationException("CUDA returned a nil UUID, zero LUID or empty node mask.");
        return identity;
    }

    private static void Check(int status, string function)
    {
        if (status != 0)
            throw new InvalidOperationException($"{function} failed with CUDA status {status}.");
    }

    private sealed class NativeCudaIdentityApi : ICudaIdentityApi
    {
        public int GetDeviceCount(out int count) => cuDeviceGetCount(out count);
        public int GetDevice(out int device, int ordinal) => cuDeviceGet(out device, ordinal);
        public int GetUuid(byte[] uuid, int device) => cuDeviceGetUuid(uuid, device);
        public int GetLuid(byte[] luid, out uint nodeMask, int device) => cuDeviceGetLuid(luid, out nodeMask, device);

        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        [DllImport("nvcuda.dll", ExactSpelling = true)]
        private static extern int cuDeviceGetCount(out int count);

        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        [DllImport("nvcuda.dll", ExactSpelling = true)]
        private static extern int cuDeviceGet(out int device, int ordinal);

        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        [DllImport("nvcuda.dll", ExactSpelling = true)]
        private static extern int cuDeviceGetUuid([Out] byte[] uuid, int device);

        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        [DllImport("nvcuda.dll", ExactSpelling = true)]
        private static extern int cuDeviceGetLuid([Out] byte[] luid, out uint nodeMask, int device);
    }
}
