namespace NQueen.Kernel.Solvers;

public partial class BitmaskSolver(ISolutionFormatter solutionFormatter,
    int maxDisplayedCount = SimulationSettings.MaxDisplayedCount) : ISolver, IDisposable
{

    public BitmaskSolver(ISolutionFormatter solutionFormatter, bool enableCap)
        : this(solutionFormatter, SimulationSettings.MaxDisplayedCount) => _capEnabled = enableCap;

    public BitmaskSolver(int boardSize, SolutionMode solutionMode, DisplayMode displayMode,
        ISolutionFormatter solutionFormatter, int maxSolutionsInOutput = SimulationSettings.MaxDisplayedCount)
        : this(solutionFormatter, maxSolutionsInOutput)
    {
        BoardSize = boardSize;
        SolutionMode = solutionMode;
        DisplayMode = displayMode;
        _capEnabled = true;
    }

    // ---------------- Public properties ----------------
    public int DelayInMillisec
    {
        get;
        set => field = value <= 0 ? 0 : Math.Max(NQueen.Domain.Settings.SimulationSettings.MinDelayInMilliseconds, value);
    }

    public int ProgressValue { get; set; }

    public int BoardSize { get; private set; }

    public SolutionMode SolutionMode { get; private set; }

    public DisplayMode DisplayMode { get; private set; }

    // Single internal cancellation source of truth for the solve loops: the per-call
    // CancellationToken threaded through SimulationContext. A default token is never
    // "cancellation requested", so direct Solve() callers and benchmarks that omit it
    // are unaffected.
    private bool IsCancellationRequested => _cancellation.IsCancellationRequested;

    // Cooperative pause for the animated Single/Visualize path: blocks the search loop while the
    // gate is reset (paused), leaving placed queens on the board, and returns when it is set
    // (resumed). A cancellation wakes the wait so the loop can observe IsCancellationRequested.
    private void WaitIfPaused()
    {
        var gate = _pauseGate;
        if (gate is null || gate.IsSet) return;
        try { gate.Wait(_cancellation); }
        catch (OperationCanceledException) { /* cancellation observed by the search loop */ }
    }

    /// <summary>When <see langword="true"/> (default), pushes queen-placement, solution-found, and
    /// progress notifications through the <see cref="SimulationContext"/> sinks during solving.
    /// Set to <see langword="false"/> in benchmarks or headless runs to eliminate notification overhead.</summary>
    public bool EnableEvents { get; set; } = true;

    /// <summary>Controls how All-mode solutions are stored.
    /// <see cref="ResultStorageMode.Materialize"/> collects sample solutions up to the display cap;
    /// <see cref="ResultStorageMode.CountOnly"/> skips allocation entirely.
    /// Overridden at runtime when <see cref="UseCountOnlyAllMode"/> is <see langword="true"/>.</summary>
    public ResultStorageMode AllStorageMode { get; set; } = ResultStorageMode.Materialize;

    /// <summary>Controls how Unique-mode solutions are stored.
    /// <see cref="ResultStorageMode.Materialize"/> collects sample solutions up to the display cap;
    /// <see cref="ResultStorageMode.CountOnly"/> skips allocation entirely.
    /// Overridden at runtime when <see cref="UseCountOnlyUniqueMode"/> is <see langword="true"/>.</summary>
    public ResultStorageMode UniqueStorageMode { get; set; } = ResultStorageMode.Materialize;

    /// <summary>When <see langword="true"/>, Unique mode counts solutions without materialising
    /// any <see cref="Solution"/> objects. Equivalent to setting
    /// <see cref="UniqueStorageMode"/> to <see cref="ResultStorageMode.CountOnly"/>.</summary>
    public bool UseCountOnlyUniqueMode { get; set; } = false;

    /// <summary>When <see langword="true"/>, All mode counts solutions without materialising
    /// any <see cref="Solution"/> objects. Equivalent to setting
    /// <see cref="AllStorageMode"/> to <see cref="ResultStorageMode.CountOnly"/>.</summary>
    public bool UseCountOnlyAllMode { get; set; } = false;

    /// <summary>Use the optional GPU backend for non-visual All or Unique CountOnly runs.</summary>
    public bool UseGpuCountOnly { get; set; }

    /// <summary>Optional GPU backend for All counting.</summary>
    public IGpuAllCounter? GpuAllCounter { get; set; }

    /// <summary>Optional GPU backend for Unique counting.</summary>
    public IGpuUniqueCounter? GpuUniqueCounter { get; set; }

    /// <summary>When <see langword="true"/> (default), the solver dispatches work across all
    /// logical cores via <see cref="System.Threading.Tasks.Parallel"/>.
    /// Set to <see langword="false"/> for reproducible single-threaded measurements.</summary>
    public bool UseParallel { get; set; } = true;

    /// <summary>Number of prefix columns fixed before the work is partitioned across threads.
    /// Higher values create more (smaller) tasks and typically improve load balancing for
    /// large N, at the cost of more task-scheduling overhead for small N.
    /// Ignored when <see cref="UseParallel"/> is <see langword="false"/>.
    /// Default is 1; recommended value for N ≥ 15 is 3.</summary>
    public int ParallelRootSplitDepth { get; set; } = 1;

    /// <summary>When <see langword="true"/>, the solver overrides <see cref="ParallelRootSplitDepth"/>
    /// with a value chosen automatically based on board size and available cores.</summary>
    public bool UseAdaptiveDepth { get; set; } = false;

    /// <summary>Opt #1 — When <see langword="true"/>, prunes prefixes whose canonical form
    /// is lexicographically greater than the current partial solution, eliminating
    /// symmetry-equivalent sub-trees early in the search.</summary>
    public bool EnablePrefixMinimalityPruning { get; set; } = false;

    /// <summary>Opt #14 — When <see langword="true"/>, prunes partial solutions whose
    /// horizontal reflection has already been (or will be) enumerated, halving the
    /// effective search space for boards with reflective symmetry.</summary>
    public bool EnablePartialReflectionPruning { get; set; } = false;

    /// <summary>When <see langword="true"/>, restricts the first-column queen to the top half
    /// of the board and doubles the count, exploiting vertical symmetry.
    /// Valid only for All mode (both CountOnly and Materialize); ignored for Unique and Single.
    /// Recommended for N ≥ 15.</summary>
    public bool EnableHalfBoardRestriction { get; set; } = false;

    /// <summary>Serializes calls on this solver instance, including installation of each call's context.</summary>
    /// <remarks>Per-call sinks, cancellation, and pause gate are cleared after the run. A CPU call already
    /// canceled at dispatch returns an empty result without notifications. If cancellation interrupts a sample
    /// phase before counting, retained samples are returned with an inferred count, not an exact total. Do not
    /// change solver configuration or dispose the instance while calls are in flight.</remarks>
    public Task<SimulationResults> GetSimResultsAsync(SimulationContext simContext) =>
        Task.Run(() =>
        {
            lock (_sync)
            {
                BoardSize = simContext.BoardSize;
                SolutionMode = simContext.SolutionMode;
                DisplayMode = simContext.DisplayMode;
                _onProgress = simContext.OnProgress;
                _cancellation = simContext.Cancellation;
                _onSolutionFound = simContext.OnSolutionFound;
                _onQueenPlaced = simContext.OnQueenPlaced;
                _pauseGate = simContext.PauseGate;
                try
                {
                    return Solve();
                }
                finally
                {
                    _onProgress = null;
                    _onSolutionFound = null;
                    _onQueenPlaced = null;
                    _cancellation = default;
                    _pauseGate = null;
                }
            }
        });

    // ---------------- Core Solve ----------------
    public SimulationResults Solve()
    {
        lock (_sync)
        {
            if (BoardSize <= 0)
                throw new InvalidOperationException("BoardSize must be >0.");
            if (BoardSize > BoardSettings.MaxBitmaskBoardSize)
                throw new NotSupportedException($"Bitmask solver supports boards up to {BoardSettings.MaxBitmaskBoardSize}. (Requested: {BoardSize})");
            bool allCountOnly = UseCountOnlyAllMode || AllStorageMode == ResultStorageMode.CountOnly;
            bool uniqueCountOnly = UseCountOnlyUniqueMode || UniqueStorageMode == ResultStorageMode.CountOnly;
            bool supportedGpuMode = (SolutionMode == SolutionMode.All && allCountOnly) ||
                                    (SolutionMode == SolutionMode.Unique && uniqueCountOnly);
            if (UseGpuCountOnly && (!supportedGpuMode || DisplayMode != DisplayMode.Hide || BoardSize is < 4 or > BoardSettings.MaxGpuCountBoardSize))
                throw new NotSupportedException($"GPU counting supports only All or Unique, Hide, CountOnly and board sizes 4 through {BoardSettings.MaxGpuCountBoardSize}.");
            if (UseGpuCountOnly && (SolutionMode == SolutionMode.All ? GpuAllCounter is null : GpuUniqueCounter is null))
                throw new InvalidOperationException("GPU counting is unavailable because no GPU backend is configured for the selected mode.");

            bool origEnableEvents = EnableEvents;

            ResetForSolve();
            Solution.ResetSequence();
            var sw = Stopwatch.StartNew();
            bool usedLookup = false;
            if (UseGpuCountOnly)
            {
                _solutionCount = SolutionMode == SolutionMode.All
                    ? GpuAllCounter!.Count(BoardSize, RaiseProgress, _cancellation)
                    : GpuUniqueCounter!.Count(BoardSize, RaiseProgress, _cancellation);
                _cancellation.ThrowIfCancellationRequested();
                RaiseProgress(100.0);
            }
            else switch (SolutionMode)
            {
                case SolutionMode.All or SolutionMode.Unique or SolutionMode.Single when IsCancellationRequested:
                    break;
                case SolutionMode.All:
                    HandleModeCommon(isUnique: false, countOnly: allCountOnly, ref usedLookup);
                    break;
                case SolutionMode.Unique:
                    HandleModeCommon(isUnique: true, countOnly: uniqueCountOnly, ref usedLookup);
                    break;
                case SolutionMode.Single:
                    SolveSingleMode();
                    break;
                default:
                    throw new NotSupportedException($"Unsupported SolutionMode {SolutionMode}");
            }
            sw.Stop();

            // Restore event flag. Count-only paths intentionally keep progress enabled so the
            // terminal 100% notification reaches the UI; they do not materialize solutions, so
            // there is no per-solution event overhead to suppress.
            EnableEvents = origEnableEvents;

            var results = BuildResults(sw.Elapsed);
            if (usedLookup)
                return new SimulationResults(results.Solutions, _solutionCount, Math.Round(sw.Elapsed.TotalSeconds, 1));
            return results;
        }
    }

    // Unified handler for Unique/All
    private void HandleModeCommon(bool isUnique, bool countOnly, ref bool usedLookup)
    {
        // Attempt lookup first when board size >= global threshold
        if (BoardSize >= NQueen.Domain.Settings.SimulationSettings.LookupThresholdN)
        {
            ulong lookup = isUnique ? ExpectedSolutionCounts.GetUnique(BoardSize) : ExpectedSolutionCounts.GetAll(BoardSize);
            if (lookup > 0)
            {
                _solutionCount = lookup;
                usedLookup = true;
                if (countOnly)
                {
                    RaiseProgress(100.0);
                    return; // done
                }
                // Materialize sample solutions using lookup (fast path)
                SampleMaterializeUsingLookup(isUnique);
                return;
            }
        }

        // Below threshold OR lookup unavailable: enumeration path
        if (countOnly)
        {
            if (isUnique)
            {
                _solutionCount = CountUniqueAdaptive(BoardSize);
            }
            else
            {
                // Auto-tune All count-only for performance
                if (BoardSize >= SimulationSettings.ParallelAllMaterializeAutoEnableThresholdN)
                {
                    EnablePrefixMinimalityPruning = false;
                    EnablePartialReflectionPruning = false;
                    UseAdaptiveDepth = true;
                    ParallelRootSplitDepth = 3;
                }

                EnumerateAllAdaptive(countOnly: true);
            }
            RaiseProgress(100.0);
            return;
        }

        // Materialization path: adaptive enumeration per mode. The animated Visualize path is
        // mode-agnostic (one shared two-phase method); only the non-visual materialize differs.
        if (DisplayMode == DisplayMode.Visualize)
            EnumerateVisualizeAdaptive(isUnique);
        else if (isUnique)
            ExecuteUniqueModeUnified();
        else
            EnumerateAllAdaptive(countOnly: false);
    }

    // Two-phase animated Visualize path shared by All and Unique modes.
    //   Phase 1 — animated full-board DFS: streams QueenPlaced/SolutionFound and collects up to
    //             `cap` display samples, then stops early once the cap is reached. In Unique mode
    //             only identity-canonical boards (fundamental solutions) are kept.
    //   Phase 2 — exact total via the fast mode-specific counter (no animation).
    // Stopping Phase 1 at the cap is essential: while visualizing, the engine sleeps
    // DelayInMillisec between every placement (including backtracks), so continuing the animated
    // pass past the cap would make the run unusably slow. Visualization is capped at
    // MaxVisualizeBoardSize (N <= 10), so the silent Phase-2 count is effectively instant.
    private void EnumerateVisualizeAdaptive(bool isUnique)
    {
        int N = BoardSize;
        int cap = Math.Max(1, _maxDisplayedCount);
        int materialized = 0;

        _solutions.Clear();
        _eventsSuppressedAfterCap = false;
        _solutionCount = 0;

        // Phase 1: animation + sample collection
        BitmaskSearchEngine.Run(new BitmaskSearchEngine.Request(
            BoardSize: N,
            RestrictFirstCol: false,
            EnhancedSymmetry: false,
            AggressiveSymmetry: false,
            CountOnly: false,
            DisplayMode,
            DelayInMillisec: DelayInMillisec,
            IsCanceled: () => IsCancellationRequested,
            ReportProgress: RaiseProgress,
            OnQueenPlaced: m => RaiseQueenPlaced(m, N),
            OnSolution: rowsFound =>
            {
                if (!ValidateRows(rowsFound)) return false;
                // Unique mode shows fundamental solutions only — skip rotations/reflections.
                if (isUnique && !SymmetryHelper.IsIdentityCanonical(rowsFound, _scratchBuffer!)) return false;

                if (materialized < cap)
                {
                    // Store the ACTUAL board (raw packing) so each listbox sample renders its own
                    // placement. For All this preserves the distinct variants; for Unique the board
                    // is already identity-canonical, so PackRows equals its canonical key.
                    var packed = SymmetryHelper.PackRows(rowsFound);
                    _solutions.Add((packed, rowsFound.Length));
                    materialized++;

                    RaiseSolutionFound(rowsFound, N);

                    if (materialized >= cap)
                    {
                        _eventsSuppressedAfterCap = true;
                        return true; // cap reached — stop Phase 1 early
                    }
                }

                return false;
            }
        ));

        if (IsCancellationRequested) return;

        // Phase 2: exact total via the fast mode-specific counter (no animation). Unique uses the
        // half-board CountUniqueAdaptive (~2x fewer nodes); All uses the symmetry-reduced bitboard.
        _solutionCount = isUnique
            ? CountUniqueAdaptive(N)
            : (ulong)BitboardNQueenSolver.CountSolutions(N, parallel: UseParallel);
        RaiseProgress(100.0);
    }

    // ------------ private fields and helpers ------------
    private readonly ISolutionFormatter _formatter = solutionFormatter ?? throw new ArgumentNullException(nameof(solutionFormatter));
    private readonly List<(UInt128 packed, int boardSize)> _solutions = [];
    private readonly List<int[]> _largeBoardRawSolutions = [];
    private ulong _solutionCount;
    private IProgress<ProgressInfo>? _onProgress;
    private IProgress<SolutionFoundInfo>? _onSolutionFound;
    private ChannelWriter<QueenPlacedInfo>? _onQueenPlaced;
    private CancellationToken _cancellation;
    private ManualResetEventSlim? _pauseGate;
    private readonly bool _capEnabled = true;
    private readonly int _maxDisplayedCount = maxDisplayedCount;
    private volatile bool _eventsSuppressedAfterCap;
    private bool _disposed;
    private int[]? _scratchBuffer;

    private void ResetForSolve()
    {
        _solutions.Clear();
        _largeBoardRawSolutions.Clear();
        _solutionCount = 0;
        _eventsSuppressedAfterCap = false;
        _scratchBuffer = (_scratchBuffer == null || _scratchBuffer.Length < BoardSize * 8)
            ? new int[BoardSize * 8]
            : _scratchBuffer;
    }

    private SimulationResults BuildResults(TimeSpan elapsed)
    {
        var cap = (_capEnabled ? _maxDisplayedCount : 0);
        var resultSolutions = new List<Solution>(_solutions.Count + _largeBoardRawSolutions.Count);
        int idx = 1;

        foreach (var tup in (cap > 0 && _solutions.Count > cap ? _solutions.Take(cap) : _solutions))
        {
            var packed = tup.packed;
            var boardSize = tup.boardSize;
            if (boardSize <= 0) continue;
            if (boardSize <= 25)
            {
                resultSolutions.Add(new Solution(packed, boardSize, _formatter, idx));
                idx++;
            }
        }

        foreach (var raw in _largeBoardRawSolutions)
        {
            if (cap > 0 && idx > cap) break;
            resultSolutions.Add(new Solution(raw, _formatter, idx));
            idx++;
        }

        _largeBoardRawSolutions.Clear();
        var elapsedSeconds = Math.Round(elapsed.TotalSeconds, 1);
        if (IsCancellationRequested && _solutionCount < (ulong)resultSolutions.Count)
            return new SimulationResults(resultSolutions, elapsedSeconds);
        return new SimulationResults(resultSolutions, _solutionCount, elapsedSeconds);
    }

    private bool ValidateRows(int[] rows)
    {
        bool ok = rows.Length == BoardSize;
        Debug.Assert(ok, $"[BitmaskSolver] Invalid solution rows length={rows.Length}, BoardSize={BoardSize}");
        return ok;
    }

    // ---------------- Notification seam (Stage 0) ----------------
    // Single chokepoint for every solver notification. Centralising the gate here makes the
    // EnableEvents policy uniform (a disabled progress sink reports nothing, terminal 100%
    // included) and turns every later sink-migration stage into a one-helper-body change.

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private void RaiseProgress(double percent)
    {
        if (EnableEvents && (UseGpuCountOnly || percent < 100.0 || !IsCancellationRequested))
            _onProgress?.Report(new ProgressInfo(percent));
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private void RaiseQueenPlaced(ReadOnlyMemory<int> rows, int boardSize)
    {
        if (EnableEvents && !_eventsSuppressedAfterCap)
            // The channel drain is deferred to the UI DispatcherTimer, so the prefix MUST be copied;
            // rows wraps a reused DFS buffer that the solver mutates immediately after this returns.
            _onQueenPlaced?.TryWrite(new QueenPlacedInfo(new Memory<int>(rows.ToArray()), boardSize, 0));
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private void RaiseSolutionFound(int[] rows, int boardSize)
    {
        if (EnableEvents && !_eventsSuppressedAfterCap)
            _onSolutionFound?.Report(new SolutionFoundInfo(new Memory<int>(rows), boardSize, 0));
    }

    public void Dispose()
    {
        Dispose(true);
        GC.SuppressFinalize(this);
    }

    protected virtual void Dispose(bool disposing)
    {
        if (_disposed) return;
        if (disposing)
        {
            _solutions.Clear();
            _largeBoardRawSolutions.Clear();
            _onProgress = null;
            _onSolutionFound = null;
            _onQueenPlaced = null;
        }
        _disposed = true;
    }

    private readonly Lock _sync = new();

    // Ensures the thread-pool minimum is raised to the available core count at most once
    // per process; repeated calls are no-ops.
    private static int s_minThreadsSet = 0;
    private static void EnsureMinThreads()
    {
        if (Interlocked.CompareExchange(ref s_minThreadsSet, 1, 0) == 0)
        {
            int cores = Environment.ProcessorCount;
            ThreadPool.SetMinThreads(cores, cores);
        }
    }
}
