using ILGPU;
using ILGPU.Runtime;
using NQueen.Domain.Settings;
using System.Diagnostics;

namespace NQueen.Gpu;

internal static class GpuSymmetryCounter
{
    private const int MaxN = BoardSettings.MaxGpuCountBoardSize;
    internal const int DefaultBatchSize = 32768;
    private const int SharedGroupSize = 128;
    private const int Rtx4060SharedGroupSize = 32;
    private const int MaxTailStackN = 20;

    internal static int GetSharedGroupSize(string acceleratorName, AcceleratorType acceleratorType) =>
        acceleratorType == AcceleratorType.Cuda &&
        string.Equals(acceleratorName, "NVIDIA GeForce RTX 4060", StringComparison.Ordinal)
            ? Rtx4060SharedGroupSize
            : SharedGroupSize;

    internal static bool CanUseSharedKernel(AcceleratorType acceleratorType, int sharedGroupSize,
        int maxThreadsPerGroup, int maxGroupSizeX, int maxSharedMemoryPerGroup) =>
        acceleratorType == AcceleratorType.Cuda &&
        maxThreadsPerGroup >= sharedGroupSize &&
        maxGroupSizeX >= sharedGroupSize &&
        maxSharedMemoryPerGroup >= MaxN * sharedGroupSize * sizeof(uint) *
            (sharedGroupSize == Rtx4060SharedGroupSize ? 2 : 1);

    public static (long Count, int TaskCount, TimeSpan PrefixGenerationTime) Count(
        Accelerator accelerator, int n, int splitDepth, int gpuPercent = 100,
        Action<double>? reportProgress = null, bool unique = false,
        int batchSize = DefaultBatchSize, Action<TimeSpan>? reportBatchTime = null,
        CancellationToken cancellation = default) =>
        CountCore(accelerator, n, splitDepth, gpuPercent, reportProgress, unique, batchSize,
            reportBatchTime, null, null, null, null, null, cancellation);

    internal static (long Count, int TaskCount, TimeSpan PrefixGenerationTime) CountWithBoundaries(
        Accelerator accelerator, int n, int splitDepth, Action<int, int, int> prepared,
        Action dispatchStarted, Action dispatchCompleted, Action<double>? reportProgress = null,
        bool unique = false, int batchSize = DefaultBatchSize, CancellationToken cancellation = default) =>
        CountCore(accelerator, n, splitDepth, 100, reportProgress, unique, batchSize,
            null, null, null, prepared, dispatchStarted, dispatchCompleted, cancellation);

    internal static (long Count, int TaskCount, TimeSpan PrefixGenerationTime) CountWithSharedMemoryLimitForTesting(
        Accelerator accelerator, int n, int splitDepth, bool unique, int maxSharedMemoryPerGroup,
        Action<bool> reportSharedKernel) =>
        CountCore(accelerator, n, splitDepth, 100, null, unique, DefaultBatchSize, null,
            maxSharedMemoryPerGroup, reportSharedKernel, null, null, null, default);

    private static (long Count, int TaskCount, TimeSpan PrefixGenerationTime) CountCore(
        Accelerator accelerator, int n, int splitDepth, int gpuPercent, Action<double>? reportProgress,
        bool unique, int batchSize, Action<TimeSpan>? reportBatchTime,
        int? maxSharedMemoryLimit, Action<bool>? reportSharedKernel,
        Action<int, int, int>? prepared, Action? dispatchStarted, Action? dispatchCompleted,
        CancellationToken cancellation)
    {
        ArgumentNullException.ThrowIfNull(accelerator);
        if (maxSharedMemoryLimit is < 0)
            throw new ArgumentOutOfRangeException(nameof(maxSharedMemoryLimit));
        if (n is < 4 or > MaxN)
            throw new ArgumentOutOfRangeException(nameof(n));
        if (splitDepth is < 2 or > 19)
            throw new ArgumentOutOfRangeException(nameof(splitDepth));
        if (gpuPercent is < 0 or > 100)
            throw new ArgumentOutOfRangeException(nameof(gpuPercent));
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(batchSize);

        cancellation.ThrowIfCancellationRequested();
        int depth = Math.Min(splitDepth, n - 1);
        var generationWatch = Stopwatch.StartNew();
        var tasks = new TaskSet(n, depth, cancellation);
        tasks.Generate();
        generationWatch.Stop();
        int taskCount = tasks.Metadata.Count / 5;
        if (taskCount == 0)
            return (0, 0, generationWatch.Elapsed);

        uint[] taskMetadata = [.. tasks.Metadata];
        ulong[] taskStates = [.. tasks.States];
        uint[] taskBoards = [.. tasks.Boards];
        bool[] gpuTasks = new bool[taskCount];
        List<int> gpuTaskIndices = [];
        for (int taskIndex = 0; taskIndex < taskCount; taskIndex++)
        {
            if ((taskIndex & 4095) == 0)
                cancellation.ThrowIfCancellationRequested();
            bool useGpu = gpuPercent == 100 ||
                (gpuPercent != 0 && (long)(taskIndex + 1) * gpuPercent / 100 > (long)taskIndex * gpuPercent / 100);
            gpuTasks[taskIndex] = useGpu;
            if (useGpu)
                gpuTaskIndices.Add(taskIndex);
        }

        ulong[] cpuPartialCounts = new ulong[taskCount];
        Task? cpuWork = gpuPercent == 100 ? null : Task.Run(() =>
            Parallel.For(
                0,
                taskCount,
                () => new CpuTaskState(),
                (taskIndex, _, state) =>
                {
                    if (!gpuTasks[taskIndex])
                        cpuPartialCounts[taskIndex] = CountCpuTask(taskIndex, n, depth, taskMetadata, taskStates, taskBoards, state.Board, state.Stack, unique);
                    return state;
                },
                _ => { }));

        ulong gpuTotal = 0;
        if (gpuTaskIndices.Count > 0)
        {
            using var metadata = accelerator.Allocate1D(taskMetadata);
            using var states = accelerator.Allocate1D(taskStates);
            using var boards = accelerator.Allocate1D(taskBoards);
            using var taskMap = accelerator.Allocate1D([.. gpuTaskIndices]);
            using var output = accelerator.Allocate1D<ulong>(taskCount);
            output.MemSetToZero();

            Action<int, int> launch;
            int sharedGroupSize = GetSharedGroupSize(accelerator.Name, accelerator.AcceleratorType);
            int sharedMemory = Math.Min(accelerator.MaxSharedMemoryPerGroup,
                maxSharedMemoryLimit ?? accelerator.MaxSharedMemoryPerGroup);
            bool useSharedKernel = CanUseSharedKernel(accelerator.AcceleratorType, sharedGroupSize,
                accelerator.MaxNumThreadsPerGroup, accelerator.MaxGroupSize.X, sharedMemory);
            reportSharedKernel?.Invoke(useSharedKernel);
            if (useSharedKernel)
            {
                if (sharedGroupSize == Rtx4060SharedGroupSize)
                {
                    // N=21 retains the measured static-stack path pending separate validation.
                    bool useTailStack = n <= MaxTailStackN;
                    var kernel = accelerator.LoadStreamKernel<
                        ArrayView<uint>, ArrayView<ulong>, ArrayView<uint>, ArrayView<int>, ArrayView<ulong>, int, uint, int, int, int, int, int>(
                            useTailStack ? CountTailSharedKernelRtx4060 : CountSharedKernelRtx4060);
                    var stackMemory = useTailStack
                        ? SharedMemoryConfig.RequestDynamic<uint>(Math.Max(1, n - 1 - depth) * sharedGroupSize)
                        : default;
                    launch = (length, offset) => kernel(
                        new KernelConfig((length - 1) / sharedGroupSize + 1, sharedGroupSize, stackMemory),
                        metadata.View, states.View, boards.View, taskMap.View, output.View, n, (1u << n) - 1u, depth, offset, taskCount, unique ? 1 : 0, length);
                }
                else
                {
                    var kernel = accelerator.LoadStreamKernel<
                        ArrayView<uint>, ArrayView<ulong>, ArrayView<uint>, ArrayView<int>, ArrayView<ulong>, int, uint, int, int, int, int, int>(CountSharedKernel);
                    launch = (length, offset) => kernel(
                        new KernelConfig((length - 1) / sharedGroupSize + 1, sharedGroupSize),
                        metadata.View, states.View, boards.View, taskMap.View, output.View, n, (1u << n) - 1u, depth, offset, taskCount, unique ? 1 : 0, length);
                }
            }
            else
            {
                var kernel = accelerator.LoadAutoGroupedKernel<
                    Index1D, ArrayView<uint>, ArrayView<ulong>, ArrayView<uint>, ArrayView<int>, ArrayView<ulong>, int, uint, int, int, int, int>(CountKernel);
                launch = (length, offset) => kernel(accelerator.DefaultStream, length,
                    metadata.View, states.View, boards.View, taskMap.View, output.View, n, (1u << n) - 1u, depth, offset, taskCount, unique ? 1 : 0);
            }
            launch(1, 0);
            accelerator.Synchronize();
            prepared?.Invoke(taskCount, gpuTaskIndices.Count, batchSize);

            for (int offset = 0; offset < gpuTaskIndices.Count;)
            {
                cancellation.ThrowIfCancellationRequested();
                int batchLength = Math.Min(batchSize, gpuTaskIndices.Count - offset);
                if (offset == 0)
                    dispatchStarted?.Invoke();
                long start = reportBatchTime is null ? 0 : Stopwatch.GetTimestamp();
                launch(batchLength, offset);
                accelerator.Synchronize();
                if (reportBatchTime is not null)
                    reportBatchTime(Stopwatch.GetElapsedTime(start));
                offset += batchLength;
                if (offset == gpuTaskIndices.Count)
                    dispatchCompleted?.Invoke();
                cancellation.ThrowIfCancellationRequested();
                if (gpuPercent == 100)
                    reportProgress?.Invoke(99.0 * offset / gpuTaskIndices.Count);
            }

            ulong[] gpuPartialCounts = output.GetAsArray1D();
            foreach (ulong partial in gpuPartialCounts)
                gpuTotal += partial;
        }

        cpuWork?.GetAwaiter().GetResult();
        cancellation.ThrowIfCancellationRequested();
        ulong total = gpuTotal;
        foreach (ulong partial in cpuPartialCounts)
            total += partial;
        return (checked((long)total), taskCount, generationWatch.Elapsed);
    }

    private static ulong CountCpuTask(int taskIndex, int n, int depth, uint[] metadata, ulong[] states, uint[] prefixes, uint[] board, uint[] stack, bool unique)
    {
        int metadataBase = taskIndex * 5;
        int stateBase = taskIndex * 3;
        int prefixBase = taskIndex * depth;
        bool corner = metadata[metadataBase] != 0;
        int bound1 = (int)metadata[metadataBase + 1];
        int bound2 = (int)metadata[metadataBase + 2];
        uint lastMask = metadata[metadataBase + 3];
        uint endBit = metadata[metadataBase + 4];
        uint mask = (1u << n) - 1u;
        uint sideMask = (1u << (n - 1)) | 1u;
        uint topBit = 1u << (n - 1);
        int sizeE = n - 1;
        for (int row = 0; row < depth; row++)
            board[row] = prefixes[prefixBase + row];

        ulong columns = states[stateBase];
        ulong diagonalDown = states[stateBase + 1];
        ulong diagonalUp = states[stateBase + 2];
        ulong count = 0;
        int y = depth;
        uint available = GetAvailable(columns, diagonalDown, diagonalUp, y, sizeE, mask, corner, bound1, bound2, sideMask);
        while (true)
        {
            if (y == sizeE)
            {
                uint attacks = (uint)(diagonalDown >> y) | (uint)(diagonalUp >> (sizeE - y));
                uint leafBits = ~( (uint)columns | attacks ) & mask;
                if (corner)
                {
                    if (leafBits != 0)
                        count += unique ? 1ul : 8ul;
                }
                else if (leafBits != 0 && (leafBits & lastMask) == 0)
                {
                    board[y] = leafBits;
                    uint symmetryClass = (uint)Classify(board, sizeE, bound1, bound2, topBit, endBit);
                    count += unique ? (symmetryClass == 0 ? 0u : 1u) : symmetryClass;
                }

                if (y == depth)
                    break;
                y--;
                uint placed = board[y];
                columns ^= placed;
                diagonalDown ^= (ulong)placed << y;
                diagonalUp ^= (ulong)placed << (sizeE - y);
                available = stack[y];
                continue;
            }

            if (available == 0)
            {
                if (y == depth)
                    break;
                y--;
                uint placed = board[y];
                columns ^= placed;
                diagonalDown ^= (ulong)placed << y;
                diagonalUp ^= (ulong)placed << (sizeE - y);
                available = stack[y];
                continue;
            }

            uint bit = available & (0u - available);
            available &= available - 1;
            stack[y] = available;
            board[y] = bit;
            columns |= bit;
            diagonalDown |= (ulong)bit << y;
            diagonalUp |= (ulong)bit << (sizeE - y);
            y++;
            available = GetAvailable(columns, diagonalDown, diagonalUp, y, sizeE, mask, corner, bound1, bound2, sideMask);
        }

        return count;
    }

    private static void CountKernel(
        Index1D index, ArrayView<uint> metadata, ArrayView<ulong> states,
        ArrayView<uint> prefixes, ArrayView<int> taskIndices, ArrayView<ulong> output,
        int n, uint mask, int depth, int offset, int taskCount, int unique)
    {
        var stack = LocalMemory.Allocate1D<uint>(MaxN);
        var board = LocalMemory.Allocate1D<uint>(MaxN);
        CountKernelCore(index, metadata, states, prefixes, taskIndices, output, n, mask, depth, offset, taskCount, unique, stack, 1, 0, board, 1, 0);
    }

    private static void CountSharedKernel(
        ArrayView<uint> metadata, ArrayView<ulong> states, ArrayView<uint> prefixes,
        ArrayView<int> taskIndices, ArrayView<ulong> output, int n, uint mask,
        int depth, int offset, int taskCount, int unique, int batchLength)
    {
        var stack = SharedMemory.Allocate1D<uint>(MaxN * SharedGroupSize);
        var board = LocalMemory.Allocate1D<uint>(MaxN);
        int lane = Group.IdxX;
        int index = Grid.IdxX * SharedGroupSize + lane;
        if (index >= batchLength)
            return;
        CountKernelCore(index, metadata, states, prefixes, taskIndices, output, n, mask, depth, offset, taskCount, unique, stack, SharedGroupSize, lane, board, 1, 0);
    }

    private static void CountSharedKernelRtx4060(
        ArrayView<uint> metadata, ArrayView<ulong> states, ArrayView<uint> prefixes,
        ArrayView<int> taskIndices, ArrayView<ulong> output, int n, uint mask,
        int depth, int offset, int taskCount, int unique, int batchLength)
    {
        var stack = SharedMemory.Allocate1D<uint>(MaxN * Rtx4060SharedGroupSize);
        var board = SharedMemory.Allocate1D<uint>(MaxN * Rtx4060SharedGroupSize);
        int lane = Group.IdxX;
        int index = Grid.IdxX * Rtx4060SharedGroupSize + lane;
        if (index >= batchLength)
            return;
        CountKernelCore(index, metadata, states, prefixes, taskIndices, output, n, mask, depth, offset, taskCount, unique, stack, Rtx4060SharedGroupSize, lane, board, Rtx4060SharedGroupSize, lane);
    }

    private static void CountTailSharedKernelRtx4060(
        ArrayView<uint> metadata, ArrayView<ulong> states, ArrayView<uint> prefixes,
        ArrayView<int> taskIndices, ArrayView<ulong> output, int n, uint mask,
        int depth, int offset, int taskCount, int unique, int batchLength)
    {
        var stack = SharedMemory.GetDynamic<uint>();
        var board = SharedMemory.Allocate1D<uint>(MaxN * Rtx4060SharedGroupSize);
        int lane = Group.IdxX;
        int index = Grid.IdxX * Rtx4060SharedGroupSize + lane;
        if (index >= batchLength)
            return;
        CountKernelCore(index, metadata, states, prefixes, taskIndices, output, n, mask, depth, offset, taskCount, unique, stack, Rtx4060SharedGroupSize, lane, board, Rtx4060SharedGroupSize, lane, depth);
    }

    private static void CountKernelCore(
        Index1D index, ArrayView<uint> metadata, ArrayView<ulong> states,
        ArrayView<uint> prefixes, ArrayView<int> taskIndices, ArrayView<ulong> output,
        int n, uint mask, int depth, int offset, int taskCount, int unique,
        ArrayView<uint> stack, int stackStride, int stackLane,
        ArrayView<uint> board, int boardStride, int boardLane, int stackFirstRow = 0)
    {
        int localIndex = (int)index;
        int mappedIndex = localIndex + offset;
        if (mappedIndex >= taskIndices.Length)
            return;
        int taskIndex = taskIndices[mappedIndex];
        if (taskIndex >= taskCount)
            return;

        int metadataBase = taskIndex * 5;
        int stateBase = taskIndex * 3;
        int prefixBase = taskIndex * depth;
        bool corner = metadata[metadataBase] != 0;
        int bound1 = (int)metadata[metadataBase + 1];
        int bound2 = (int)metadata[metadataBase + 2];
        uint lastMask = metadata[metadataBase + 3];
        uint endBit = metadata[metadataBase + 4];
        uint sideMask = (1u << (n - 1)) | 1u;
        uint topBit = 1u << (n - 1);
        int sizeE = n - 1;

        for (int row = 0; row < depth; row++)
            board[row * boardStride + boardLane] = prefixes[prefixBase + row];

        ulong columns = states[stateBase];
        ulong diagonalDown = states[stateBase + 1];
        ulong diagonalUp = states[stateBase + 2];
        ulong count = 0;
        int y = depth;
        uint available = GetAvailable(columns, diagonalDown, diagonalUp, y, sizeE, mask, corner, bound1, bound2, sideMask);

        while (true)
        {
            if (y == sizeE)
            {
                uint attacks = (uint)(diagonalDown >> y) | (uint)(diagonalUp >> (sizeE - y));
                uint leafBits = ~( (uint)columns | attacks ) & mask;
                if (corner)
                {
                    if (leafBits != 0)
                        count += unique != 0 ? 1ul : 8ul;
                }
                else if (leafBits != 0 && (leafBits & lastMask) == 0)
                {
                    board[y * boardStride + boardLane] = leafBits;
                    uint symmetryClass = (uint)Classify(board, sizeE, bound1, bound2, topBit, endBit, boardStride, boardLane);
                    count += unique != 0 ? (symmetryClass == 0 ? 0u : 1u) : symmetryClass;
                }

                if (y == depth)
                    break;
                y--;
                uint placed = board[y * boardStride + boardLane];
                columns ^= placed;
                diagonalDown ^= (ulong)placed << y;
                diagonalUp ^= (ulong)placed << (sizeE - y);
                available = stack[(y - stackFirstRow) * stackStride + stackLane];
                continue;
            }

            if (available == 0)
            {
                if (y == depth)
                    break;
                y--;
                uint placed = board[y * boardStride + boardLane];
                columns ^= placed;
                diagonalDown ^= (ulong)placed << y;
                diagonalUp ^= (ulong)placed << (sizeE - y);
                available = stack[(y - stackFirstRow) * stackStride + stackLane];
                continue;
            }

            uint bit = available & (0u - available);
            available &= available - 1;
            stack[(y - stackFirstRow) * stackStride + stackLane] = available;
            board[y * boardStride + boardLane] = bit;
            columns |= bit;
            diagonalDown |= (ulong)bit << y;
            diagonalUp |= (ulong)bit << (sizeE - y);
            y++;
            available = GetAvailable(columns, diagonalDown, diagonalUp, y, sizeE, mask, corner, bound1, bound2, sideMask);
        }

        output[taskIndex] = count;
    }

    private static uint GetAvailable(ulong columns, ulong diagonalDown, ulong diagonalUp, int row, int sizeE, uint mask, bool corner, int bound1, int bound2, uint sideMask)
    {
        uint attacks = (uint)(diagonalDown >> row) | (uint)(diagonalUp >> (sizeE - row));
        uint available = ~((uint)columns | attacks) & mask;
        if (corner)
        {
            if (row < bound1)
                available &= ~2u;
        }
        else if (row < bound1)
        {
            available &= ~sideMask;
        }
        else if (row == bound2)
        {
            if (((uint)columns & sideMask) == 0)
                return 0;
            if (((uint)columns & sideMask) != sideMask)
                available &= sideMask;
        }
        return available;
    }

    private static int Classify(ArrayView<uint> board, int sizeE, int bound1, int bound2, uint topBit, uint endBit, int boardStride, int boardLane)
    {
        int own;
        int you;
        uint bit;
        uint ptr;

        if (board[bound2 * boardStride + boardLane] == 1u)
        {
            for (ptr = 2u, own = 1; own <= sizeE; own++, ptr <<= 1)
            {
                bit = 1u;
                for (you = sizeE; board[you * boardStride + boardLane] != ptr && board[own * boardStride + boardLane] >= bit; you--)
                    bit <<= 1;
                if (board[own * boardStride + boardLane] > bit)
                    return 0;
                if (board[own * boardStride + boardLane] < bit)
                    break;
            }
            if (own > sizeE)
                return 2;
        }

        if (board[sizeE * boardStride + boardLane] == endBit)
        {
            for (you = sizeE - 1, own = 1; own <= sizeE; own++, you--)
            {
                bit = 1u;
                for (ptr = topBit; ptr != board[you * boardStride + boardLane] && board[own * boardStride + boardLane] >= bit; ptr >>= 1)
                    bit <<= 1;
                if (board[own * boardStride + boardLane] > bit)
                    return 0;
                if (board[own * boardStride + boardLane] < bit)
                    break;
            }
            if (own > sizeE)
                return 4;
        }

        if (board[bound1 * boardStride + boardLane] == topBit)
        {
            for (ptr = topBit >> 1, own = 1; own <= sizeE; own++, ptr >>= 1)
            {
                bit = 1u;
                for (you = 0; board[you * boardStride + boardLane] != ptr && board[own * boardStride + boardLane] >= bit; you++)
                    bit <<= 1;
                if (board[own * boardStride + boardLane] > bit)
                    return 0;
                if (board[own * boardStride + boardLane] < bit)
                    break;
            }
        }

        return 8;
    }

    private static int Classify(uint[] board, int sizeE, int bound1, int bound2, uint topBit, uint endBit)
    {
        int own;
        int you;
        uint bit;
        uint ptr;

        if (board[bound2] == 1u)
        {
            for (ptr = 2u, own = 1; own <= sizeE; own++, ptr <<= 1)
            {
                bit = 1u;
                for (you = sizeE; board[you] != ptr && board[own] >= bit; you--)
                    bit <<= 1;
                if (board[own] > bit)
                    return 0;
                if (board[own] < bit)
                    break;
            }
            if (own > sizeE)
                return 2;
        }

        if (board[sizeE] == endBit)
        {
            for (you = sizeE - 1, own = 1; own <= sizeE; own++, you--)
            {
                bit = 1u;
                for (ptr = topBit; ptr != board[you] && board[own] >= bit; ptr >>= 1)
                    bit <<= 1;
                if (board[own] > bit)
                    return 0;
                if (board[own] < bit)
                    break;
            }
            if (own > sizeE)
                return 4;
        }

        if (board[bound1] == topBit)
        {
            for (ptr = topBit >> 1, own = 1; own <= sizeE; own++, ptr >>= 1)
            {
                bit = 1u;
                for (you = 0; board[you] != ptr && board[own] >= bit; you++)
                    bit <<= 1;
                if (board[own] > bit)
                    return 0;
                if (board[own] < bit)
                    break;
            }
        }

        return 8;
    }

    private sealed class CpuTaskState
    {
        public uint[] Board { get; } = new uint[MaxN];
        public uint[] Stack { get; } = new uint[MaxN];
    }

    private sealed class TaskSet(int n, int depth, CancellationToken cancellation)
    {
        private readonly int _sizeE = n - 1;
        private readonly uint _mask = (1u << n) - 1u;
        private readonly uint _topBit = 1u << (n - 1);
        private readonly uint[] _board = new uint[n];

        public List<uint> Metadata { get; } = [];
        public List<ulong> States { get; } = [];
        public List<uint> Boards { get; } = [];

        public void Generate()
        {
            for (int bound1 = 2; bound1 < _sizeE; bound1++)
            {
                uint bit = 1u << bound1;
                _board[0] = 1u;
                _board[1] = bit;
                Expand(true, bound1, bound1, 2, (2u | bit) << 1, 1u | bit, bit >> 1, 0, 0);
            }

            for (int bound1 = 1, bound2 = _sizeE - 1; bound1 < bound2; bound1++, bound2--)
            {
                uint sideMask = _topBit | 1u;
                uint lastMask = sideMask;
                uint endBit = _topBit >> 1;
                for (int i = 0; i < bound1 - 1; i++)
                {
                    lastMask |= (lastMask >> 1) | (lastMask << 1);
                    endBit >>= 1;
                }

                uint bit = 1u << bound1;
                _board[0] = bit;
                Expand(false, bound1, bound2, 1, bit << 1, bit, bit >> 1, lastMask, endBit);
            }
        }

        private void Expand(
            bool corner,
            int bound1,
            int bound2,
            int row,
            uint left,
            uint down,
            uint right,
            uint lastMask,
            uint endBit)
        {
            cancellation.ThrowIfCancellationRequested();
            if (row == depth)
            {
                Metadata.Add(corner ? 1u : 0u);
                Metadata.Add((uint)bound1);
                Metadata.Add((uint)bound2);
                Metadata.Add(lastMask);
                Metadata.Add(endBit);
                ulong columns = 0;
                ulong diagonalDown = 0;
                ulong diagonalUp = 0;
                for (int i = 0; i < depth; i++)
                {
                    ulong bit = _board[i];
                    columns |= bit;
                    diagonalDown |= bit << i;
                    diagonalUp |= bit << (_sizeE - i);
                }
                States.Add(columns);
                States.Add(diagonalDown);
                States.Add(diagonalUp);
                for (int i = 0; i < depth; i++)
                    Boards.Add(_board[i]);
                return;
            }

            uint bitmap = _mask & ~(left | down | right);
            uint sideMask = _topBit | 1u;
            if (corner)
            {
                if (row < bound1)
                    bitmap &= ~2u;
            }
            else if (row < bound1)
            {
                bitmap &= ~sideMask;
            }
            else if (row == bound2)
            {
                if ((down & sideMask) == 0)
                    return;
                if ((down & sideMask) != sideMask)
                    bitmap &= sideMask;
            }

            while (bitmap != 0)
            {
                uint bit = bitmap & (0u - bitmap);
                bitmap &= bitmap - 1;
                _board[row] = bit;
                Expand(corner, bound1, bound2, row + 1, (left | bit) << 1, down | bit, (right | bit) >> 1, lastMask, endBit);
            }
        }
    }
}
