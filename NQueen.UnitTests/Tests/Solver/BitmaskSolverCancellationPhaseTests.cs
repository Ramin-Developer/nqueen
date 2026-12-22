namespace NQueen.UnitTests.Tests.Solver;

[Trait("Category", "Solver")]
public class BitmaskSolverCancellationPhaseTests
{
    [Theory]
    [InlineData(SolutionMode.All)]
    [InlineData(SolutionMode.Unique)]
    public async Task Visualization_CancelOnFirstPlacement_DoesNotStartFinalCountOrReportCompletion(SolutionMode mode)
    {
        using var cancellation = new CancellationTokenSource();
        using var solver = new BitmaskSolver(new SolutionFormatter());
        List<double> progressAfterCancel = [];
        int placements = 0;
        var writer = new CallbackChannelWriter<QueenPlacedInfo>(_ =>
        {
            if (++placements == 1)
                cancellation.Cancel();
        });
        var context = new SimulationContext(8, mode, DisplayMode.Visualize,
            OnProgress: new SynchronousProgress<ProgressInfo>(info =>
            {
                if (cancellation.IsCancellationRequested)
                    progressAfterCancel.Add(info.Percent);
            }),
            Cancellation: cancellation.Token, OnQueenPlaced: writer);

        var result = await solver.GetSimResultsAsync(context);

        placements.ShouldBeGreaterThan(0);
        result.SolutionsCount.ShouldBe(0UL);
        result.Solutions.ShouldBeEmpty();
        progressAfterCancel.ShouldNotContain(100.0);
    }

    [Theory]
    [InlineData(SolutionMode.All)]
    [InlineData(SolutionMode.Unique)]
    public async Task Visualization_CancelOnFirstSolution_PreservesInferredSample(SolutionMode mode)
    {
        using var cancellation = new CancellationTokenSource();
        using var solver = new BitmaskSolver(new SolutionFormatter());
        List<double> progressAfterCancel = [];
        int found = 0;
        var context = new SimulationContext(8, mode, DisplayMode.Visualize,
            OnProgress: new SynchronousProgress<ProgressInfo>(info =>
            {
                if (cancellation.IsCancellationRequested)
                    progressAfterCancel.Add(info.Percent);
            }),
            Cancellation: cancellation.Token,
            OnSolutionFound: new SynchronousProgress<SolutionFoundInfo>(_ =>
            {
                found++;
                cancellation.Cancel();
            }));

        var result = await solver.GetSimResultsAsync(context);

        found.ShouldBe(1);
        result.Solutions.ShouldHaveSingleItem();
        result.SolutionsCount.ShouldBe(1UL);
        result.IsTotalInferred.ShouldBeTrue();
        progressAfterCancel.ShouldNotContain(100.0);
    }

    [Theory]
    [InlineData(SolutionMode.All, 5)]
    [InlineData(SolutionMode.All, 8)]
    [InlineData(SolutionMode.Unique, 16)]
    public async Task Materialize_CancelOnFirstSolution_PreservesSampleWithoutFinalCount(SolutionMode mode, int boardSize)
    {
        using var cancellation = new CancellationTokenSource();
        using var solver = new BitmaskSolver(new SolutionFormatter());
        List<double> progressAfterCancel = [];
        int found = 0;
        var context = new SimulationContext(boardSize, mode, DisplayMode.Hide,
            OnProgress: new SynchronousProgress<ProgressInfo>(info =>
            {
                if (cancellation.IsCancellationRequested)
                    progressAfterCancel.Add(info.Percent);
            }),
            Cancellation: cancellation.Token,
            OnSolutionFound: new SynchronousProgress<SolutionFoundInfo>(_ =>
            {
                found++;
                cancellation.Cancel();
            }));

        var result = await solver.GetSimResultsAsync(context);

        found.ShouldBe(1);
        result.Solutions.ShouldHaveSingleItem();
        result.SolutionsCount.ShouldBe(1UL);
        result.IsTotalInferred.ShouldBeTrue();
        progressAfterCancel.ShouldNotContain(100.0);
    }

    [Theory]
    [InlineData(SolutionMode.All, DisplayMode.Hide, 10UL)]
    [InlineData(SolutionMode.All, DisplayMode.Visualize, 10UL)]
    [InlineData(SolutionMode.Unique, DisplayMode.Hide, 2UL)]
    [InlineData(SolutionMode.Unique, DisplayMode.Visualize, 2UL)]
    public async Task CompletedRun_ReturnsExactCountAndCompletionProgress(SolutionMode mode, DisplayMode display, ulong expected)
    {
        using var solver = new BitmaskSolver(new SolutionFormatter());
        List<double> progress = [];
        var context = new SimulationContext(5, mode, display,
            OnProgress: new SynchronousProgress<ProgressInfo>(info => progress.Add(info.Percent)));

        var result = await solver.GetSimResultsAsync(context);

        result.SolutionsCount.ShouldBe(expected);
        result.IsTotalInferred.ShouldBeFalse();
        progress.ShouldContain(100.0);
    }
}
