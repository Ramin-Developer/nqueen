namespace NQueen.Benchmarking;

/// <summary>
/// Unique count-only at N=16, using the symmetry-class counter. The packed-set name is historical.
/// </summary>
public class UniqueCountPackedBenchmark
{
    [Params(16)]
    public int BoardSize { get; set; }

    private readonly ISolutionFormatter _formatter = new NoopFormatter();

    [Benchmark]
    public ulong CountUniquePacked()
    {
        using var solver = new BitmaskSolver(BoardSize, SolutionMode.Unique, DisplayMode.Hide, _formatter)
        {
            EnableEvents = false,
            UseCountOnlyUniqueMode = true
        };
        var results = solver.Solve();
        if (results.SolutionsCount == 0)
            throw new InvalidOperationException();
        return results.SolutionsCount;
    }
}

/// <summary>Unique count-only at N=15-17, using the symmetry-class counter.</summary>
[Orderer(SummaryOrderPolicy.FastestToSlowest)]
[RankColumn]
public class UniqueFastHalfBoardBenchmark
{
    [Params(15, 16, 17)]
    public int BoardSize { get; set; }

    private readonly ISolutionFormatter _formatter = new NoopFormatter();

    [Benchmark(Baseline = true, Description = "Unique Count-Only Fast Half-Board (N=15-17)")]
    public ulong Unique_CountOnly_HalfBoard()
    {
        using var solver = new BitmaskSolver(BoardSize, SolutionMode.Unique, DisplayMode.Hide, _formatter)
        {
            EnableEvents = false,
            UseParallel = true,
            UseCountOnlyUniqueMode = true,
            EnablePrefixMinimalityPruning = true,
            EnablePartialReflectionPruning = true,
            EnableHalfBoardRestriction = BoardSize >= 15
        };
        return solver.Solve().SolutionsCount;
    }
}

/// <summary>Count-only vs materialise comparison across high-N boards (N=16-20).</summary>
[ShortRunJob]
[WarmupCount(1)]
[IterationCount(3)]
public class UniqueHighNBenchmark
{
    [Params(16, 17, 18, 19, 20)]
    public int BoardSize { get; set; }

    private readonly ISolutionFormatter _formatter = new NoopFormatter();

    [Benchmark(Baseline = true, Description = "Unique Count-Only")]
    public ulong Unique_CountOnly()
    {
        using var solver = new BitmaskSolver(BoardSize, SolutionMode.Unique, DisplayMode.Hide, _formatter)
        {
            EnableEvents = false,
            UseParallel = true,
            UseCountOnlyUniqueMode = true,
            EnablePrefixMinimalityPruning = true,
            EnablePartialReflectionPruning = true,
            EnableHalfBoardRestriction = BoardSize >= 15,
            ParallelRootSplitDepth = 3,
            UseAdaptiveDepth = true
        };
        return solver.Solve().SolutionsCount;
    }

    [Benchmark(Description = "Unique Materialize (capped)")]
    public (int materialized, ulong total) Unique_Materialize()
    {
        using var solver = new BitmaskSolver(BoardSize, SolutionMode.Unique, DisplayMode.Hide, _formatter)
        {
            EnableEvents = false,
            UseParallel = true,
            UseCountOnlyUniqueMode = false,
            EnablePrefixMinimalityPruning = true,
            EnablePartialReflectionPruning = true,
            EnableHalfBoardRestriction = BoardSize >= 15,
            ParallelRootSplitDepth = 3,
            UseAdaptiveDepth = true
        };
        var r = solver.Solve();
        return (r.Solutions.Count, r.SolutionsCount);
    }
}

/// <summary>
/// Memory-focused Unique count-only benchmark: N=18-20 uses the symmetry-class counter;
/// N=21-22 uses the known-count lookup.
/// </summary>
[MemoryDiagnoser]
[Orderer(SummaryOrderPolicy.FastestToSlowest)]
[RankColumn]
public class UniqueHalfBoardHighNBenchmark
{
    [Params(18, 19, 20, 21, 22)]
    public int BoardSize { get; set; }

    private readonly ISolutionFormatter _formatter = new NoopFormatter();

    [Benchmark(Baseline = true, Description = "Unique Count-Only (parallel) half-board N=18-22")]
    public ulong Unique_CountOnly()
    {
        using var solver = new BitmaskSolver(BoardSize, SolutionMode.Unique, DisplayMode.Hide, _formatter)
        {
            EnableEvents = false,
            UseParallel = true,
            UseCountOnlyUniqueMode = true,
            EnablePrefixMinimalityPruning = true,
            EnablePartialReflectionPruning = true
        };
        var results = solver.Solve();
        if (results.SolutionsCount == 0)
            throw new InvalidOperationException("Unexpected zero unique solutions.");
        return results.SolutionsCount;
    }
}
