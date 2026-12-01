using Microsoft.VSDiagnostics;

namespace NQueen.Benchmarking;

/// <summary>
/// Measures Unique count-only through <c>BitmaskSolver</c> at N=16, 17, and 18.
/// These sizes use the parallel symmetry-class counter, as does N=15 in
/// <see cref="UniqueFastHalfBoardBenchmark"/>. The class and result label retain their
/// historical half-board names for compatibility. The job uses 3 warmups and 15 iterations.
/// </summary>
[SimpleJob(warmupCount: 3, iterationCount: 15)]
[CPUUsageDiagnoser]
public class UniqueFastHalfBoardEvenOddBenchmark
{
    [Params(16, 17, 18)]
    public int BoardSize { get; set; }

    [Benchmark(Description = "Unique Count-Only Fast Half-Board (N=16,17,18)")]
    public ulong Unique_CountOnly_HalfBoard()
    {
        using var solver = new BitmaskSolver(BoardSize, SolutionMode.Unique, DisplayMode.Hide, new NoopFormatter())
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
