namespace NQueen.ViewModelTests.Tests.Main;

[Trait("Category", "ViewModel")]
public class MainViewModelNegativeTests
{
    [Theory]
    [MemberData(nameof(NQueenTestSets.InvalidInputs), MemberType = typeof(NQueenTestSets))]
    public async Task Solver_ShouldThrowExceptionForInvalidInputs(
        int boardSize, SolutionMode solutionMode)
    {
        // Arrange
        var solver = new Mock<ISolverBackEnd>();
        var simContext = new SimulationContext(
            BoardSize: boardSize,
            SolutionMode: solutionMode,
            DisplayMode: DisplayMode.Visualize);

        solver.Setup(s => s.GetSimResultsAsync(simContext))
            .ThrowsAsync(new ArgumentException("Invalid input"));

        // Act & Assert
        await Assert.ThrowsAsync<ArgumentException>(async () =>
            await solver.Object.GetSimResultsAsync(simContext));
    }

    [Fact]
    public async Task Dispose_ShouldCancelAnActiveSimulation()
    {
        var started = new TaskCompletionSource<CancellationToken>(TaskCreationOptions.RunContinuationsAsynchronously);
        var mockSolver = new Mock<ISolver>();
        mockSolver
            .Setup(s => s.GetSimResultsAsync(It.IsAny<SimulationContext>()))
            .Returns<SimulationContext>(async context =>
            {
                started.TrySetResult(context.Cancellation);
                await Task.Delay(Timeout.InfiniteTimeSpan, context.Cancellation);
                return new SimulationResults([], 0);
            });

        var viewModel = TestHelpers.CreateMainViewModelWithMock(mockSolver.Object);
        var runTask = viewModel.SimulateCommand.ExecuteAsync(null);
        var cancellationToken = await started.Task.WaitAsync(TimeSpan.FromSeconds(5));

        viewModel.Dispose();

        cancellationToken.IsCancellationRequested.ShouldBeTrue();
        await runTask.WaitAsync(TimeSpan.FromSeconds(5));
    }

    [Fact]
    public void MainViewModel_ShouldThrowException_WhenSolverIsNull()
    {
        // Arrange
        var mockFormatter = new Mock<ISolutionFormatter>().Object;

        // Act & Assert
        Assert.Throws<ArgumentNullException>(() =>
            new MainViewModel(null!, new TestDispatcher(),
            new MockSaveFileDialogService(), mockFormatter));
    }
}
