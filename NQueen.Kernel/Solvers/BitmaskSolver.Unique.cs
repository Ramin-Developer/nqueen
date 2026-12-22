namespace NQueen.Kernel.Solvers;

public partial class BitmaskSolver
{
    // Consolidated Unique mode executor: handles both large-board symmetry-pruned and small-board canonical enumeration.
    private void ExecuteUniqueModeUnified()
    {
        int boardSize = BoardSize;
        int cap = _capEnabled ? _maxDisplayedCount : int.MaxValue;
        _solutions.Clear();
        _eventsSuppressedAfterCap = false;
        _solutionCount = 0;
        List<(UInt128 packed, int boardSize)> packedSample = [];
        int materialized = 0;

        if (boardSize >= SimulationSettings.LargeBoardSymmetryPruningThreshold)
        {
            // Two-phase approach (mirrors CollectAllSamplesAndCountParallel in All mode):
            //   Phase 1 - collect up to cap canonical samples via an early-exit DFS (milliseconds).
            //   Phase 2 - count using CountUniqueSymmetryClass, the same algorithm
            //             used by the CountOnly path.
            CollectUniqueSamplesDFS(boardSize, Math.Max(1, cap), packedSample, ref materialized);
            if (!IsCancellationRequested)
                _solutionCount = CountUniqueSymmetryClass(boardSize);
        }
        else if (_capEnabled)
        {
            // Small capped boards: the count is known, so only the display sample is needed;
            // an early-exit DFS avoids enumerating every solution.
            _solutionCount = ExpectedSolutionCounts.GetUnique(boardSize);
            CollectUniqueSamplesDFS(boardSize, Math.Max(1, cap), packedSample, ref materialized);
        }
        else
        {
            // Small boards: known counts available; set SolutionsCount to the full unique count.
            ulong known = ExpectedSolutionCounts.GetUnique(boardSize);
            _solutionCount = known;

            // Enumerate to materialize up to cap unique canonical solutions; never stop early.
            BitmaskSearchEngine.Run(new BitmaskSearchEngine.Request(
                BoardSize: boardSize,
                RestrictFirstCol: true,            // half-board roots
                EnhancedSymmetry: false,
                AggressiveSymmetry: false,
                CountOnly: false,                  // need solutions to filter canonical representatives
                DisplayMode: DisplayMode.Hide,
                DelayInMillisec: 0,
                IsCanceled: () => IsCancellationRequested,
                ReportProgress: _ => { },
                OnQueenPlaced: _ => { },
                OnSolution: rows =>
                {
                    if (!ValidateRows(rows)) return false;
                    if (!SymmetryHelper.IsIdentityCanonical(rows, _scratchBuffer!))
                        return false;

                    if (materialized < Math.Max(1, cap))
                    {
                        var packed = boardSize <= 25
                            ? SymmetryHelper.GetCanonicalKey(rows, _scratchBuffer!, out _)
                            : 0;
                        packedSample.Add((packed, boardSize));
                        materialized++;
                        if (materialized >= cap && _capEnabled)
                        {
                            _eventsSuppressedAfterCap = true;
                            // Keep enumerating without raising further events; do not stop early.
                        }
                    }
                    return false; // continue enumeration until completion
                }
            ));
        }

        _solutions.AddRange(packedSample);
        RaiseProgress(100.0);
    }

    // Phase 1 of the two-phase Unique Materialize path for large boards (N >= 16).
    // Runs a sequential DFS over all N root rows and stops as soon as cap *canonical*
    // solutions are stored.  Canonical identity is verified via IsIdentityCanonical so
    // every solution stored is a genuine unique representative � not a rotation or
    // reflection of another.  Cost is negligible (milliseconds) because cap is tiny (5).
    private void CollectUniqueSamplesDFS(int N, int cap,
        List<(UInt128 packed, int boardSize)> target, ref int materialized)
    {
        ulong mask = N == 64 ? ulong.MaxValue : (1UL << N) - 1UL;
        int[] rows = new int[N];
        Array.Fill(rows, -1);
        int localMaterialized = materialized; // local copy � ref params can't be captured

        DFS(0, 0UL, 0UL, 0UL);

        materialized = localMaterialized; // write back

        void DFS(int col, ulong cols, ulong d1, ulong d2)
        {
            if (localMaterialized >= cap || IsCancellationRequested) return;
            if (col == N)
            {
                if (!SymmetryHelper.IsIdentityCanonical(rows, _scratchBuffer!))
                    return;

                // N <= 25: store the packed canonical key in `target` (rendered by BuildResults).
                // N > 25 (lookup range up to 29): the packed key would be 0 and BuildResults skips
                // such entries, so store the raw rows in _largeBoardRawSolutions instead — exactly
                // as CollectAllSampleSolutionsDFS does.
                if (N <= 25)
                {
                    var packed = SymmetryHelper.GetCanonicalKey(rows, _scratchBuffer!, out _);
                    target.Add(((UInt128)packed, N));
                }
                else
                {
                    var copy = new int[N];
                    Array.Copy(rows, copy, N);
                    _largeBoardRawSolutions.Add(copy);
                }
                RaiseSolutionFound(rows, N);
                localMaterialized++;
                if (localMaterialized >= cap)
                    _eventsSuppressedAfterCap = true;
                return;
            }
            ulong avail = ~(cols | d1 | d2) & mask;
            while (avail != 0 && localMaterialized < cap && !IsCancellationRequested)
            {
                ulong bit = avail & (ulong)-(long)avail;
                avail ^= bit;
                rows[col] = BitOperations.TrailingZeroCount(bit);
                DFS(col + 1, cols | bit, (d1 | bit) << 1, (d2 | bit) >> 1);
            }
            rows[col] = -1;
        }
    }
}
