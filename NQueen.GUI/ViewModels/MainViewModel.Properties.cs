namespace NQueen.GUI.ViewModels;

public sealed partial class MainViewModel : ObservableObject
{
    [ObservableProperty]
    public partial string BoardSizeText { get; set; } = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ProgressLabel))]
    public partial double ProgressValue { get; set; } = 0;

    // Disable DisplayMode and Delay editing while simulating
    public bool CanEditDisplayMode => IsInInputMode && !IsSimulating;
    public bool CanEditDelay => IsInInputMode && !IsSimulating;

    // The delay slider is only meaningful in Visualize mode and must stay fixed at the value
    // decided before the run starts, because changing it mid-simulation has little effect on the
    // already-running engine. Keep it enabled only when visualizing and in input mode.
    public bool CanEditDelaySlider => DisplayMode == DisplayMode.Visualize && IsInInputMode && !IsSimulating;

    [ObservableProperty]
    public partial string ProgressLabel { get; set; } = string.Empty;

    [ObservableProperty]
    public partial Visibility ProgressVisibility { get; set; } = Visibility.Collapsed;

    partial void OnProgressVisibilityChanged(Visibility value) =>
        IsProgressBarOffscreen = value != Visibility.Visible;

    [ObservableProperty]
    public partial Visibility ProgressLabelVisibility { get; set; } = Visibility.Collapsed;

    partial void OnProgressLabelVisibilityChanged(Visibility value) =>
        IsProgressLabelOffscreen = value != Visibility.Visible;

    [ObservableProperty]
    public partial bool IsProgressBarOffscreen { get; set; }

    [ObservableProperty]
    public partial bool IsProgressLabelOffscreen { get; set; }

    [ObservableProperty]
    public partial IEnumerable<SolutionMode> EnumSolutionModes { get; set; } =
        Enum.GetValues<SolutionMode>().Cast<SolutionMode>();

    [ObservableProperty]
    public partial IEnumerable<DisplayMode> EnumDisplayModes { get; set; } =
        Enum.GetValues<DisplayMode>().Cast<DisplayMode>();

    [ObservableProperty]
    public partial IEnumerable<ResultStorageMode> EnumStorageModes { get; set; } =
        Enum.GetValues<ResultStorageMode>().Cast<ResultStorageMode>();

    private ResultStorageMode _allStorageMode = SimulationSettings.DefaultAllStorageMode;
    private ResultStorageMode _uniqueStorageMode = SimulationSettings.DefaultUniqueStorageMode;

    public ResultStorageMode SelectedStorageMode
    {
        get
        {
            if (IsVisualized) return ResultStorageMode.Materialize;
            return SolutionMode == SolutionMode.Unique ? _uniqueStorageMode : _allStorageMode;
        }
        set
        {
            if (IsVisualized) return;
            var changed = false;
            switch (SolutionMode)
            {
                case SolutionMode.All:
                case SolutionMode.Single:
                    if (_allStorageMode != value) { _allStorageMode = value; changed = true; }
                    break;
                case SolutionMode.Unique:
                    if (_uniqueStorageMode != value) { _uniqueStorageMode = value; changed = true; }
                    break;
            }
            if (changed)
            {
                OnPropertyChanged();
                OnPropertyChanged(nameof(ResultLabel));
                ApplyStorageModesToSolver();
                RefreshGpuSelection();
            }
        }
    }

    private bool _useGpuCountOnly;
    private bool _restoreGpuAfterBoardSizeEdit;

    public bool UseGpuCountOnly
    {
        get => _useGpuCountOnly;
        set => SetProperty(ref _useGpuCountOnly, value && IsGpuCountOnlyEligible);
    }

    private bool IsGpuCountOnlyEligible =>
        _solver is NQueen.Kernel.Solvers.BitmaskSolver &&
        SolutionMode is SolutionMode.All or SolutionMode.Unique && DisplayMode == DisplayMode.Hide &&
        SelectedStorageMode == ResultStorageMode.CountOnly &&
        ParsingUtils.TryParseInt(BoardSizeText, out var n) && n is >= 4 and <= 20;

    public bool CanSelectGpuCountOnly => IsInInputMode && !IsSimulating && IsGpuCountOnlyEligible;

    internal void BeginBoardSizeEdit() => _restoreGpuAfterBoardSizeEdit = UseGpuCountOnly;

    internal void EndBoardSizeEdit() => _restoreGpuAfterBoardSizeEdit = false;

    private void RefreshGpuSelection(bool boardSizeChanged = false)
    {
        if (!boardSizeChanged)
            _restoreGpuAfterBoardSizeEdit = false;
        if (!IsGpuCountOnlyEligible)
            UseGpuCountOnly = false;
        else if (boardSizeChanged && _restoreGpuAfterBoardSizeEdit)
            UseGpuCountOnly = true;
        OnPropertyChanged(nameof(CanSelectGpuCountOnly));
    }

    private void ApplyStorageModesToSolver()
    {
        if (_solver is NQueen.Kernel.Solvers.BitmaskSolver b)
        {
            b.AllStorageMode = _allStorageMode;
            b.UniqueStorageMode = _uniqueStorageMode;
        }
    }

    [ObservableProperty]
    public partial bool IsVisualized { get; set; }

    // The change callback clamps the backing field before the final notification.
    [ObservableProperty]
    private int _delayInMilliseconds;

    [ObservableProperty]
    public partial SimulationResults SimulationResults { get; set; } = new([], 0.0);

    [ObservableProperty]
    public partial ObservableCollection<Solution> ObservableSolutions { get; set; } = [];

    [ObservableProperty]
    public partial SolutionMode SolutionMode { get; set; }

    [ObservableProperty]
    public partial DisplayMode DisplayMode { get; set; }

    [ObservableProperty]
    public partial bool IsValid { get; set; } = false;

    [ObservableProperty]
    public partial string SolutionTitle { get; set; } = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ResultLabel))]
    public partial string NoOfSolutions { get; set; } = "0";

    [ObservableProperty]
    public partial string MemoryConsumption { get; set; } = "0";

    [ObservableProperty]
    public partial string ElapsedTimeInSec { get; set; } = string.Empty;

    [ObservableProperty]
    public partial bool IsSimulating { get; set; }

    partial void OnIsSimulatingChanged(bool value)
    {
        RefreshCommandStates();
        OnPropertyChanged(nameof(CanEditDisplayMode));
        OnPropertyChanged(nameof(CanEditDelay));
        OnPropertyChanged(nameof(CanEditDelaySlider));
        OnPropertyChanged(nameof(CanSelectGpuCountOnly));
    }

    [ObservableProperty]
    public partial bool IsInInputMode { get; set; }

    partial void OnIsInInputModeChanged(bool value)
    {
        RefreshCommandStates();
        OnPropertyChanged(nameof(CanChangeStorageMode));
        OnPropertyChanged(nameof(CanEditDisplayMode));
        OnPropertyChanged(nameof(CanEditDelay));
        OnPropertyChanged(nameof(CanEditDelaySlider));
        OnPropertyChanged(nameof(CanSelectGpuCountOnly));
    }

    [ObservableProperty]
    public partial bool IsSingleRunning { get; set; }

    [ObservableProperty]
    public partial bool IsIdle { get; set; }

    partial void OnIsIdleChanged(bool value) =>
        RefreshCommandStates();

    [ObservableProperty]
    public partial bool IsOutputReady { get; set; }

    partial void OnIsOutputReadyChanged(bool value) =>
        RefreshCommandStates();

    [ObservableProperty]
    public partial bool SuppressUserDialogs { get; set; }

    [ObservableProperty]
    public partial bool UseParallel { get; set; } = SimulationSettings.DefaultUseParallel;
    partial void OnUseParallelChanged(bool value)
    {
        if (_solver is NQueen.Kernel.Solvers.BitmaskSolver b)
            b.UseParallel = value;
    }

    [ObservableProperty]
    public partial int ParallelRootSplitDepth { get; set; } = SimulationSettings.DefaultParallelRootSplitDepth;
    partial void OnParallelRootSplitDepthChanged(int value)
    {
        if (value < 1) ParallelRootSplitDepth = 1;
        else if (_solver is NQueen.Kernel.Solvers.BitmaskSolver b)
            b.ParallelRootSplitDepth = value;
    }

    private void AutoAdjustParallel()
    {
        if (_solver is not NQueen.Kernel.Solvers.BitmaskSolver bs)
            return;
        if (!ParsingUtils.TryParseInt(BoardSizeText, out var n))
            return;

        bool parallel = NQueen.Kernel.Solvers.BitmaskSolverRunConfigurator.ComputeUseParallel(
            n, SolutionMode, DisplayMode);

        bs.UseParallel = parallel;
        UseParallel = parallel;

        int depth = NQueen.Kernel.Solvers.BitmaskSolverRunConfigurator.ComputeParallelRootSplitDepth(
            n, parallel);
        bs.ParallelRootSplitDepth = depth;
        ParallelRootSplitDepth = depth;
        bs.EnableHalfBoardRestriction = ComputeHalfBoardRestriction();
        OnPropertyChanged(nameof(EnableHalfBoardRestriction));
    }

    private bool ComputeHalfBoardRestriction()
    {
        if (!ParsingUtils.TryParseInt(BoardSizeText, out var n)) return false;
        return NQueen.Kernel.Solvers.BitmaskSolverRunConfigurator.ComputeHalfBoardRestriction(
            n, SolutionMode, DisplayMode);
    }

    public bool EnableHalfBoardRestriction
    {
        get => ComputeHalfBoardRestriction();
        set
        {
            var auto = ComputeHalfBoardRestriction();
            if (_solver is NQueen.Kernel.Solvers.BitmaskSolver b)
                b.EnableHalfBoardRestriction = auto;
            OnPropertyChanged();
        }
    }

    public bool CanChangeStorageMode => !IsVisualized && IsInInputMode && SolutionMode != SolutionMode.Single;

    // --- Stop/Resume pause (Visualized Single mode, N <= 8 only) ---
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(PauseButtonLabel))]
    public partial bool IsPaused { get; set; }

    public string PauseButtonLabel => IsPaused ? "Resume" : "Stop";

    // The button exists only for the Visualized Single mode with N <= 8; hidden otherwise.
    public Visibility PauseButtonVisibility =>
        DisplayMode == DisplayMode.Visualize &&
        SolutionMode == SolutionMode.Single &&
        BoardSize <= SimulationSettings.MaxVisualizeSingleBoardSize
            ? Visibility.Visible
            : Visibility.Collapsed;
}
