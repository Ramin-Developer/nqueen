namespace NQueen.ViewModelTests.Tests.Main;

// Runs Visualize simulations on the WpfTestHost dispatcher so the DispatcherTimer actually ticks
// and the channel-drain / render path in MainViewModel.Events.cs is exercised end to end.
[Collection("Serial Test Collection")]
[Trait("Category", "Gui")]
public class VisualizationTimerTests
{
    private static readonly TimeSpan s_timeout = TimeSpan.FromSeconds(30);

    [Theory]
    [InlineData(6, SolutionMode.Single, 0)]
    [InlineData(6, SolutionMode.Single, 5)]
    [InlineData(6, SolutionMode.Unique, 0)]
    [InlineData(6, SolutionMode.All, 5)]
    [InlineData(9, SolutionMode.All, 0)]
    [InlineData(9, SolutionMode.Unique, 0)]
    public async Task WhenVisualizingOnDispatcherThenQueensAreRenderedDuringRun(int boardSize, SolutionMode mode, int delayMs)
    {
        var (vm, completed) = StartOnDispatcher(boardSize, mode, delayMs);

        int maxQueensSeen = await PollMaxQueensUntilAsync(vm, completed.Task);

        maxQueensSeen.ShouldBeGreaterThan(0);
    }

    [Fact]
    public async Task WhenVisualizationCompletesThenFinalBoardShowsAllQueens()
    {
        const int boardSize = 6;
        var (vm, completed) = StartOnDispatcher(boardSize, SolutionMode.Single, 5);

        await completed.Task.WaitAsync(s_timeout);

        int queens = WpfTestHost.Run(() => CountQueens(vm));
        queens.ShouldBe(boardSize);
    }

    [Fact]
    public async Task WhenDelayChangedDuringVisualizationThenDelayIsClampedToDomainMinimum()
    {
        var (vm, completed) = StartOnDispatcher(6, SolutionMode.All, 5);

        int applied = WpfTestHost.Run(() =>
        {
            vm.DelayInMilliseconds = 1;
            return vm.DelayInMilliseconds;
        });
        await completed.Task.WaitAsync(s_timeout);

        applied.ShouldBe(SimulationSettings.MinDelayInMilliseconds);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task WhenProgressIsQueuedAroundCancelThenProgressRemainsHidden(bool reportBeforeCancel)
    {
        var release = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        SimulationContext? captured = null;
        var solver = new Mock<ISolver>();
        solver.Setup(s => s.GetSimResultsAsync(It.IsAny<SimulationContext>()))
            .Returns<SimulationContext>(async context =>
            {
                captured = context;
                await release.Task;
                return new SimulationResults([], 0);
            });

        MainViewModel? vm = null;
        Task? run = null;
        try
        {
            WpfTestHost.Run(() =>
            {
                vm = TestHelpers.CreateMainViewModelWithMock(
                    solver.Object, new SimulationContext(6, SolutionMode.All, DisplayMode.Hide));
                run = vm.SimulateCommand.ExecuteAsync(null);
                captured.ShouldNotBeNull();
                if (reportBeforeCancel)
                    captured.OnProgress!.Report(new ProgressInfo(75));
                vm.CancelCommand.Execute(null);
                if (!reportBeforeCancel)
                    captured.OnProgress!.Report(new ProgressInfo(75));
            });

            await WpfTestHost.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.Background);
            WpfTestHost.Run(() =>
            {
                vm!.ProgressValue.ShouldBe(0);
                vm.ProgressVisibility.ShouldBe(Visibility.Collapsed);
                vm.ProgressLabelVisibility.ShouldBe(Visibility.Collapsed);
            });
        }
        finally
        {
            release.TrySetResult(true);
            if (run != null)
                await run.WaitAsync(s_timeout);
            WpfTestHost.Run(() => vm?.Dispose());
        }
    }

    [Fact]
    public async Task WhenPreviousRunReportsAfterRestartThenCurrentProgressIsUnaffected()
    {
        var firstRelease = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var secondRelease = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var contexts = new List<SimulationContext>();
        var solver = new Mock<ISolver>();
        solver.Setup(s => s.GetSimResultsAsync(It.IsAny<SimulationContext>()))
            .Returns<SimulationContext>(async context =>
            {
                contexts.Add(context);
                await (contexts.Count == 1 ? firstRelease.Task : secondRelease.Task);
                return new SimulationResults([], 0);
            });

        MainViewModel? vm = null;
        Task? firstRun = null;
        Task? secondRun = null;
        try
        {
            WpfTestHost.Run(() =>
            {
                vm = TestHelpers.CreateMainViewModelWithMock(
                    solver.Object, new SimulationContext(6, SolutionMode.All, DisplayMode.Hide));
                firstRun = vm.SimulateCommand.ExecuteAsync(null);
                vm.CancelCommand.Execute(null);
            });
            firstRelease.TrySetResult(true);
            await firstRun!.WaitAsync(s_timeout);

            WpfTestHost.Run(() =>
            {
                secondRun = vm!.SimulateCommand.ExecuteAsync(null);
                contexts.Count.ShouldBe(2);
                contexts[1].OnProgress!.Report(new ProgressInfo(20));
                contexts[0].OnProgress!.Report(new ProgressInfo(75));
            });

            await WpfTestHost.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.Background);
            WpfTestHost.Run(() => vm!.ProgressValue.ShouldBe(0.20));
        }
        finally
        {
            firstRelease.TrySetResult(true);
            secondRelease.TrySetResult(true);
            if (firstRun != null)
                await firstRun.WaitAsync(s_timeout);
            if (secondRun != null)
                await secondRun.WaitAsync(s_timeout);
            WpfTestHost.Run(() => vm?.Dispose());
        }
    }

    [Fact]
    public async Task WhenCancelledRunIsStillFinishingThenRestartWaitsForItsCompletion()
    {
        var firstRelease = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var secondRelease = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var contexts = new List<SimulationContext>();
        var solver = new Mock<ISolver>();
        solver.Setup(s => s.GetSimResultsAsync(It.IsAny<SimulationContext>()))
            .Returns<SimulationContext>(async context =>
            {
                contexts.Add(context);
                await (contexts.Count == 1 ? firstRelease.Task : secondRelease.Task);
                return new SimulationResults([], 0);
            });

        MainViewModel? vm = null;
        SimulationResults? previousResults = null;
        Task? firstRun = null;
        Task? secondRun = null;
        try
        {
            WpfTestHost.Run(() =>
            {
                vm = TestHelpers.CreateMainViewModelWithMock(
                    solver.Object, new SimulationContext(6, SolutionMode.Single, DisplayMode.Visualize));
                previousResults = vm.SimulationResults;
                firstRun = vm.SimulateCommand.ExecuteAsync(null);
                vm.TogglePauseCommand.Execute(null);
                contexts[0].PauseGate!.IsSet.ShouldBeFalse();
                vm.CancelCommand.Execute(null);
                contexts[0].PauseGate!.IsSet.ShouldBeTrue();
                contexts[0].Cancellation.WaitHandle.WaitOne(0).ShouldBeTrue();
                vm.IsInInputMode.ShouldBeFalse();
                vm.CanEditDelaySlider.ShouldBeFalse();
                vm.SimulateCommand.CanExecute(null).ShouldBeFalse();
                vm.SimulateCommand.ExecuteAsync(null).IsCompleted.ShouldBeTrue();
                contexts.Count.ShouldBe(1);
            });

            firstRelease.TrySetResult(true);
            await firstRun!.WaitAsync(s_timeout);
            WpfTestHost.Run(() =>
            {
                vm!.SimulationResults.ShouldBeSameAs(previousResults);
                vm.IsInInputMode.ShouldBeTrue();
                vm.CanEditDelaySlider.ShouldBeTrue();
                vm.SimulateCommand.CanExecute(null).ShouldBeTrue();
                secondRun = vm.SimulateCommand.ExecuteAsync(null);
                contexts.Count.ShouldBe(2);
                contexts[1].Cancellation.IsCancellationRequested.ShouldBeFalse();
                contexts[1].PauseGate!.IsSet.ShouldBeTrue();
                vm.IsSimulating.ShouldBeTrue();
            });
        }
        finally
        {
            firstRelease.TrySetResult(true);
            secondRelease.TrySetResult(true);
            if (firstRun != null)
                await firstRun.WaitAsync(s_timeout);
            if (secondRun != null)
                await secondRun.WaitAsync(s_timeout);
            WpfTestHost.Run(() => vm?.Dispose());
        }
    }

    [Fact]
    public async Task WhenDisposedAfterCancelThenRunResourcesRemainAvailableUntilSolverExits()
    {
        var release = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        SimulationContext? captured = null;
        var solver = new Mock<ISolver>();
        solver.Setup(s => s.GetSimResultsAsync(It.IsAny<SimulationContext>()))
            .Returns<SimulationContext>(async context =>
            {
                captured = context;
                await release.Task;
                return new SimulationResults([], 0);
            });

        MainViewModel? vm = null;
        Task? run = null;
        try
        {
            WpfTestHost.Run(() =>
            {
                vm = TestHelpers.CreateMainViewModelWithMock(
                    solver.Object, new SimulationContext(6, SolutionMode.Single, DisplayMode.Visualize));
                run = vm.SimulateCommand.ExecuteAsync(null);
                vm.TogglePauseCommand.Execute(null);
                vm.CancelCommand.Execute(null);
                vm.Dispose();
                captured!.PauseGate!.IsSet.ShouldBeTrue();
                captured.Cancellation.WaitHandle.WaitOne(0).ShouldBeTrue();
                vm.SimulateCommand.CanExecute(null).ShouldBeFalse();
                vm.SimulateCommand.ExecuteAsync(null).IsCompleted.ShouldBeTrue();
                solver.Verify(s => s.GetSimResultsAsync(It.IsAny<SimulationContext>()), Times.Once);
            });
        }
        finally
        {
            release.TrySetResult(true);
            if (run != null)
                await run.WaitAsync(s_timeout);
            WpfTestHost.Run(() => vm?.Dispose());
        }
    }

    [Theory]
    [InlineData(-1, 0)]
    [InlineData(0, 0)]
    [InlineData(1, 5)]
    [InlineData(4, 5)]
    [InlineData(5, 5)]
    [InlineData(8, 8)]
    public void WhenDelayChangesThenViewModelAndSolverReceiveClampedValue(int requested, int expected) =>
        WpfTestHost.Run(() =>
        {
            var formatter = new Mock<ISolutionFormatter>().Object;
            using var solver = new BitmaskSolver(6, SolutionMode.Single, DisplayMode.Visualize, formatter);
            using var vm = TestHelpers.CreateMainViewModelWithMock(
                solver, new SimulationContext(6, SolutionMode.Single, DisplayMode.Visualize),
                solutionFormatter: formatter);
            vm.DelayInMilliseconds = 10;

            vm.DelayInMilliseconds = requested;

            vm.DelayInMilliseconds.ShouldBe(expected);
            solver.DelayInMillisec.ShouldBe(expected);
        });

    private static (MainViewModel Vm, TaskCompletionSource<bool> Completed) StartOnDispatcher(
        int boardSize, SolutionMode mode, int delayMs)
    {
        var completed = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var vm = WpfTestHost.Run(() =>
        {
            var created = TestHelpers.CreateMainViewModel(
                boardSize: boardSize,
                solutionMode: mode,
                displayMode: DisplayMode.Visualize,
                suppressUserDialogs: true);
            created.DelayInMilliseconds = delayMs;
            created.SimulationCompleted += (_, _) => completed.TrySetResult(true);
            created.SimulateCommand.Execute(null);
            return created;
        });
        return (vm, completed);
    }

    private static async Task<int> PollMaxQueensUntilAsync(MainViewModel vm, Task completion)
    {
        int max = 0;
        var deadline = DateTime.UtcNow + s_timeout;
        while (!completion.IsCompleted)
        {
            if (DateTime.UtcNow > deadline)
                throw new TimeoutException("Visualization did not complete in time.");
            max = Math.Max(max, WpfTestHost.Run(() => CountQueens(vm)));
            await Task.Delay(2);
        }
        return Math.Max(max, WpfTestHost.Run(() => CountQueens(vm)));
    }

    private static int CountQueens(MainViewModel vm) =>
        vm.ChessboardVm.Squares.Count(sq => !string.IsNullOrEmpty(sq.ImagePath));
}
