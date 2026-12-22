namespace NQueen.UnitTests.Tests.Solver;

[Trait("Category", "Solver")]
public class BitmaskSolverPreCancellationTests
{
    [Theory]
    [InlineData(SolutionMode.All, 5, false)]
    [InlineData(SolutionMode.All, 5, true)]
    [InlineData(SolutionMode.All, 8, false)]
    [InlineData(SolutionMode.All, 8, true)]
    [InlineData(SolutionMode.All, 21, false)]
    [InlineData(SolutionMode.All, 21, true)]
    [InlineData(SolutionMode.Unique, 5, false)]
    [InlineData(SolutionMode.Unique, 5, true)]
    [InlineData(SolutionMode.Unique, 8, false)]
    [InlineData(SolutionMode.Unique, 8, true)]
    [InlineData(SolutionMode.Unique, 21, false)]
    [InlineData(SolutionMode.Unique, 21, true)]
    [InlineData(SolutionMode.Single, 4, false)]
    [InlineData(SolutionMode.Single, 21, false)]
    public async Task PreCanceledCpuRun_ReturnsEmptyWithoutNotifications(SolutionMode mode, int boardSize, bool countOnly)
    {
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();
        using var solver = new BitmaskSolver(new SolutionFormatter())
        {
            UseCountOnlyAllMode = countOnly && mode == SolutionMode.All,
            UseCountOnlyUniqueMode = countOnly && mode == SolutionMode.Unique
        };
        var progress = new List<double>();
        var solutions = 0;
        var context = new SimulationContext(boardSize, mode, DisplayMode.Hide,
            OnProgress: new SynchronousProgress<ProgressInfo>(info => progress.Add(info.Percent)),
            Cancellation: cancellation.Token,
            OnSolutionFound: new SynchronousProgress<SolutionFoundInfo>(_ => solutions++));

        var result = await solver.GetSimResultsAsync(context);

        result.SolutionsCount.ShouldBe(0UL);
        result.Solutions.ShouldBeEmpty();
        progress.ShouldBeEmpty();
        solutions.ShouldBe(0);
    }

    [Theory]
    [InlineData(SolutionMode.All)]
    [InlineData(SolutionMode.Unique)]
    [InlineData(SolutionMode.Single)]
    public async Task PreCanceledVisualization_ClearsPreviousResultAndDoesNotNotify(SolutionMode mode)
    {
        using var solver = new BitmaskSolver(new SolutionFormatter());
        var previous = await solver.GetSimResultsAsync(new SimulationContext(4, SolutionMode.Single, DisplayMode.Hide));
        previous.SolutionsCount.ShouldBe(1UL);
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();
        var progress = new List<double>();
        var placements = 0;
        var writer = new CallbackChannelWriter<QueenPlacedInfo>(_ => placements++);
        var context = new SimulationContext(8, mode, DisplayMode.Visualize,
            OnProgress: new SynchronousProgress<ProgressInfo>(info => progress.Add(info.Percent)),
            Cancellation: cancellation.Token, OnQueenPlaced: writer);

        var result = await solver.GetSimResultsAsync(context);

        result.SolutionsCount.ShouldBe(0UL);
        result.Solutions.ShouldBeEmpty();
        progress.ShouldBeEmpty();
        placements.ShouldBe(0);
    }

    [Fact]
    public async Task PreCanceledUnsupportedMode_StillThrows()
    {
        using var solver = new BitmaskSolver(new SolutionFormatter());
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();
        var context = new SimulationContext(8, (SolutionMode)int.MaxValue, DisplayMode.Hide, Cancellation: cancellation.Token);

        await Should.ThrowAsync<NotSupportedException>(() => solver.GetSimResultsAsync(context));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(65)]
    public async Task PreCanceledInvalidBoard_StillThrows(int boardSize)
    {
        using var solver = new BitmaskSolver(new SolutionFormatter());
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();
        var context = new SimulationContext(boardSize, SolutionMode.All, DisplayMode.Hide, Cancellation: cancellation.Token);

        if (boardSize == 0)
            await Should.ThrowAsync<InvalidOperationException>(() => solver.GetSimResultsAsync(context));
        else
            await Should.ThrowAsync<NotSupportedException>(() => solver.GetSimResultsAsync(context));
    }

    [Theory]
    [InlineData(SolutionMode.All)]
    [InlineData(SolutionMode.Unique)]
    public async Task PreCanceledGpuRun_StillPropagatesCancellation(SolutionMode mode)
    {
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();
        var all = new Moq.Mock<IGpuAllCounter>(Moq.MockBehavior.Strict);
        var unique = new Moq.Mock<IGpuUniqueCounter>(Moq.MockBehavior.Strict);
        if (mode == SolutionMode.All)
            all.Setup(x => x.Count(8, Moq.It.IsAny<Action<double>>(), cancellation.Token)).Returns(92UL);
        else
            unique.Setup(x => x.Count(8, Moq.It.IsAny<Action<double>>(), cancellation.Token)).Returns(12UL);
        using var solver = new BitmaskSolver(new SolutionFormatter())
        {
            UseGpuCountOnly = true,
            UseCountOnlyAllMode = mode == SolutionMode.All,
            UseCountOnlyUniqueMode = mode == SolutionMode.Unique,
            GpuAllCounter = all.Object,
            GpuUniqueCounter = unique.Object
        };
        var context = new SimulationContext(8, mode, DisplayMode.Hide, Cancellation: cancellation.Token);

        await Should.ThrowAsync<OperationCanceledException>(() => solver.GetSimResultsAsync(context));
        all.VerifyAll();
        unique.VerifyAll();
    }
}
