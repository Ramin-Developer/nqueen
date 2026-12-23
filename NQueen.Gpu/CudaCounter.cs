using ILGPU;
using ILGPU.Runtime;
using ILGPU.Runtime.Cuda;
using NQueen.Domain.Settings;

namespace NQueen.Gpu;

internal static class CudaCounter
{
    public static ulong Count(int boardSize, Action<double>? reportProgress, bool unique, CancellationToken cancellation) =>
        CountCore(boardSize, reportProgress, unique, cancellation, null, null, null, null);

    internal static ulong CountWithBoundaries(int boardSize, Action<double>? reportProgress, bool unique,
        CancellationToken cancellation, Action<CudaDevice> validateDevice,
        Action<CudaDevice, Accelerator, int, int, int> prepared, Action dispatchStarted,
        Action dispatchCompleted) =>
        CountCore(boardSize, reportProgress, unique, cancellation, validateDevice, prepared,
            dispatchStarted, dispatchCompleted);

    private static ulong CountCore(int boardSize, Action<double>? reportProgress, bool unique,
        CancellationToken cancellation, Action<CudaDevice>? validateDevice,
        Action<CudaDevice, Accelerator, int, int, int>? prepared, Action? dispatchStarted,
        Action? dispatchCompleted)
    {
        if (boardSize is < 4 or > BoardSettings.MaxGpuCountBoardSize)
            throw new ArgumentOutOfRangeException(nameof(boardSize));
        cancellation.ThrowIfCancellationRequested();
        using var context = Context.Create(builder => builder.Cuda());
        var device = context.GetPreferredDevice(preferCPU: false);
        if (device is not CudaDevice cudaDevice)
            throw new InvalidOperationException("No NVIDIA CUDA device is available. Select CPU or install a compatible NVIDIA driver.");
        if (prepared is not null && !string.Equals(cudaDevice.Name, "NVIDIA GeForce RTX 4060", StringComparison.Ordinal))
            throw new InvalidOperationException("The supervised solver requires the expected RTX 4060 before accelerator setup.");
        validateDevice?.Invoke(cudaDevice);
        using var accelerator = cudaDevice.CreateAccelerator(context);
        var count = prepared is null
            ? GpuSymmetryCounter.Count(accelerator, boardSize, 6, 100, reportProgress, unique, cancellation: cancellation).Count
            : GpuSymmetryCounter.CountWithBoundaries(accelerator, boardSize, 6,
                (taskCount, gpuTaskCount, batchSize) => prepared(cudaDevice, accelerator, taskCount, gpuTaskCount, batchSize),
                dispatchStarted!, dispatchCompleted!, reportProgress, unique, cancellation: cancellation).Count;
        return checked((ulong)count);
    }
}
