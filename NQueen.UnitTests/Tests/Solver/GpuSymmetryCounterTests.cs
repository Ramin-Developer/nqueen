using ILGPU;
using ILGPU.Runtime.CPU;
using NQueen.Gpu;

namespace NQueen.UnitTests.Tests.Solver;

[Trait("Category", "Solver")]
public class GpuSymmetryCounterTests
{
    [Theory]
    [InlineData(2)]
    [InlineData(5)]
    [InlineData(7)]
    public void Count_MatchesKnownCountsAcrossTaskShares(int depth)
    {
        using var context = Context.Create(builder => builder.CPU());
        using var accelerator = context.CreateCPUAccelerator(0);
        foreach (var (n, expected) in new[] { (4, 2L), (8, 92L), (10, 724L) })
        {
            foreach (int gpuPercent in new[] { 0, 25, 50, 95, 100 })
            {
                var (Count, TaskCount, PrefixGenerationTime) = GpuSymmetryCounter.Count(accelerator, n, depth, gpuPercent);
                Assert.True(Count == expected,
                    $"N={n}, depth={depth}, GPU share={gpuPercent}%: expected {expected}, got {Count}.");
            }
        }
    }

    [Fact]
    public void Count_StopsWhenCancellationIsRequestedAfterBatch()
    {
        using var context = Context.Create(builder => builder.CPU());
        using var accelerator = context.CreateCPUAccelerator(0);
        using var cancellation = new CancellationTokenSource();
        int progressCalls = 0;
        Assert.Throws<OperationCanceledException>(() => GpuSymmetryCounter.Count(
            accelerator, 8, 5, 100,
            _ => { progressCalls++; cancellation.Cancel(); }, cancellation.Token));
        progressCalls.ShouldBe(1);
    }

    [Fact]
    public void Count_RejectsInvalidInputs()
    {
        using var context = Context.Create(builder => builder.CPU());
        using var accelerator = context.CreateCPUAccelerator(0);
        Assert.Throws<ArgumentNullException>(() => GpuSymmetryCounter.Count(null!, 8, 5));
        Assert.Throws<ArgumentOutOfRangeException>(() => GpuSymmetryCounter.Count(accelerator, 3, 5));
        Assert.Throws<ArgumentOutOfRangeException>(() => GpuSymmetryCounter.Count(accelerator, 21, 5));
        Assert.Throws<ArgumentOutOfRangeException>(() => GpuSymmetryCounter.Count(accelerator, 8, 1));
        Assert.Throws<ArgumentOutOfRangeException>(() => GpuSymmetryCounter.Count(accelerator, 8, 20));
        Assert.Throws<ArgumentOutOfRangeException>(() => GpuSymmetryCounter.Count(accelerator, 8, 5, -1));
        Assert.Throws<ArgumentOutOfRangeException>(() => GpuSymmetryCounter.Count(accelerator, 8, 5, 101));
    }
}
