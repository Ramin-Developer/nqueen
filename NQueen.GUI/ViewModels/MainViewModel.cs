namespace NQueen.GUI.ViewModels;

public sealed partial class MainViewModel :
    ObservableObject, INotifyDataErrorInfo, IDisposable
{
    // --- Constructor ---
    public MainViewModel(
        ISolver solver,
        IDispatcher dispatcher,
        ISaveFileDialogService saveFileService,
        ISolutionFormatter solutionFormatter)
    {
        _solver = solver ??
            throw new ArgumentNullException(nameof(solver));

        _uiDispatcher = dispatcher ??
            throw new ArgumentNullException(nameof(dispatcher));

        _saveFileService = saveFileService ??
            throw new ArgumentNullException(nameof(saveFileService));

        _solutionFormatter = solutionFormatter ??
            throw new ArgumentNullException(nameof(solutionFormatter));

        InputViewModel = new InputViewModel(SolutionMode.Unique);
        CancellationTokenSource = new CancellationTokenSource();
        ChessboardVm = new ChessboardViewModel();

        SimulateCommand = new AsyncRelayCommand(SimulateAsync, CanSimulate);
        SaveCommand = new RelayCommand(Save, CanSave);
        CancelCommand = new RelayCommand(Cancel, CanCancel);
        TogglePauseCommand = new RelayCommand(TogglePause, CanTogglePause);

        Initialize();
    }

    // --- Public Properties ---
    public int BoardSize =>
        ParsingUtils.TryParseInt(BoardSizeText, out var boardSize)
            ? boardSize
            : _lastValidBoardSize;

    public string ResultLabel =>
        ShouldShowCappedSolutionLabel()
            ? SolutionFormatter.UpdateSolutionLabel(SolutionMode)
            : "Solutions";

    private bool ShouldShowCappedSolutionLabel() =>
        SolutionMode == SolutionMode.Single || SelectedStorageMode == ResultStorageMode.Materialize;

    public ChessboardViewModel ChessboardVm { get; set; }

    public IAsyncRelayCommand SimulateCommand { get; private set; }

    public IRelayCommand SaveCommand { get; private set; }

    public IRelayCommand CancelCommand { get; private set; }

    public IRelayCommand TogglePauseCommand { get; private set; }

    public event EventHandler<DataErrorsChangedEventArgs>? ErrorsChanged;

    public event EventHandler? SimulationCompleted;

    public bool HasErrors => _errors.Count != 0;

    // --- Public Methods ---
    public IEnumerable GetErrors(string? propertyName)
    {
        if (string.IsNullOrEmpty(propertyName))
            return _errors.Values
                .SelectMany(errors => errors);

        return _errors.TryGetValue(propertyName, out var propertyErrors)
            ? propertyErrors
            : Enumerable.Empty<string>();
    }

    public void ResetChessboard(double boardDimension)
    {
        // Treat "DisplayMode=Visualize && BoardSize > MaxVisualizeBoardSize" exactly like
        // any other invalid input: do NOT mutate the current board (prevents distortion).
        // Also skip if parse fails or base validator fails.
        if (!ParsingUtils.TryParseInt(BoardSizeText, out var parsedSize))
            return;

        var baseValidationOk = InputViewModel.ValidateBoardSize(BoardSizeText).IsValid;
        int visualizeMax = SolutionMode == SolutionMode.Single ? 8 : 10;
        var visualizationInvalid =
            DisplayMode == DisplayMode.Visualize &&
            parsedSize > visualizeMax;

        if (!baseValidationOk || visualizationInvalid)
            return; // Leave existing board state untouched (matches invalid input behavior).

        // At this point the combination is valid; proceed with a proper rebuild.
        ChessboardVm.ClearImages();
        ChessboardVm.WindowWidth = boardDimension;
        ChessboardVm.WindowHeight = boardDimension;
        ChessboardVm.CreateSquares(parsedSize);

        IsIdle = true;
        IsSimulating = false;
    }

    public void Dispose()
    {
        Dispose(true);
        GC.SuppressFinalize(this);
    }

    // --- Private Methods ---
    private void Dispose(bool disposing)
    {
        if (_disposed)
            return;

        if (disposing)
        {
            _disposed = true;
            if (_simulationInFlight)
            {
                IsPaused = false;
                _pauseGate?.Set();
                CancellationTokenSource?.Cancel();
                IsSimulating = false;
                IsSingleRunning = false;
                StopVisualizationTimer();
            }
            else
            {
                CancellationTokenSource?.Dispose();
                _pauseGate?.Dispose();
                _pauseGate = null;
                _batchedSolutions.Clear();
            }

            StopProgressHeartbeat();
            SelectedSolution = null;
            SimulationResults = new SimulationResults([], 0);
            ObservableSolutions.Clear();
            ChessboardVm?.Squares.Clear();

            // Marking large objects for garbage collection
            CancellationTokenSource = null!;
            ChessboardVm = null!;
            InputViewModel = null!;
        }
        else
        {
            _disposed = true;
        }
    }

    private void Initialize(
        int boardSize = BoardSettings.DefaultBoardSize,
        SolutionMode solutionMode = SimulationSettings.DefaultSolutionMode,
        DisplayMode displayMode = SimulationSettings.DefaultDisplayMode)
    {
        InputViewModel = new InputViewModel(solutionMode);
        BoardSizeText = boardSize.ToString();
        SolutionMode = solutionMode;
        DisplayMode = displayMode;

        // Explicitly validate BoardSizeText to ensure errors are captured.
        ValidateProperty(nameof(BoardSizeText));

        IsIdle = true;
        IsInInputMode = true;
        IsSimulating = false;
        IsOutputReady = false;
        NoOfSolutions = NumericUtils.FormatWithSpaceSeparator(ObservableSolutions.Count);

        DelayInMilliseconds = SimulationSettings.DefaultDelayInMilliseconds;
        ProgressVisibility = Visibility.Collapsed;
        ProgressLabelVisibility = Visibility.Collapsed;

        // Set default storage modes (GUI favors CountOnly for initial memory footprint)
        _allStorageMode = ResultStorageMode.CountOnly;
        _uniqueStorageMode = ResultStorageMode.CountOnly;
        OnPropertyChanged(nameof(SelectedStorageMode));
        ApplyStorageModesToSolver();
    }

    // --- Private Fields ---
    private readonly Dictionary<string, List<string>> _errors = [];

    private int _lastValidBoardSize = BoardSettings.DefaultBoardSize;

    private InputViewModel InputViewModel { get; set; }

    private volatile bool _disposed;
    private bool _simulationInFlight;
    private volatile object? _activeProgressRun;

    private CancellationTokenSource CancellationTokenSource { get; set; }

    // Signaled = running, reset = paused. Created per-run in SimulateAsync only for the
    // Visualized Single (N <= 8) path; null for every other mode/size so nothing can block.
    private ManualResetEventSlim? _pauseGate;

    private readonly ISolver _solver;

    private readonly IDispatcher _uiDispatcher;

    private readonly ISaveFileDialogService _saveFileService;

    private readonly ISolutionFormatter _solutionFormatter;
}
