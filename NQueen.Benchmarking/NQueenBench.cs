namespace NQueen.Benchmarking;

[MemoryDiagnoser]
[ThreadingDiagnoser]
public class NQueenBench
{
    public int BoardSize { get; set; } = 20;

    [Benchmark]
    public long CountOnly() => BitboardNQueenSolver.CountSolutions(BoardSize, parallel: true);
}
