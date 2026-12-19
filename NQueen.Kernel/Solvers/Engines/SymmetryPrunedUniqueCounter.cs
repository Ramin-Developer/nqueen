namespace NQueen.Kernel.Solvers.Engines;

public static class SymmetryPrunedUniqueCounter
{
    public static ulong Count(int boardSize, int cap, Action<int[]>? onMaterialized = null,
        bool prefixMinimality = false, bool reflectionPruning = false)
    {
        if (boardSize <= 0) return 0UL;
        int N = boardSize;
        ulong maskAll = (N == 64) ? ulong.MaxValue : ((1UL << N) - 1UL);
        var totalCount = 0UL;
        var materializedQueue = (onMaterialized != null && cap > 0) ? new ConcurrentQueue<int[]>() : null;

        // Capture flags as locals before Parallel.ForEach starts so that a concurrent
        // Configure() call on the global SearchOptimizations statics cannot corrupt
        // in-flight pruning decisions for this invocation.
        bool localPrefixMinimality = prefixMinimality;
        bool localReflectionPruning = reflectionPruning;

        int pruneDepthGate = int.MaxValue;
        if (localPrefixMinimality || localReflectionPruning)
        {
            if (N >= SimulationSettings.PruneDepthGateThresholdN) pruneDepthGate = 1;
            else if (N >= 16) pruneDepthGate = 2;
        }
        Parallel.ForEach(Partitioner.Create(0, N), range =>
        {
            int[] rows = new int[N];
            Array.Fill(rows, -1);
            int[] scratch = new int[N * 8];
            int localMaterialized = 0;
            ulong localCount = 0UL;
            var localMaterializedList = (materializedQueue != null)
                ? new List<int[]>(Math.Min(cap, 128))
                : null;

            void DFS(int col, ulong cols, ulong d1, ulong d2)
            {
                if (col == N)
                {
                    if (SymmetryHelper.IsIdentityCanonical(rows, scratch))
                    {
                        localCount++;
                        if (localMaterializedList != null && localMaterialized < cap && onMaterialized != null)
                        {
                            var copy = new int[N];
                            Array.Copy(rows, copy, N);
                            localMaterializedList.Add(copy);
                            localMaterialized++;
                        }
                    }
                    return;
                }
                ulong avail = ~(cols | d1 | d2) & maskAll;
                while (avail != 0)
                {
                    ulong bit = avail & (ulong)-(long)avail;
                    avail ^= bit;
                    int r = BitOperations.TrailingZeroCount(bit);
                    rows[col] = r;
                    if (col >= pruneDepthGate && SearchHelpers.ShouldPrunePrefixFull(rows, col, N, localReflectionPruning)) { rows[col] = -1; continue; }
                    DFS(col + 1, cols | bit, (d1 | bit) << 1, (d2 | bit) >> 1);
                    rows[col] = -1;
                }
            }
            for (int rootRow = range.Item1; rootRow < range.Item2; rootRow++)
            {
                rows[0] = rootRow;
                ulong bit0 = 1UL << rootRow;
                DFS(1, bit0, bit0 << 1, bit0 >> 1);
            }
            Interlocked.Add(ref totalCount, localCount);
            if (localMaterializedList != null)
            {
                foreach (var sol in localMaterializedList)
                    materializedQueue!.Enqueue(sol);
            }
        });

        if (materializedQueue != null && onMaterialized != null)
        {
            int emitted = 0;
            while (emitted < cap && materializedQueue.TryDequeue(out var sol)) { onMaterialized(sol); emitted++; }
        }
        return totalCount;
    }
}
