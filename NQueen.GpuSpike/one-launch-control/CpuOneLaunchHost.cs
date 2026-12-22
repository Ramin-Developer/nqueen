using ILGPU;
using ILGPU.Runtime;
using ILGPU.Runtime.CPU;

namespace NQueen.GpuSpike.OneLaunchControl;

internal sealed class CpuOneLaunchHost
{
    private int _started;

    internal uint[] Run(CancellationToken cancellation = default)
    {
        if (Interlocked.Exchange(ref _started, 1) != 0)
            throw new InvalidOperationException("The CPU diagnostic host is single-use.");

        cancellation.ThrowIfCancellationRequested();
        using var context = Context.Create(builder => builder.CPU(new CPUDevice(32, 4, 1)));
        using var accelerator = context.CreateCPUAccelerator(0);
        uint[] initial = [.. Enumerable.Repeat(OneLaunchKernel.Sentinel, OneLaunchKernel.GroupSize)];
        using var output = accelerator.Allocate1D(initial);
        var kernel = accelerator.LoadStreamKernel<ArrayView<uint>>(OneLaunchKernel.Write);

        cancellation.ThrowIfCancellationRequested();
        kernel(new KernelConfig(1, OneLaunchKernel.GroupSize), output.View);
        accelerator.Synchronize();
        cancellation.ThrowIfCancellationRequested();

        uint[] values = output.GetAsArray1D();
        cancellation.ThrowIfCancellationRequested();
        VerifyReadback(values);
        return values;
    }

    internal static void VerifyReadback(ReadOnlySpan<uint> values)
    {
        if (values.Length != OneLaunchKernel.GroupSize)
            throw new InvalidOperationException("The CPU diagnostic readback has an unexpected length.");
        for (int lane = 0; lane < values.Length; lane++)
        {
            uint expected = (uint)(3 * lane + 7);
            if (values[lane] != expected)
                throw new InvalidOperationException($"The CPU diagnostic readback differs at lane {lane}.");
        }
    }
}
