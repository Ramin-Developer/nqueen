namespace NQueen.UnitTests.Tests.Solver;

[Collection("SolverBackend")]
[Trait("Category", "Solver")]
public class BitmaskSolverRunContextTests
{
    [Fact]
    public async Task DirectSolveAfterCanceledRunDoesNotInheritCancellation()
    {
        using var solver = new BitmaskSolver(new SolutionFormatter());
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();

        var canceled = await solver.GetSimResultsAsync(new SimulationContext(
            6, SolutionMode.Single, DisplayMode.Visualize, Cancellation: cancellation.Token));
        var result = solver.Solve();

        canceled.SolutionsCount.ShouldBe(0UL);
        result.SolutionsCount.ShouldBe(1UL);
        result.Solutions.ShouldHaveSingleItem().QueenPositions.Length.ShouldBe(6);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task DirectSolveAfterAsyncRunDoesNotReuseCallbacksOrPauseGate(bool failFirst)
    {
        using var solver = new BitmaskSolver(new SolutionFormatter());
        using var pauseGate = new ManualResetEventSlim(true);
        var writes = 0;
        var solutions = 0;
        var progress = 0;
        var writer = new CallbackChannelWriter<QueenPlacedInfo>(_ =>
        {
            Interlocked.Increment(ref writes);
            if (failFirst)
                throw new InvalidOperationException("Test callback failure");
        });
        var solutionSink = new SynchronousProgress<SolutionFoundInfo>(_ => Interlocked.Increment(ref solutions));
        var progressSink = new SynchronousProgress<ProgressInfo>(_ => Interlocked.Increment(ref progress));
        var context = new SimulationContext(6, SolutionMode.Single, DisplayMode.Visualize,
            OnProgress: progressSink, OnSolutionFound: solutionSink, OnQueenPlaced: writer, PauseGate: pauseGate);

        if (failFirst)
            (await Should.ThrowAsync<InvalidOperationException>(() => solver.GetSimResultsAsync(context))).Message
                .ShouldBe("Test callback failure");
        else
            (await solver.GetSimResultsAsync(context)).SolutionsCount.ShouldBe(1UL);

        writes.ShouldBeGreaterThan(0);
        if (!failFirst)
            solutions.ShouldBe(1);
        var writesAfterFirst = writes;
        var solutionsAfterFirst = solutions;
        var progressAfterFirst = progress;
        pauseGate.Reset();
        pauseGate.Dispose();

        var result = solver.Solve();

        result.SolutionsCount.ShouldBe(1UL);
        result.Solutions.ShouldHaveSingleItem().QueenPositions.Length.ShouldBe(6);
        writes.ShouldBe(writesAfterFirst);
        solutions.ShouldBe(solutionsAfterFirst);
        progress.ShouldBe(progressAfterFirst);
    }
}
