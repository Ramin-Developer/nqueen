namespace NQueen.UnitTests.Tests.Solver;

[Collection("SolverBackend")]
public class GpuSolverRoutingTests
{
    [Fact]
    public async Task OptIn_UsesGpuCounterAndReportsResult()
    {
        var backend = new Moq.Mock<IGpuAllCounter>();
        backend.Setup(x => x.Count(8, Moq.It.IsAny<Action<double>>(), Moq.It.IsAny<CancellationToken>()))
            .Returns(92UL);
        using var solver = new BitmaskSolver(new SolutionFormatter())
        {
            UseGpuCountOnly = true,
            UseCountOnlyAllMode = true,
            GpuAllCounter = backend.Object
        };

        var result = await solver.GetSimResultsAsync(new SimulationContext(8, SolutionMode.All, DisplayMode.Hide));

        result.SolutionsCount.ShouldBe(92UL);
        result.Solutions.ShouldBeEmpty();
        backend.Verify(x => x.Count(8, Moq.It.IsAny<Action<double>>(), Moq.It.IsAny<CancellationToken>()), Moq.Times.Once);
    }

    [Fact]
    public async Task OptIn_ReportsProgressAndPassesCancellationToken()
    {
        using var cancellation = new CancellationTokenSource();
        List<double> reported = [];
        var backend = new Moq.Mock<IGpuAllCounter>();
        backend.Setup(x => x.Count(8, Moq.It.IsAny<Action<double>>(), cancellation.Token))
            .Callback<int, Action<double>, CancellationToken>((_, progress, _) => progress(25))
            .Returns(92UL);
        using var solver = new BitmaskSolver(new SolutionFormatter())
        {
            UseGpuCountOnly = true,
            UseCountOnlyAllMode = true,
            GpuAllCounter = backend.Object
        };
        var progress = new SynchronousProgress<ProgressInfo>(info => reported.Add(info.Percent));

        var result = await solver.GetSimResultsAsync(new SimulationContext(8, SolutionMode.All, DisplayMode.Hide, progress, cancellation.Token));

        result.SolutionsCount.ShouldBe(92UL);
        reported.ShouldBe([25.0, 100.0]);
        backend.VerifyAll();
    }

    [Fact]
    public async Task OptIn_CancellationDoesNotReturnSuccessfulResult()
    {
        using var cancellation = new CancellationTokenSource();
        var backend = new Moq.Mock<IGpuAllCounter>();
        backend.Setup(x => x.Count(8, Moq.It.IsAny<Action<double>>(), cancellation.Token))
            .Callback(() => cancellation.Cancel())
            .Returns(92UL);
        using var solver = new BitmaskSolver(new SolutionFormatter())
        {
            UseGpuCountOnly = true,
            UseCountOnlyAllMode = true,
            GpuAllCounter = backend.Object
        };

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => solver.GetSimResultsAsync(
            new SimulationContext(8, SolutionMode.All, DisplayMode.Hide, Cancellation: cancellation.Token)));
    }

    [Fact]
    public async Task Default_DoesNotUseGpuCounter()
    {
        var backend = new Moq.Mock<IGpuAllCounter>(Moq.MockBehavior.Strict);
        using var solver = new BitmaskSolver(new SolutionFormatter())
        {
            UseCountOnlyAllMode = true,
            GpuAllCounter = backend.Object
        };
        var result = await solver.GetSimResultsAsync(new SimulationContext(8, SolutionMode.All, DisplayMode.Hide));
        result.SolutionsCount.ShouldBe(92UL);
        backend.VerifyNoOtherCalls();
    }

    [Theory]
    [InlineData(3, SolutionMode.All, DisplayMode.Hide, true)]
    [InlineData(21, SolutionMode.All, DisplayMode.Hide, true)]
    [InlineData(8, SolutionMode.Unique, DisplayMode.Hide, true)]
    [InlineData(8, SolutionMode.All, DisplayMode.Visualize, true)]
    [InlineData(8, SolutionMode.All, DisplayMode.Hide, false)]
    public async Task OptIn_RejectsUnsupportedRuns(int n, SolutionMode mode, DisplayMode display, bool countOnly)
    {
        var backend = new Moq.Mock<IGpuAllCounter>(Moq.MockBehavior.Strict);
        using var solver = new BitmaskSolver(new SolutionFormatter())
        {
            UseGpuCountOnly = true,
            UseCountOnlyAllMode = countOnly,
            GpuAllCounter = backend.Object
        };
        await Assert.ThrowsAsync<NotSupportedException>(() => solver.GetSimResultsAsync(new SimulationContext(n, mode, display)));
        backend.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task OptIn_WithoutBackend_FailsExplicitly()
    {
        using var solver = new BitmaskSolver(new SolutionFormatter()) { UseGpuCountOnly = true, UseCountOnlyAllMode = true };
        var exception = await Assert.ThrowsAsync<InvalidOperationException>(
            () => solver.GetSimResultsAsync(new SimulationContext(8, SolutionMode.All, DisplayMode.Hide)));
        exception.Message.ShouldContain("no GPU backend");
    }

    [Fact]
    public async Task OptIn_PropagatesBackendFailure()
    {
        var backend = new Moq.Mock<IGpuAllCounter>();
        backend.Setup(x => x.Count(8, Moq.It.IsAny<Action<double>>(), Moq.It.IsAny<CancellationToken>()))
            .Throws(new InvalidOperationException("device unavailable"));
        using var solver = new BitmaskSolver(new SolutionFormatter())
        {
            UseGpuCountOnly = true,
            UseCountOnlyAllMode = true,
            GpuAllCounter = backend.Object
        };
        var exception = await Assert.ThrowsAsync<InvalidOperationException>(
            () => solver.GetSimResultsAsync(new SimulationContext(8, SolutionMode.All, DisplayMode.Hide)));
        exception.Message.ShouldBe("device unavailable");
    }
}
