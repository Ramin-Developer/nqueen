using ILGPU;
using ILGPU.Runtime;
using ILGPU.Runtime.Cuda;
using NQueen.Domain.Settings;

namespace NQueen.Gpu;

internal static class CudaCounter
{
    public static ulong Count(int boardSize, Action<double>? reportProgress, bool unique, CancellationToken cancellation)
    {
        if (boardSize is < 4 or > BoardSettings.MaxGpuCountBoardSize)
            throw new ArgumentOutOfRangeException(nameof(boardSize));
        cancellation.ThrowIfCancellationRequested();
        using var context = Context.Create(builder => builder.Cuda());
        var device = context.GetPreferredDevice(preferCPU: false);
        if (device.AcceleratorType != AcceleratorType.Cuda)
            throw new InvalidOperationException("No NVIDIA CUDA device is available. Select CPU or install a compatible NVIDIA driver.");
        using var accelerator = device.CreateAccelerator(context);
        return checked((ulong)GpuSymmetryCounter.Count(accelerator, boardSize, 6, 100, reportProgress, unique, cancellation: cancellation).Count);
    }
}
