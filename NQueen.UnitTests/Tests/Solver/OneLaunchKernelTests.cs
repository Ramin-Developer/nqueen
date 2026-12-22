using ILGPU;
using ILGPU.Runtime;
using ILGPU.Runtime.CPU;
using NQueen.GpuSpike.OneLaunchControl;

namespace NQueen.UnitTests.Tests.Solver;

[Trait("Category", "Solver")]
public class OneLaunchKernelTests
{
    [Theory]
    [InlineData(32)]
    [InlineData(34)]
    public void Kernel_OneCpuGroup_WritesEveryExpectedLaneAndPreservesTrailingSentinels(int bufferLength)
    {
        OneLaunchKernel.GroupSize.ShouldBe(32);
        OneLaunchKernel.Sentinel.ShouldBe(0xDEADBEEFu);
        uint[] initial = [.. Enumerable.Repeat(0xDEADBEEFu, bufferLength)];
        using var context = Context.Create(builder => builder.CPU(new CPUDevice(32, 4, 1)));
        using var accelerator = context.CreateCPUAccelerator(0);
        accelerator.AcceleratorType.ShouldBe(AcceleratorType.CPU);
        using var output = accelerator.Allocate1D(initial);
        output.GetAsArray1D().ShouldBe(initial);

        var kernel = accelerator.LoadStreamKernel<ArrayView<uint>>(OneLaunchKernel.Write);
        kernel(new KernelConfig(1, 32), output.View);
        accelerator.Synchronize();

        uint[] expected = [.. Enumerable.Range(0, 32).Select(lane => (uint)(3 * lane + 7)),
                           .. Enumerable.Repeat(0xDEADBEEFu, bufferLength - 32)];
        output.GetAsArray1D().ShouldBe(expected);
    }
}
