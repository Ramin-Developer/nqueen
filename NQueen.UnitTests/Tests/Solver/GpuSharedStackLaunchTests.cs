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
    [InlineData("NVIDIA GeForce RTX 4060", AcceleratorType.Cuda, 64)]
    [InlineData("NVIDIA GeForce RTX 4060 Laptop GPU", AcceleratorType.Cuda, 128)]
    [InlineData("NVIDIA GeForce RTX 4060 Ti", AcceleratorType.Cuda, 128)]
    [InlineData("NVIDIA GeForce RTX 4070", AcceleratorType.Cuda, 128)]
    [InlineData("NVIDIA GeForce RTX 4060", AcceleratorType.CPU, 128)]
    public void SharedGroupSize_UsesMeasuredConfigurationOnlyForVerifiedDevice(
        string acceleratorName, AcceleratorType acceleratorType, int expectedGroupSize)
    {
        GpuSymmetryCounter.GetSharedGroupSize(acceleratorName, acceleratorType).ShouldBe(expectedGroupSize);
    }

    [Theory]
    [InlineData(64, 1, false)]
    [InlineData(64, 63, true)]
    [InlineData(64, 64, false)]
    [InlineData(64, 65, true)]
    [InlineData(128, 1, false)]
    [InlineData(128, 127, true)]
    [InlineData(128, 128, false)]
    [InlineData(128, 129, true)]
    public void SharedKernel_OnlyProcessesRequestedMappedTasks(int groupSize, int batchLength, bool unique)
    {
        const int n = 10, depth = 5, offset = 3;
        using var context = CreateContext();
        using var accelerator = CreateAccelerator(context);
        var tasks = GpuTaskSetTestHelper.CreateTasks(n, depth);
        int count = tasks.Metadata.Length / 5;
        int[] map = [.. Enumerable.Range(0, count).Reverse()];
        ulong[] initial = [.. Enumerable.Repeat(ulong.MaxValue, count)];
        using var metadata = accelerator.Allocate1D(tasks.Metadata);
        using var states = accelerator.Allocate1D(tasks.States);
        using var boards = accelerator.Allocate1D(tasks.Boards);
        using var taskMap = accelerator.Allocate1D(map);
        using var output = accelerator.Allocate1D(initial);
        var kernel = LoadSharedKernel(accelerator, groupSize);
        kernel(new KernelConfig((batchLength - 1) / groupSize + 1, groupSize),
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
    [InlineData(64, false, 8UL)]
    [InlineData(64, true, 1UL)]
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
        var kernel = LoadSharedKernel(accelerator, groupSize);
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

    [Fact]
    public void Counter_CancelsAfterFirstSynchronizedBatch()
    {
        using var context = CreateContext();
        using var accelerator = CreateAccelerator(context);
        using var cancellation = new CancellationTokenSource();
        int batches = 0, progress = 0;
        Assert.Throws<OperationCanceledException>(() => GpuSymmetryCounter.Count(
            accelerator, 10, 5, 100, _ => progress++, batchSize: 129,
            reportBatchTime: _ => { batches++; cancellation.Cancel(); }, cancellation: cancellation.Token));
        batches.ShouldBe(1);
        progress.ShouldBe(0);
    }

    private static Context CreateContext() => Environment.GetEnvironmentVariable("NQUEEN_TEST_CUDA") == "1"
        ? Context.Create(builder => builder.Cuda()) : Context.Create(builder => builder.CPU(new CPUDevice(32, 4, 1)));

    private static Accelerator CreateAccelerator(Context context) => Environment.GetEnvironmentVariable("NQUEEN_TEST_CUDA") == "1"
        ? context.GetPreferredDevice(preferCPU: false).CreateAccelerator(context) : context.CreateCPUAccelerator(0);

    private static Action<KernelConfig, ArrayView<uint>, ArrayView<ulong>, ArrayView<uint>, ArrayView<int>, ArrayView<ulong>, int, uint, int, int, int, int, int> LoadSharedKernel(Accelerator accelerator, int groupSize)
    {
        string kernelName = groupSize == 64 ? "CountSharedKernel64" : "CountSharedKernel";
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
