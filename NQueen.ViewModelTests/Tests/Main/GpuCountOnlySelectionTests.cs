namespace NQueen.ViewModelTests.Tests.Main;

[Trait("Category", "ViewModel")]
public class GpuCountOnlySelectionTests
{
    [Theory]
    [InlineData("1", false)]
    [InlineData("3", false)]
    [InlineData("4", true)]
    [InlineData("20", true)]
    [InlineData("21", false)]
    [InlineData("abc", false)]
    [InlineData("", false)]
    public void Selection_IsAvailableOnlyForSupportedBoardSizes(string size, bool expected)
    {
        using var vm = TestHelpers.CreateMainViewModel(solutionMode: SolutionMode.All);
        vm.BoardSizeText = size;

        vm.UseGpuCountOnly.ShouldBeFalse();
        vm.CanSelectGpuCountOnly.ShouldBe(expected);
        vm.UseGpuCountOnly = true;
        vm.UseGpuCountOnly.ShouldBe(expected);
    }

    [Fact]
    public void UniqueCountOnly_AllowsGpuSelectionAndClearsItWhenMaterializing()
    {
        using var vm = TestHelpers.CreateMainViewModel(8, SolutionMode.Unique, DisplayMode.Hide);
        vm.CanSelectGpuCountOnly.ShouldBeTrue();
        vm.UseGpuCountOnly = true;
        vm.UseGpuCountOnly.ShouldBeTrue();

        vm.SelectedStorageMode = ResultStorageMode.Materialize;
        vm.CanSelectGpuCountOnly.ShouldBeFalse();
        vm.UseGpuCountOnly.ShouldBeFalse();
    }

    [Theory]
    [InlineData("size")]
    [InlineData("mode")]
    [InlineData("display")]
    [InlineData("storage")]
    public void UnsupportedChange_ClearsSelectionAndDoesNotRestoreIt(string change)
    {
        using var vm = TestHelpers.CreateMainViewModel(4, SolutionMode.All, DisplayMode.Hide);
        vm.UseGpuCountOnly = true;
        vm.UseGpuCountOnly.ShouldBeTrue();
        var notifications = new List<string?>();
        vm.PropertyChanged += (_, e) => notifications.Add(e.PropertyName);

        switch (change)
        {
            case "size": vm.BoardSizeText = "3"; break;
            case "mode": vm.SolutionMode = SolutionMode.Single; break;
            case "display": vm.DisplayMode = DisplayMode.Visualize; break;
            case "storage": vm.SelectedStorageMode = ResultStorageMode.Materialize; break;
        }

        vm.UseGpuCountOnly.ShouldBeFalse();
        vm.CanSelectGpuCountOnly.ShouldBeFalse();
        notifications.ShouldContain(nameof(vm.UseGpuCountOnly));
        notifications.ShouldContain(nameof(vm.CanSelectGpuCountOnly));
        vm.UseGpuCountOnly = true;
        vm.UseGpuCountOnly.ShouldBeFalse();

        switch (change)
        {
            case "size": vm.BoardSizeText = "4"; break;
            case "mode": vm.SolutionMode = SolutionMode.All; break;
            case "display":
                vm.DisplayMode = DisplayMode.Hide;
                vm.SelectedStorageMode = ResultStorageMode.CountOnly;
                break;
            case "storage": vm.SelectedStorageMode = ResultStorageMode.CountOnly; break;
        }

        vm.CanSelectGpuCountOnly.ShouldBeTrue();
        vm.UseGpuCountOnly.ShouldBeFalse();
    }

    [Fact]
    public void Selection_IsUnavailableForOtherSolverImplementations()
    {
        using var vm = TestHelpers.CreateMainViewModelWithMock(
            TestHelpers.CreateMockSolver([]).Object,
            new SimulationContext(4, SolutionMode.All, DisplayMode.Hide));

        vm.CanSelectGpuCountOnly.ShouldBeFalse();
        vm.UseGpuCountOnly = true;
        vm.UseGpuCountOnly.ShouldBeFalse();
    }

    [Fact]
    public void Selection_IsDisabledOutsideInputModeWithoutClearingIt()
    {
        using var vm = TestHelpers.CreateMainViewModel(4, SolutionMode.All, DisplayMode.Hide);
        vm.UseGpuCountOnly = true;

        vm.IsInInputMode = false;
        vm.CanSelectGpuCountOnly.ShouldBeFalse();
        vm.UseGpuCountOnly.ShouldBeTrue();
        vm.IsInInputMode = true;
        vm.IsSimulating = true;
        vm.CanSelectGpuCountOnly.ShouldBeFalse();
        vm.IsSimulating = false;
        vm.CanSelectGpuCountOnly.ShouldBeTrue();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Run_AppliesSelectionBeforeDispatch(bool selected)
    {
        var formatter = new SolutionFormatter();
        using var solver = new BitmaskSolver(formatter) { UseGpuCountOnly = !selected };
        using var vm = new MainViewModel(solver, new TestDispatcher(), new MockSaveFileDialogService(), formatter)
        {
            SuppressUserDialogs = true,
            SolutionMode = SolutionMode.All,
            DisplayMode = DisplayMode.Hide,
            BoardSizeText = "4",
            UseGpuCountOnly = selected
        };
        bool? configuredValue = null;
        vm.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(vm.IsSimulating) && vm.IsSimulating)
            {
                configuredValue = solver.UseGpuCountOnly;
                // Stop before dispatch so this test does not require a GPU.
                throw new InvalidOperationException("Stop before solver dispatch");
            }
        };

        await vm.SimulateCommand.ExecuteAsync(null);

        configuredValue.ShouldBe(selected);
    }

    [Fact]
    public async Task UniqueGpuRun_DispatchesToUniqueBackend()
    {
        var backend = new Mock<IGpuUniqueCounter>(MockBehavior.Strict);
        backend.Setup(x => x.Count(8, It.IsAny<Action<double>>(), It.IsAny<CancellationToken>())).Returns(12UL);
        var formatter = new SolutionFormatter();
        using var solver = new BitmaskSolver(formatter) { GpuUniqueCounter = backend.Object };
        using var vm = new MainViewModel(solver, new TestDispatcher(), new MockSaveFileDialogService(), formatter)
        {
            SuppressUserDialogs = true,
            SolutionMode = SolutionMode.Unique,
            DisplayMode = DisplayMode.Hide,
            BoardSizeText = "8",
            UseGpuCountOnly = true
        };

        await vm.SimulateCommand.ExecuteAsync(null);

        vm.SimulationResults.SolutionsCount.ShouldBe(12UL);
        backend.Verify(x => x.Count(8, It.IsAny<Action<double>>(), It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task CpuRun_ClearsStaleSolverSelectionAndCountsNormally()
    {
        var formatter = new SolutionFormatter();
        using var solver = new BitmaskSolver(formatter) { UseGpuCountOnly = true };
        using var vm = new MainViewModel(solver, new TestDispatcher(), new MockSaveFileDialogService(), formatter)
        {
            SuppressUserDialogs = true,
            SolutionMode = SolutionMode.All,
            BoardSizeText = "4"
        };

        await vm.SimulateCommand.ExecuteAsync(null);

        solver.UseGpuCountOnly.ShouldBeFalse();
        vm.SimulationResults.SolutionsCount.ShouldBe(2UL);
    }
}
