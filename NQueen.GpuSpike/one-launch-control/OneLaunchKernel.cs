using ILGPU;

namespace NQueen.GpuSpike.OneLaunchControl;

internal static class OneLaunchKernel
{
    internal const int GroupSize = 32;
    internal const uint Sentinel = 0xDEADBEEF;

    internal static void Write(ArrayView<uint> output)
    {
        int lane = Group.IdxX;
        output[lane] = (uint)(3 * lane + 7);
    }
}
