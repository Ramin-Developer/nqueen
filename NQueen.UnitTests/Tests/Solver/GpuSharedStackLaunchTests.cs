using ILGPU;
using ILGPU.Runtime;
using ILGPU.Runtime.CPU;
using ILGPU.Runtime.Cuda;
using NQueen.Gpu;
using System.Reflection;

namespace NQueen.UnitTests.Tests.Solver;

[Trait("Category", "Solver")]
public class GpuSharedStackLaunchTests
{
    private const int GroupSize = 128;
    private static readonly ulong[] s_unwrittenOutput = [ulong.MaxValue];
    private static readonly int[] s_singleTaskMap = [0];

    [Theory]
    [InlineData("NVIDIA GeForce RTX 4060", AcceleratorType.Cuda, 32)]
    [InlineData("NVIDIA GeForce RTX 4060 Laptop GPU", AcceleratorType.Cuda, 128)]
    [InlineData("NVIDIA GeForce RTX 4060 Ti", AcceleratorType.Cuda, 128)]
    [InlineData("NVIDIA GeForce RTX 4070", AcceleratorType.Cuda, 128)]
    [InlineData("NVIDIA GeForce RTX 4060", AcceleratorType.CPU, 128)]
    public void SharedGroupSize_UsesMeasuredConfigurationOnlyForVerifiedDevice(
        string acceleratorName, AcceleratorType acceleratorType, int expectedGroupSize) =>
        GpuSymmetryCounter.GetSharedGroupSize(acceleratorName, acceleratorType).ShouldBe(expectedGroupSize);

    [Theory]
    [InlineData(AcceleratorType.Cuda, 32, 32, 32, 5375, false)]
    [InlineData(AcceleratorType.Cuda, 32, 32, 32, 5376, true)]
    [InlineData(AcceleratorType.Cuda, 128, 128, 128, 10751, false)]
    [InlineData(AcceleratorType.Cuda, 128, 128, 128, 10752, true)]
    [InlineData(AcceleratorType.Cuda, 32, 31, 32, 5376, false)]
    [InlineData(AcceleratorType.Cuda, 32, 32, 31, 5376, false)]
    [InlineData(AcceleratorType.Cuda, 128, 127, 128, 10752, false)]
    [InlineData(AcceleratorType.Cuda, 128, 128, 127, 10752, false)]
    [InlineData(AcceleratorType.CPU, 32, 32, 32, 5376, false)]
    [InlineData(AcceleratorType.CPU, 128, 128, 128, 10752, false)]
    public void SharedKernelGuard_RequiresCudaAndSufficientResources(
        AcceleratorType type, int groupSize, int maxThreads, int maxGroupX, int sharedBytes, bool expected) =>
        GpuSymmetryCounter.CanUseSharedKernel(type, groupSize, maxThreads, maxGroupX, sharedBytes).ShouldBe(expected);

    [Theory]
    [InlineData(false, 724L, 5375)]
    [InlineData(true, 92L, 5375)]
    [InlineData(false, 724L, 5376)]
    [InlineData(true, 92L, 5376)]
    [InlineData(false, 724L, 10751)]
    [InlineData(true, 92L, 10751)]
    [InlineData(false, 724L, 10752)]
    [InlineData(true, 92L, 10752)]
    public void Counter_SimulatedSharedMemoryLimitRoutesAndCounts(bool unique, long expected, int sharedBytes)
    {
        using var context = CreateContext();
        using var accelerator = CreateAccelerator(context);
        if (Environment.GetEnvironmentVariable("NQUEEN_TEST_CUDA") == "1")
            accelerator.AcceleratorType.ShouldBe(AcceleratorType.Cuda);
        int groupSize = GpuSymmetryCounter.GetSharedGroupSize(accelerator.Name, accelerator.AcceleratorType);
        bool expectedShared = GpuSymmetryCounter.CanUseSharedKernel(accelerator.AcceleratorType, groupSize,
            accelerator.MaxNumThreadsPerGroup, accelerator.MaxGroupSize.X,
            Math.Min(sharedBytes, accelerator.MaxSharedMemoryPerGroup));
        List<bool> selections = [];
        var (count, tasks, _) = GpuSymmetryCounter.CountWithSharedMemoryLimitForTesting(
            accelerator, 10, 5, unique, sharedBytes, selections.Add);
        selections.ShouldBe([expectedShared]);
        count.ShouldBe(expected);
        tasks.ShouldBeGreaterThan(0);
        if (accelerator.AcceleratorType == AcceleratorType.Cuda &&
            accelerator.Name == "NVIDIA GeForce RTX 4060")
            expectedShared.ShouldBe(sharedBytes >= 5376);
    }

    [Theory]
    [InlineData(false, 724L)]
    [InlineData(true, 92L)]
    public void Counter_ZeroGpuShareUsesCpuOnly(bool unique, long expected)
    {
        using var context = Context.Create(builder => builder.CPU(new CPUDevice(32, 4, 1)));
        using var accelerator = context.CreateCPUAccelerator(0);
        List<double> progress = [];
        List<TimeSpan> batches = [];
        var (count, tasks, _) = GpuSymmetryCounter.Count(accelerator, 10, 5, 0,
            reportProgress: progress.Add, unique: unique, reportBatchTime: batches.Add);
        count.ShouldBe(expected);
        tasks.ShouldBeGreaterThan(0);
        progress.ShouldBeEmpty();
        batches.ShouldBeEmpty();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void LocalKernel_OnlyProcessesRequestedMixedMappedTasks(bool unique)
    {
        const int n = 10, depth = 5, offset = 3, batchLength = 129;
        using var context = CreateContext();
        using var accelerator = CreateAccelerator(context);
        if (Environment.GetEnvironmentVariable("NQUEEN_TEST_CUDA") == "1")
            accelerator.AcceleratorType.ShouldBe(AcceleratorType.Cuda);
        var tasks = GpuTaskSetTestHelper.CreateTasks(n, depth);
        int count = tasks.Metadata.Length / 5;
        ulong[] cpuCounts = [.. Enumerable.Range(0, count).Select(i => CountCpuTask(i, n, depth, tasks, unique))];
        int[] corner = [.. Enumerable.Range(0, count).Where(i => tasks.Metadata[i * 5] != 0)
            .OrderByDescending(i => cpuCounts[i]).ThenByDescending(i => i)];
        int[] noncorner = [.. Enumerable.Range(0, count).Where(i => tasks.Metadata[i * 5] == 0)
            .OrderByDescending(i => cpuCounts[i]).ThenByDescending(i => i)];
        int[] map = [.. Enumerable.Range(0, Math.Max(corner.Length, noncorner.Length))
            .SelectMany(i => new[] { i < corner.Length ? corner[i] : -1, i < noncorner.Length ? noncorner[i] : -1 })
            .Where(i => i >= 0)];
        count.ShouldBeGreaterThan(offset + batchLength);
        int[] selected = map[offset..(offset + batchLength)];
        selected.ShouldContain(i => tasks.Metadata[i * 5] != 0);
        selected.ShouldContain(i => tasks.Metadata[i * 5] == 0);
        ulong[] initial = [.. Enumerable.Repeat(ulong.MaxValue, count)];
        ulong[] expected = (ulong[])initial.Clone();
        foreach (int i in selected)
            expected[i] = cpuCounts[i];
        Assert.True(selected.Any(i => tasks.Metadata[i * 5] != 0 && expected[i] > 0));
        Assert.True(selected.Any(i => tasks.Metadata[i * 5] == 0 && expected[i] > 0));

        using var metadata = accelerator.Allocate1D(tasks.Metadata);
        using var states = accelerator.Allocate1D(tasks.States);
        using var boards = accelerator.Allocate1D(tasks.Boards);
        using var taskMap = accelerator.Allocate1D(map);
        using var output = accelerator.Allocate1D(initial);
        var method = typeof(GpuSymmetryCounter).GetMethod("CountKernel", BindingFlags.NonPublic | BindingFlags.Static)!;
        var action = method.CreateDelegate<Action<Index1D, ArrayView<uint>, ArrayView<ulong>, ArrayView<uint>, ArrayView<int>, ArrayView<ulong>, int, uint, int, int, int, int>>();
        var kernel = accelerator.LoadAutoGroupedKernel(action);
        kernel(accelerator.DefaultStream, batchLength, metadata.View, states.View, boards.View,
            taskMap.View, output.View, n, (1u << n) - 1u, depth, offset, count, unique ? 1 : 0);
        accelerator.Synchronize();
        output.GetAsArray1D().ShouldBe(expected);
    }

    [Theory]
    [InlineData(32, 1, false, 5)]
    [InlineData(32, 31, true, 5)]
    [InlineData(32, 32, false, 5)]
    [InlineData(32, 33, true, 5)]
    [InlineData(32, 25, false, 2)]
    [InlineData(32, 25, true, 2)]
    [InlineData(32, 33, false, 8)]
    [InlineData(32, 33, true, 8)]
    [InlineData(32, 1, false, 9)]
    [InlineData(32, 1, true, 9)]
    [InlineData(128, 1, false, 5)]
    [InlineData(128, 127, true, 5)]
    [InlineData(128, 128, false, 5)]
    [InlineData(128, 129, true, 5)]
    public void SharedKernel_OnlyProcessesRequestedMappedTasks(int groupSize, int batchLength, bool unique, int depth)
    {
        const int n = 10, offset = 3;
        using var context = CreateContext();
        using var accelerator = CreateAccelerator(context);
        var tasks = GpuTaskSetTestHelper.CreateTasks(n, depth);
        int count = tasks.Metadata.Length / 5;
        count.ShouldBeGreaterThanOrEqualTo(offset + batchLength);
        int[] map = [.. Enumerable.Range(0, count).Reverse()];
        ulong[] initial = [.. Enumerable.Repeat(ulong.MaxValue, count)];
        using var metadata = accelerator.Allocate1D(tasks.Metadata);
        using var states = accelerator.Allocate1D(tasks.States);
        using var boards = accelerator.Allocate1D(tasks.Boards);
        using var taskMap = accelerator.Allocate1D(map);
        using var output = accelerator.Allocate1D(initial);
        var kernel = LoadSharedKernel(accelerator, groupSize);
        var stackMemory = groupSize == 32
            ? SharedMemoryConfig.RequestDynamic<uint>(Math.Max(1, n - 1 - depth) * groupSize)
            : default;
        kernel(new KernelConfig((batchLength - 1) / groupSize + 1, groupSize, stackMemory),
            metadata.View, states.View, boards.View, taskMap.View, output.View,
            n, (1u << n) - 1u, depth, offset, count, unique ? 1 : 0, batchLength);
        accelerator.Synchronize();
        ulong[] actual = output.GetAsArray1D();
        var expected = (ulong[])initial.Clone();
        for (int i = offset; i < offset + batchLength; i++)
            expected[map[i]] = CountCpuTask(map[i], n, depth, tasks, unique);
        actual.ShouldBe(expected);
    }

    [Theory]
    [InlineData(32, false, 8UL)]
    [InlineData(32, true, 1UL)]
    [InlineData(128, false, 8UL)]
    [InlineData(128, true, 1UL)]
    public void SharedKernel_HandlesN21DeepPrefix(int groupSize, bool unique, ulong expected)
    {
        const int n = 21, depth = 19;
        int[] columns = [0, 2, 4, 1, 3, 8, 10, 14, 20, 17, 19, 16, 18, 6, 11, 9, 7, 5, 13, 15, 12];
        uint[] prefix = new uint[n];
        ulong occupied = 0, down = 0, up = 0;
        for (int row = 0; row < depth; row++)
        {
            uint bit = 1u << columns[row];
            prefix[row] = bit;
            occupied |= bit;
            down |= (ulong)bit << row;
            up |= (ulong)bit << (n - 1 - row);
        }
        var tasks = new GpuTaskData([1u, 2u, 2u, 0u, 0u], [occupied, down, up], prefix);
        CountCpuTask(0, n, depth, tasks, unique).ShouldBe(expected);
        using var context = CreateContext();
        using var accelerator = CreateAccelerator(context);
        using var metadata = accelerator.Allocate1D(tasks.Metadata);
        using var states = accelerator.Allocate1D(tasks.States);
        using var boards = accelerator.Allocate1D(tasks.Boards);
        using var taskMap = accelerator.Allocate1D(s_singleTaskMap);
        using var output = accelerator.Allocate1D(s_unwrittenOutput);
        var kernel = LoadSharedKernel(accelerator, groupSize, tailStack: false);
        kernel(new KernelConfig(1, groupSize), metadata.View, states.View, boards.View,
            taskMap.View, output.View, n, (1u << n) - 1u, depth, 0, 1, unique ? 1 : 0, 1);
        accelerator.Synchronize();
        output.GetAsArray1D()[0].ShouldBe(expected);
    }

    [Theory]
    [InlineData(false, 724L)]
    [InlineData(true, 92L)]
    public void Counter_PreservesMixedSharesAndProgress(bool unique, long expected)
    {
        using var context = CreateContext();
        using var accelerator = CreateAccelerator(context);
        foreach (int share in new[] { 25, 50, 95, 100 })
        {
            List<double> progress = [];
            List<TimeSpan> batches = [];
            var (count, _, _) = GpuSymmetryCounter.Count(accelerator, 10, 5, share,
                reportProgress: progress.Add, unique: unique, batchSize: 129, reportBatchTime: batches.Add);
            count.ShouldBe(expected);
            batches.Count.ShouldBeGreaterThan(1);
            if (share == 100)
            {
                progress.Count.ShouldBe(batches.Count);
                progress[^1].ShouldBe(99.0);
            }
            else progress.ShouldBeEmpty();
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Counter_CancelsAfterFirstSynchronizedBatch(bool unique)
    {
        using var context = CreateContext();
        using var accelerator = CreateAccelerator(context);
        using var cancellation = new CancellationTokenSource();
        int batches = 0, progress = 0;
        Assert.Throws<OperationCanceledException>(() => GpuSymmetryCounter.Count(
            accelerator, 10, 5, 100, _ => progress++, unique: unique, batchSize: 129,
            reportBatchTime: _ => { batches++; cancellation.Cancel(); }, cancellation: cancellation.Token));
        batches.ShouldBe(1);
        progress.ShouldBe(0);
    }

    private static Context CreateContext() => Environment.GetEnvironmentVariable("NQUEEN_TEST_CUDA") == "1"
        ? Context.Create(builder => builder.Cuda()) : Context.Create(builder => builder.CPU(new CPUDevice(32, 4, 1)));

    private static Accelerator CreateAccelerator(Context context) => Environment.GetEnvironmentVariable("NQUEEN_TEST_CUDA") == "1"
        ? context.GetPreferredDevice(preferCPU: false).CreateAccelerator(context) : context.CreateCPUAccelerator(0);

    private static Action<KernelConfig, ArrayView<uint>, ArrayView<ulong>, ArrayView<uint>, ArrayView<int>, ArrayView<ulong>, int, uint, int, int, int, int, int> LoadSharedKernel(Accelerator accelerator, int groupSize, bool tailStack = true)
    {
        string kernelName = groupSize == 32
            ? tailStack ? "CountTailSharedKernelRtx4060" : "CountSharedKernelRtx4060"
            : "CountSharedKernel";
        var method = typeof(GpuSymmetryCounter).GetMethod(kernelName, BindingFlags.NonPublic | BindingFlags.Static)!;
        var action = method.CreateDelegate<Action<ArrayView<uint>, ArrayView<ulong>, ArrayView<uint>, ArrayView<int>, ArrayView<ulong>, int, uint, int, int, int, int, int>>();
        return accelerator.LoadStreamKernel(action);
    }

    private static ulong CountCpuTask(int index, int n, int depth, GpuTaskData tasks, bool unique)
    {
        var method = typeof(GpuSymmetryCounter).GetMethod("CountCpuTask", BindingFlags.NonPublic | BindingFlags.Static)!;
        return (ulong)method.Invoke(null, [index, n, depth, tasks.Metadata, tasks.States, tasks.Boards, new uint[21], new uint[21], unique])!;
    }
}
