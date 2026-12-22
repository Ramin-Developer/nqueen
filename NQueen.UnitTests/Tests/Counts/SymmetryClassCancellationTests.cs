namespace NQueen.UnitTests.Tests.Counts;

[Trait("Category", "Counts")]
public class SymmetryClassCancellationTests
{
    [Theory]
    [InlineData(SolutionMode.All, 92UL)]
    [InlineData(SolutionMode.Unique, 12UL)]
    public async Task PreCanceledCountOnlyN18_ReturnsNoSolutions_AndDoesNotAffectNextRun(SolutionMode mode, ulong expectedNextCount)
    {
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();
        using var solver = new BitmaskSolver(new SolutionFormatter())
        {
            EnableEvents = false,
            UseParallel = true,
            UseCountOnlyAllMode = mode == SolutionMode.All,
            UseCountOnlyUniqueMode = mode == SolutionMode.Unique
        };
        var context = new SimulationContext(18, mode, DisplayMode.Hide, Cancellation: cancellation.Token);

        var result = await solver.GetSimResultsAsync(context);

        result.SolutionsCount.ShouldBe(0UL);
        result.Solutions.ShouldBeEmpty();

        var next = await solver.GetSimResultsAsync(new SimulationContext(8, mode, DisplayMode.Hide));
        next.SolutionsCount.ShouldBe(expectedNextCount);
        next.Solutions.ShouldBeEmpty();
    }
}
