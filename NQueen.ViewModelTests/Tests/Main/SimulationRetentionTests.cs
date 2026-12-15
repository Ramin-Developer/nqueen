using System.Runtime.CompilerServices;

namespace NQueen.ViewModelTests.Tests.Main;

[Collection("Serial Test Collection")]
[Trait("Category", "Gui")]
public class SimulationRetentionTests
{
    private static readonly TimeSpan s_timeout = TimeSpan.FromSeconds(10);
    private static readonly int[] s_sampleRows = [1, 3, 0, 2];

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void PreviousResultAndSolutionBecomeCollectibleAfterResetOrDispose(bool dispose)
    {
        MainViewModel? vm = null;
        WeakReference? result = null;
        WeakReference? solution = null;
        WpfTestHost.Run(() =>
        {
            vm = TestHelpers.CreateMainViewModel(boardSize: 4, solutionMode: SolutionMode.All);
            (result, solution) = InstallResult(vm);
        });

        Collect();
        result!.IsAlive.ShouldBeTrue();
        solution!.IsAlive.ShouldBeTrue();

        WpfTestHost.Run(() =>
        {
            if (dispose)
                vm!.Dispose();
            else
                vm!.BoardSizeText = "5";
        });
        Collect();
        result.IsAlive.ShouldBeFalse();
        solution.IsAlive.ShouldBeFalse();
        GC.KeepAlive(vm);
        WpfTestHost.Run(() => vm!.Dispose());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task CanceledRunReleasesBatchedSolutionAfterSolverExits(bool dispose)
    {
        var release = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var solver = new Mock<ISolver>();
        solver.Setup(s => s.GetSimResultsAsync(It.IsAny<SimulationContext>()))
            .Returns<SimulationContext>(async context =>
            {
                context.OnSolutionFound!.Report(new SolutionFoundInfo(s_sampleRows, 4, 0));
                await release.Task;
                context.Cancellation.ThrowIfCancellationRequested();
                return new SimulationResults([], 0);
            });
        MainViewModel? vm = null;
        Task? run = null;
        WeakReference? solution = null;
        try
        {
            WpfTestHost.Run(() =>
            {
                vm = TestHelpers.CreateMainViewModelWithMock(
                    solver.Object, new SimulationContext(4, SolutionMode.All, DisplayMode.Visualize));
                run = vm.SimulateCommand.ExecuteAsync(null);
                solution = CaptureDisplayedSolution(vm);
                if (dispose)
                    vm.Dispose();
                else
                    vm.CancelCommand.Execute(null);
            });
            release.TrySetResult(true);
            await run!.WaitAsync(s_timeout);
            await WpfTestHost.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.Background);
            Collect();
            solution!.IsAlive.ShouldBeFalse();
            GC.KeepAlive(vm);
        }
        finally
        {
            release.TrySetResult(true);
            if (run != null)
                await run.WaitAsync(s_timeout);
            WpfTestHost.Run(() => vm?.Dispose());
        }
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static (WeakReference Result, WeakReference Solution) InstallResult(MainViewModel vm)
    {
        var solution = new Solution([1, 3, 0, 2], new Mock<ISolutionFormatter>().Object, null);
        var result = new SimulationResults([solution], 1);
        vm.SimulationResults = result;
        vm.ObservableSolutions.Add(solution);
        vm.SelectedSolution = solution;
        return (new WeakReference(result), new WeakReference(solution));
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static WeakReference CaptureDisplayedSolution(MainViewModel vm) => new(vm.ObservableSolutions.Single());

    private static void Collect()
    {
        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();
    }
}
