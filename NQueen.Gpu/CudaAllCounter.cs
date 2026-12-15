using ILGPU;
using ILGPU.Runtime;
using ILGPU.Runtime.Cuda;
using NQueen.Domain.Interfaces;

namespace NQueen.Gpu;

public sealed class CudaAllCounter : IGpuAllCounter
{
    public ulong Count(int boardSize, Action<double>? reportProgress, CancellationToken cancellation)
    {
        if (boardSize is < 4 or > 20)
            throw new ArgumentOutOfRangeException(nameof(boardSize));
        cancellation.ThrowIfCancellationRequested();
        using var context = Context.Create(builder => builder.Cuda());
        var device = context.GetPreferredDevice(preferCPU: false);
        if (device.AcceleratorType != AcceleratorType.Cuda)
            throw new InvalidOperationException("No NVIDIA CUDA device is available. Select CPU or install a compatible NVIDIA driver.");
        using var accelerator = device.CreateAccelerator(context);
        return checked((ulong)GpuSymmetryCounter.Count(accelerator, boardSize, 6, 100, reportProgress, cancellation).Count);
    }
}
