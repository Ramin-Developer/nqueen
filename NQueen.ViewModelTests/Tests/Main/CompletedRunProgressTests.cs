namespace NQueen.ViewModelTests.Tests.Main;

[Collection("Serial Test Collection")]
[Trait("Category", "Gui")]
public class CompletedRunProgressTests
{
    private static readonly TimeSpan s_timeout = TimeSpan.FromSeconds(10);

    [Theory]
    [InlineData(DisplayMode.Hide, SolutionMode.All)]
    [InlineData(DisplayMode.Visualize, SolutionMode.Single)]
    public async Task ProgressFromCompletedRunCannotAffectNextRun(DisplayMode displayMode, SolutionMode solutionMode)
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
        Task? first = null;
        Task? second = null;
        try
        {
            WpfTestHost.Run(() =>
            {
                vm = TestHelpers.CreateMainViewModelWithMock(
                    solver.Object, new SimulationContext(4, solutionMode, displayMode));
                first = vm.SimulateCommand.ExecuteAsync(null);
            });
            firstRelease.TrySetResult(true);
            await first!.WaitAsync(s_timeout);
            WpfTestHost.Run(() =>
            {
                contexts[0].OnProgress!.Report(new ProgressInfo(75));
            });
            await WpfTestHost.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.Background);
            WpfTestHost.Run(() =>
            {
                vm!.ProgressVisibility.ShouldBe(Visibility.Collapsed);
                second = vm.SimulateCommand.ExecuteAsync(null);
                contexts.Count.ShouldBe(2);
                contexts[0].OnProgress!.Report(new ProgressInfo(75));
                contexts[1].OnProgress!.Report(new ProgressInfo(20));
            });
            await WpfTestHost.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.Background);
            WpfTestHost.Run(() =>
            {
                if (displayMode == DisplayMode.Hide)
                    vm!.ProgressValue.ShouldBe(0.20);
                else
                    vm!.ProgressVisibility.ShouldBe(Visibility.Visible);
            });
        }
        finally
        {
            firstRelease.TrySetResult(true);
            secondRelease.TrySetResult(true);
            if (first != null)
                await first.WaitAsync(s_timeout);
            if (second != null)
                await second.WaitAsync(s_timeout);
            WpfTestHost.Run(() => vm?.Dispose());
        }
    }
}
