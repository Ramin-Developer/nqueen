namespace NQueen.ViewModelTests.Tests.Main;

[Collection("Serial Test Collection")]
[Trait("Category", "Gui")]
public class SimulationFailureTests
{
    private static readonly TimeSpan s_timeout = TimeSpan.FromSeconds(10);
    private static readonly int[] s_sampleRows = [1, 3, 0, 2];

    [Theory]
    [InlineData(false, DisplayMode.Hide)]
    [InlineData(false, DisplayMode.Visualize)]
    [InlineData(true, DisplayMode.Hide)]
    [InlineData(true, DisplayMode.Visualize)]
    public async Task FailedRunDoesNotPublishResultsOrCompletionAndCanBeRetried(bool returnNull, DisplayMode displayMode)
    {
        var release = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        SimulationContext? failedContext = null;
        var solver = new Mock<ISolver>();
        var calls = 0;
        solver.Setup(s => s.GetSimResultsAsync(It.IsAny<SimulationContext>()))
            .Returns<SimulationContext>(async context =>
            {
                if (++calls == 1)
                {
                    failedContext = context;
                    context.OnSolutionFound!.Report(new SolutionFoundInfo(s_sampleRows, 4, 0));
                    context.OnProgress!.Report(new ProgressInfo(75));
                    await release.Task;
                    if (returnNull)
                        return null!;
                    throw new InvalidOperationException("Solver failed");
                }
                return new SimulationResults([], 10UL, 1);
            });

        MainViewModel? vm = null;
        Task? run = null;
        var completions = 0;
        try
        {
            WpfTestHost.Run(() =>
            {
                vm = TestHelpers.CreateMainViewModelWithMock(
                    solver.Object, new SimulationContext(4, SolutionMode.All, displayMode),
                    simulationResults: new SimulationResults([], 42UL, 1));
                vm.SimulationCompleted += (_, _) => completions++;
                run = vm.SimulateCommand.ExecuteAsync(null);
            });
            release.TrySetResult(true);
            await run!.WaitAsync(s_timeout);
            WpfTestHost.Run(() => failedContext!.OnProgress!.Report(new ProgressInfo(90)));
            await WpfTestHost.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.Background);

            WpfTestHost.Run(() =>
            {
                completions.ShouldBe(0);
                vm!.NoOfSolutions.ShouldBe("0");
                vm.SimulationResults.SolutionsCount.ShouldBe(0UL);
                vm.IsOutputReady.ShouldBeFalse();
                vm.ObservableSolutions.ShouldBeEmpty();
                vm.SaveCommand.CanExecute(null).ShouldBeFalse();
                vm.ProgressValue.ShouldBe(0);
                vm.ProgressPercent.ShouldBe(0);
                vm.ProgressVisibility.ShouldBe(Visibility.Collapsed);
                vm.IsInInputMode.ShouldBeTrue();
                vm.SimulateCommand.CanExecute(null).ShouldBeTrue();
                run = vm.SimulateCommand.ExecuteAsync(null);
            });
            await run!.WaitAsync(s_timeout);
            WpfTestHost.Run(() =>
            {
                completions.ShouldBe(1);
                vm!.NoOfSolutions.ShouldBe("10");
                vm.ObservableSolutions.ShouldBeEmpty();
                calls.ShouldBe(2);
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
}
