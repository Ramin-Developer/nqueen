using ILGPU;
using ILGPU.Runtime;
using ILGPU.Runtime.Cuda;

namespace NQueen.GpuSpike.OneLaunchControl;

internal sealed class CudaOneLaunchHost
{
    internal uint[] Run() => throw new InvalidOperationException(
        "CUDA diagnostic is locked pending completion, review and explicit risk acceptance.");

    private static uint[] RunCore(Func<AdapterIdentityObservation> observeAdapter, CancellationToken cancellation)
    {
        if (IsLocked())
            throw new InvalidOperationException("CUDA diagnostic prototype is locked.");

        cancellation.ThrowIfCancellationRequested();
        AdapterIdentityObservation before = observeAdapter();
        cancellation.ThrowIfCancellationRequested();

        using var context = Context.Create(builder => builder.Cuda());
        if (context.GetPreferredDevice(preferCPU: false) is not CudaDevice device ||
            !string.Equals(device.Name, "NVIDIA GeForce RTX 4060", StringComparison.Ordinal))
            throw new InvalidOperationException("The selected CUDA device is not the expected RTX 4060.");

        SelectedCudaIdentity selectedBefore = SelectedCudaIdentityReader.Read(device);
        AdapterIdentityComparison.Verify(before, selectedBefore, selectedBefore, before);
        cancellation.ThrowIfCancellationRequested();

        using var accelerator = device.CreateAccelerator(context);
        uint[] initial = [.. Enumerable.Repeat(OneLaunchKernel.Sentinel, OneLaunchKernel.GroupSize)];
        using var output = accelerator.Allocate1D(initial);
        var kernel = accelerator.LoadStreamKernel<ArrayView<uint>>(OneLaunchKernel.Write);
        cancellation.ThrowIfCancellationRequested();

        kernel(new KernelConfig(1, OneLaunchKernel.GroupSize), output.View);
        accelerator.Synchronize();
        cancellation.ThrowIfCancellationRequested();
        uint[] values = output.GetAsArray1D();
        cancellation.ThrowIfCancellationRequested();
        CpuOneLaunchHost.VerifyReadback(values);

        SelectedCudaIdentity selectedAfter = SelectedCudaIdentityReader.Read(device);
        AdapterIdentityObservation after = observeAdapter();
        AdapterIdentityComparison.Verify(before, selectedBefore, selectedAfter, after);
        cancellation.ThrowIfCancellationRequested();
        return values;
    }

    private static bool IsLocked() => true;
}
