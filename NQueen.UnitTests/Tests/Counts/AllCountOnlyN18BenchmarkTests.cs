using NQueen.Benchmarking;

namespace NQueen.UnitTests.Tests.Counts;

public class AllCountOnlyN18BenchmarkTests
{
    [Fact]
    [Trait("Category", "Counts")]
    [Trait("Speed", "Slow")]
    public void ValidateCount_DefaultConfiguration_MatchesCanonicalCount()
    {
        var benchmark = new AllCountOnlyN18Benchmark();

        benchmark.BoardSize.ShouldBe(18);
        benchmark.ValidateCount();
    }

    [Fact]
    public void ValidateCount_UnknownBoardSize_ThrowsBeforeSolving()
    {
        var benchmark = new AllCountOnlyN18Benchmark { BoardSize = 999 };

        var exception = Should.Throw<InvalidOperationException>(benchmark.ValidateCount);
        exception.Message.ShouldContain("No canonical All count is available for N=999");
    }
}
