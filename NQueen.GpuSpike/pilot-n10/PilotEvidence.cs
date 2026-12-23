using System.Text.Json;
using NQueen.GpuSpike.OneLaunchControl;

internal static class PilotEvidence
{
    internal static void VerifyIdentity(SelectedCudaIdentity expected, SelectedCudaIdentity actual, Guid expectedUuid)
    {
        if (expectedUuid == Guid.Empty || expected.Uuid != expectedUuid || expected.Luid == 0 || expected.NodeMask == 0 || actual != expected)
            throw new InvalidOperationException("Selected CUDA identity is invalid or changed.");
    }

    internal static void WriteIdentity(string directory, SelectedCudaIdentity identity)
    {
        using var stream = new FileStream(Path.Combine(directory, "selected-device.json"), FileMode.CreateNew, FileAccess.Write);
        JsonSerializer.Serialize(stream, identity);
    }

    internal static void Capture<T>(string directory, string name, T[] expected, T[] actual) where T : unmanaged, IEquatable<T>
    {
        using (var stream = new FileStream(Path.Combine(directory, name + ".bin"), FileMode.CreateNew, FileAccess.Write))
            stream.Write(System.Runtime.InteropServices.MemoryMarshal.AsBytes(actual.AsSpan()));
        if (!expected.AsSpan().SequenceEqual(actual))
            throw new InvalidOperationException("Device input readback mismatch: " + name);
    }
}
