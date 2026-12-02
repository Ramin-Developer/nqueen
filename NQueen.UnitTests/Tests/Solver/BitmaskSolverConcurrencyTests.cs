namespace NQueen.UnitTests.Tests.Solver;

[Collection("SolverBackend")]
[Trait("Category", "Solver")]
public class BitmaskSolverConcurrencyTests
{
    private static readonly TimeSpan s_timeout = TimeSpan.FromSeconds(10);

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ConcurrentCallsKeepTheirContextsAndCancellationSeparate(bool cancelFirst)
    {
        using var solver = new BitmaskSolver(new SolutionFormatter());
        using var firstCancellation = new CancellationTokenSource();
        using var releaseFirst = new ManualResetEventSlim();
        var firstStarted = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var firstWrites = 0;
        var secondWrites = 0;
        var firstSolutions = 0;
        var secondSolutions = 0;
        var firstWriter = new CallbackChannelWriter<QueenPlacedInfo>(_ =>
        {
            if (Interlocked.Increment(ref firstWrites) == 1)
            {
                firstStarted.TrySetResult(true);
                if (!releaseFirst.Wait(s_timeout))
                    throw new TimeoutException("The first simulation was not released.");
            }
        });
        var secondWriter = new CallbackChannelWriter<QueenPlacedInfo>(_ => Interlocked.Increment(ref secondWrites));
        var firstSink = new SynchronousProgress<SolutionFoundInfo>(_ => Interlocked.Increment(ref firstSolutions));
        var secondSink = new SynchronousProgress<SolutionFoundInfo>(_ => Interlocked.Increment(ref secondSolutions));
        var first = solver.GetSimResultsAsync(new SimulationContext(
            6, SolutionMode.Single, DisplayMode.Visualize, Cancellation: firstCancellation.Token,
            OnSolutionFound: firstSink, OnQueenPlaced: firstWriter));
        Task<SimulationResults>? second = null;
        try
        {
            await firstStarted.Task.WaitAsync(s_timeout);
            second = solver.GetSimResultsAsync(new SimulationContext(
                4, SolutionMode.Single, DisplayMode.Visualize,
                OnSolutionFound: secondSink, OnQueenPlaced: secondWriter));

            SpinWait.SpinUntil(() => solver.BoardSize == 4, TimeSpan.FromSeconds(1));
            solver.BoardSize.ShouldBe(6);
            secondWrites.ShouldBe(0);
            if (cancelFirst)
                firstCancellation.Cancel();
            releaseFirst.Set();

            var firstResult = await first.WaitAsync(s_timeout);
            var secondResult = await second.WaitAsync(s_timeout);
            firstResult.SolutionsCount.ShouldBe(cancelFirst ? 0UL : 1UL);
            firstSolutions.ShouldBe(cancelFirst ? 0 : 1);
            if (!cancelFirst)
                firstResult.Solutions.ShouldHaveSingleItem().QueenPositions.Length.ShouldBe(6);
            secondResult.SolutionsCount.ShouldBe(1UL);
            secondResult.Solutions.ShouldHaveSingleItem().QueenPositions.Length.ShouldBe(4);
            secondWrites.ShouldBeGreaterThan(0);
            secondSolutions.ShouldBe(1);
        }
        finally
        {
            releaseFirst.Set();
            await first.WaitAsync(s_timeout);
            if (second != null)
                await second.WaitAsync(s_timeout);
        }
    }
}
