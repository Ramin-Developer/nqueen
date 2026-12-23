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
    [InlineData(19)]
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

    [Theory]
    [InlineData(2)]
    [InlineData(5)]
    [InlineData(7)]
    [InlineData(19)]
    public void CountUnique_MatchesKnownCountsAcrossTaskShares(int depth)
    {
        using var context = Context.Create(builder => builder.CPU());
        using var accelerator = context.CreateCPUAccelerator(0);
        foreach (var (n, expected) in new[] { (4, 1L), (5, 2L), (6, 1L), (7, 6L), (8, 12L), (9, 46L), (10, 92L) })
        {
            foreach (int gpuPercent in new[] { 0, 50, 100 })
            {
                var (count, _, _) = GpuSymmetryCounter.Count(accelerator, n, depth, gpuPercent, unique: true);
                Assert.True(count == expected,
                    $"Unique N={n}, depth={depth}, GPU share={gpuPercent}%: expected {expected}, got {count}.");
            }
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void CudaCounter_ValidatesArgumentsAndCancellationBeforeDeviceInitialization(bool unique)
    {
        Func<int, Action<double>?, CancellationToken, ulong> count = unique
            ? new CudaUniqueCounter().Count
            : new CudaAllCounter().Count;
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();

        Assert.Throws<ArgumentOutOfRangeException>(() => count(3, null, default));
        Assert.Throws<ArgumentOutOfRangeException>(() => count(22, null, default));
        Assert.Throws<OperationCanceledException>(() => count(21, null, cancellation.Token));
    }

    [Theory]
    [InlineData(false, 92L)]
    [InlineData(true, 12L)]
    public void Count_WithSmallBatches_ReportsEachBatchAndPreservesResult(bool unique, long expected)
    {
        using var context = Context.Create(builder => builder.CPU());
        using var accelerator = context.CreateCPUAccelerator(0);
        List<TimeSpan> durations = [];
        List<double> progress = [];
        var (count, tasks, _) = GpuSymmetryCounter.Count(
            accelerator, 8, 5, reportProgress: progress.Add, unique: unique,
            batchSize: 10, reportBatchTime: durations.Add);

        count.ShouldBe(expected);
        durations.Count.ShouldBe((tasks + 9) / 10);
        durations.Count.ShouldBeGreaterThan(1);
        durations.ShouldAllBe(duration => duration >= TimeSpan.Zero);
        progress.Count.ShouldBe(durations.Count);
        progress[^1].ShouldBe(99.0);
    }

    [Fact]
    public void CountWithBoundaries_ReportsPreparedThenSynchronizedDispatchWindow()
    {
        using var context = Context.Create(builder => builder.CPU());
        using var accelerator = context.CreateCPUAccelerator(0);
        List<string> boundaries = [];
        int taskCount = 0;
        int gpuTaskCount = 0;
        int batchSize = 0;

        var (count, _, _) = GpuSymmetryCounter.CountWithBoundaries(
            accelerator, 8, 5,
            (tasks, gpuTasks, batch) =>
            {
                boundaries.Add("prepared");
                taskCount = tasks;
                gpuTaskCount = gpuTasks;
                batchSize = batch;
            },
            () => boundaries.Add("dispatch-started"),
            () => boundaries.Add("dispatch-completed"),
            batchSize: 10);

        count.ShouldBe(92);
        taskCount.ShouldBeGreaterThan(0);
        gpuTaskCount.ShouldBe(taskCount);
        batchSize.ShouldBe(10);
        boundaries.ShouldBe(["prepared", "dispatch-started", "dispatch-completed"]);
    }

    [Fact]
    public void Count_StopsWhenCancellationIsRequestedAfterBatch()
    {
        using var context = Context.Create(builder => builder.CPU());
        using var accelerator = context.CreateCPUAccelerator(0);
        using var cancellation = new CancellationTokenSource();
        int progressCalls = 0;
        int batchCalls = 0;
        Assert.Throws<OperationCanceledException>(() => GpuSymmetryCounter.Count(
            accelerator, 8, 5, 100,
            _ => { progressCalls++; cancellation.Cancel(); }, batchSize: 10,
            reportBatchTime: _ => batchCalls++, cancellation: cancellation.Token));
        progressCalls.ShouldBe(1);
        batchCalls.ShouldBe(1);
    }

    [Fact]
    public void Count_RejectsInvalidInputs()
    {
        using var context = Context.Create(builder => builder.CPU());
        using var accelerator = context.CreateCPUAccelerator(0);
        Assert.Throws<ArgumentNullException>(() => GpuSymmetryCounter.Count(null!, 8, 5));
        Assert.Throws<ArgumentOutOfRangeException>(() => GpuSymmetryCounter.Count(accelerator, 3, 5));
        Assert.Throws<ArgumentOutOfRangeException>(() => GpuSymmetryCounter.Count(accelerator, 22, 5));
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();
        Assert.Throws<OperationCanceledException>(() => GpuSymmetryCounter.Count(accelerator, 21, 5, cancellation: cancellation.Token));
        Assert.Throws<ArgumentOutOfRangeException>(() => GpuSymmetryCounter.Count(accelerator, 8, 1));
        Assert.Throws<ArgumentOutOfRangeException>(() => GpuSymmetryCounter.Count(accelerator, 8, 20));
        Assert.Throws<ArgumentOutOfRangeException>(() => GpuSymmetryCounter.Count(accelerator, 8, 5, -1));
        Assert.Throws<ArgumentOutOfRangeException>(() => GpuSymmetryCounter.Count(accelerator, 8, 5, 101));
        Assert.Throws<ArgumentOutOfRangeException>(() => GpuSymmetryCounter.Count(accelerator, 8, 5, batchSize: 0));
        Assert.Throws<ArgumentOutOfRangeException>(() => GpuSymmetryCounter.Count(accelerator, 8, 5, batchSize: -1));
    }
}
