namespace NQueen.ViewModelTests.Tests.Main;

[Collection("Serial Test Collection")]
[Trait("Category", "Gui")]
public class SimulationResultResetTests
{
    private static readonly TimeSpan s_timeout = TimeSpan.FromSeconds(10);

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task StartingAndCancelingRunClearsPreviousResultsAndIgnoresLateOutcome(bool throwOnCancel)
    {
        var release = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var solver = new Mock<ISolver>();
        var solution = new Solution([1, 3, 0, 2], new Mock<ISolutionFormatter>().Object, null);
        int calls = 0;
        solver.Setup(s => s.GetSimResultsAsync(It.IsAny<SimulationContext>()))
            .Returns<SimulationContext>(async context =>
            {
                int call = ++calls;
                if (call == 2)
                {
                    await release.Task;
                    if (throwOnCancel)
                        throw new OperationCanceledException(context.Cancellation);
                    return new SimulationResults([], 99UL, 2);
                }
                return new SimulationResults(call == 1 ? [solution] : [], call == 1 ? 42UL : 10UL, 1);
            });

        MainViewModel? vm = null;
        Task? run = null;
        int completed = 0;
        try
        {
            WpfTestHost.Run(() =>
            {
                vm = TestHelpers.CreateMainViewModelWithMock(
                    solver.Object, new SimulationContext(4, SolutionMode.All, DisplayMode.Hide));
                vm.SimulationCompleted += (_, _) => completed++;
                run = vm.SimulateCommand.ExecuteAsync(null);
            });
            await run!.WaitAsync(s_timeout);
            WpfTestHost.Run(() =>
            {
                vm!.SimulationResults.SolutionsCount.ShouldBe(42UL);
                vm.SimulationResults.Solutions.ShouldHaveSingleItem().ShouldBeSameAs(solution);
                vm.NoOfSolutions.ShouldBe("42");
                run = vm.SimulateCommand.ExecuteAsync(null);
                vm.SimulationResults.SolutionsCount.ShouldBe(0UL);
                vm.SimulationResults.Solutions.ShouldBeEmpty();
                vm.NoOfSolutions.ShouldBe("0");
                vm.CancelCommand.Execute(null);
                vm.SimulationResults.SolutionsCount.ShouldBe(0UL);
                vm.NoOfSolutions.ShouldBe("0");
                vm.SimulateCommand.CanExecute(null).ShouldBeFalse();
            });
            release.TrySetResult(true);
            await run!.WaitAsync(s_timeout);
            WpfTestHost.Run(() =>
            {
                vm!.SimulationResults.SolutionsCount.ShouldBe(0UL);
                vm.NoOfSolutions.ShouldBe("0");
                vm.IsOutputReady.ShouldBeFalse();
                completed.ShouldBe(1);
                vm.SimulateCommand.CanExecute(null).ShouldBeTrue();
                run = vm.SimulateCommand.ExecuteAsync(null);
            });
            await run!.WaitAsync(s_timeout);
            WpfTestHost.Run(() =>
            {
                vm!.SimulationResults.SolutionsCount.ShouldBe(10UL);
                vm.NoOfSolutions.ShouldBe("10");
                completed.ShouldBe(2);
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
    public void ChangingInputClearsPreviousResult() => WpfTestHost.Run(() =>
    {
        using var vm = TestHelpers.CreateMainViewModel(
            boardSize: 4, solutionMode: SolutionMode.All,
            simulationResults: new SimulationResults([], 42UL, 1));
        vm.BoardSizeText = "5";
        vm.SimulationResults.SolutionsCount.ShouldBe(0UL);
        vm.SimulationResults.Solutions.ShouldBeEmpty();
        vm.NoOfSolutions.ShouldBe("0");
    });
}
