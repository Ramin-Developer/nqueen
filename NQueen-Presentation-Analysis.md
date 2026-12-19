# NQueen Presentation Analysis

## 1. Executive summary

NQueen is a desktop-and-console implementation of the N-Queens problem for .NET 11. It finds one valid arrangement, enumerates symmetry-reduced unique arrangements, or enumerates all arrangements, while keeping the same solver available to WPF and Console front ends.

The current application combines a bitmask backtracking kernel, symmetry and precomputed-count optimizations, parallel work partitioning, an animated WPF interface, a headless Console runner, BenchmarkDotNet performance checks, and broad unit/ViewModel test coverage. The principal engineering story is the evolution from a simple exhaustive search toward a resource-aware solver that separates counting from solution retention and adapts work to board size and display mode.

## 2. What the application does today

The application places N queens on an N x N board so that no two queens share a row, column or diagonal. A user can:

- choose the board size;
- choose Single, Unique or All solution mode;
- choose animated visualization or hidden/result-only execution;
- keep a small set of solution examples or count without retaining solutions;
- observe progress and elapsed time;
- pause/resume a supported visualization, cancel a run, and save results;
- optionally use a CUDA backend for eligible All/Unique CountOnly runs.

**Verified:**

- Purpose and modes: `README.md` - project overview and feature table.
- WPF UI: `NQueen.GUI/NQueen.GUI.csproj` - net11.0-windows WPF project.
- Console: `NQueen.Console/NQueen.ConsoleApp.csproj` - .NET 11 executable.

## 3. The N-Queens problem

The N-Queens problem asks for arrangements of N queens on an N x N chessboard with no pair able to attack one another. It starts simply, but the number of partial arrangements grows rapidly. Larger boards create more choices, more invalid branches, more memory pressure and longer counting runs.

The project does not model only N=8: it supports board sizes across the solver, tests and precomputed data, with mode-specific limits described below.

## 4. Solution modes

| Mode | Meaning | Current behavior |
|---|---|---|
| **Single** | Find one valid arrangement | Returns a first valid placement; non-visual medium/large boards use a curated lookup or constructive solution. |
| **Unique** | Count or display one representative from each symmetry class | Treats rotations/reflections as the same fundamental solution. |
| **All** | Count or display every distinct board arrangement | Includes arrangements that are symmetry-equivalent to other arrangements. |

**Limits and lookup behavior (Verified):**

- General bitmask solver limit: 64 by a single-ulong implementation.
- Practical mode limits: Single 37, Unique 25, All 25.
- CPU CountOnly enumeration: N <= 20. N >= 21 uses published counts from the lookup table when available.
- GPU CountOnly: N=4 through 21 for All or Unique, Hide mode only.
- Known counts are stored for N=1 through 27 in `ExpectedSolutionCounts`.
- Materialized storage is capped at 5 examples by default.

Materialize stores example boards; CountOnly avoids solution-object allocation and reports only the count. For All/Unique at N >= 21, the lookup path can return a count immediately and then collect only a few display samples.

Evidence:

- `NQueen.Domain/Settings/BoardSettings.cs -> BoardSettings` - size limits and GPU/CPU thresholds.
- `NQueen.Domain/Settings/SimulationSettings.cs -> SimulationSettings` - lookup threshold and display cap.
- `NQueen.Domain/Utils/ExpectedSolutionCounts.cs -> ExpectedSolutionCounts` - counts for N=1..27.
- `NQueen.Kernel/Solvers/BitmaskSolver.cs -> BitmaskSolver.Solve/HandleModeCommon` - lookup and enumeration dispatch.
- `NQueen.Kernel/Solvers/BitmaskSolver.Single.cs -> BitmaskSolver.SolveSingleMode` - lookup, constructive and fallback Single paths.

## 5. Basic algorithm

The solver uses backtracking. It places queens column by column, tests whether a row is currently available, and moves to the next column only when that row is free from an existing column, diagonal or reverse-diagonal conflict.

Bitmasks represent columns and both diagonal directions as sets of occupied positions. This makes conflict checking and candidate selection compact and fast. When no row remains in a branch, the search records a solution or counts a leaf.

For Unique mode, symmetry representatives are checked so arrangements related by rotation or reflection are counted once. All mode retains or counts each distinct arrangement.

Evidence:

- `NQueen.Kernel/Solvers/BitmaskSearchEngine.cs -> BitmaskSearchEngine.Run` - backtracking engine.
- `NQueen.Kernel/Solvers/Engines/SearchHelpers.cs -> SearchHelpers` - canonical/symmetry checks.
- `NQueen.Domain/Utils/SymmetryHelper.cs -> SymmetryHelper` - symmetry canonicalization.

## 6. Main engineering challenges and solutions

### Count versus retain solutions

- **Challenge:** storing every solution consumes substantial memory and UI/collection work.
- **Idea:** CountOnly completes the count without materializing solution objects; Materialize keeps only a capped sample.
- **Consequence:** large runs can remain focused on the result count rather than millions of board layouts.

Evidence: `NQueen.Kernel/Solvers/BitmaskSolver.cs -> BitmaskSolver.AllStorageMode/UniqueStorageMode/HandleModeCommon`.

### Precomputed and constructive paths

- **Challenge:** repeated known counts and first-solutions should not require a full search.
- **Idea:** use published counts for N>=21 and a constructive algorithm or curated board for fast Single results.
- **Consequence:** some common or very large requests avoid enumeration and return quickly.

Evidence: `NQueen.Domain/Utils/ExpectedSolutionCounts.cs -> ExpectedSolutionCounts`; `NQueen.Kernel/Solvers/BitmaskSolver.Single.cs -> SolveSingleMode`; `NQueen.Kernel/Solvers/BitmaskSolver.Materialize.cs -> GenerateConstructiveSolution`.

### Symmetry and search-space reduction

- **Challenge:** all arrangements include many rotations/reflections.
- **Idea:** canonical representatives and half-board restrictions reduce redundant traversal.
- **Consequence:** Unique and All counting can require fewer leaf or node evaluations than plain enumeration.

Evidence: `NQueen.Kernel/Solvers/BitmaskSolver.SymmetryClass.cs -> CountUniqueSymmetryClass/CountAllSymmetryClass`; `NQueen.Kernel/Solvers/BitmaskSolver.All.cs -> EnumerateAllAdaptive`.

### Two-phase examples and counting

- **Challenge:** Materialize paths need both examples and an accurate total.
- **Idea:** quickly collect a few early examples, then run a separate fast counter for the total.
- **Consequence:** All/Unique materialization is not slowed by retaining every solution.

Evidence: `NQueen.Kernel/Solvers/BitmaskSolver.All.cs -> CollectAllSamplesAndCountParallel`; `NQueen.Kernel/Solvers/BitmaskSolver.Unique.cs -> CollectUniqueSamplesDFS/ExecuteUniqueModeUnified`.

### Parallel execution

- **Challenge:** large counts can take too long on one core.
- **Idea:** partition a small number of prefix columns into independent work items and process them concurrently. The split depth adapts by board size.
- **Consequence:** larger runs can use available cores, while visualized and Single paths remain controlled or sequential where necessary.

Evidence: `NQueen.Kernel/Solvers/BitmaskSolverRunConfigurator.cs -> Configure/ComputeUseParallel/ComputeParallelRootSplitDepth`; `NQueen.Kernel/Solvers/Engines/BitmaskParallelEngine.Unique.cs -> RunUnique`.

### Progress, cancellation and animation

- **Challenge:** long searches must remain responsive and cancellable.
- **Idea:** the kernel accepts per-run progress, solution and queen-placement sinks plus cancellation and pause state.
- **Consequence:** the WPF UI can report progress, render partial boards and stop or pause supported runs without rewriting solver state.

Evidence: `NQueen.Domain/Context/SimulationContext.cs -> SimulationContext`; `NQueen.GUI/ViewModels/MainViewModel.Commands.cs -> SimulateAsync/Cancel/TogglePause`.

## 7. Parallel processing

Parallel execution is enabled for hidden/configured solver runs according to board size and mode. Prefix columns are fixed to create independent tasks; threads search their assigned prefixes and combine the final counts. The Unique implementation uses partitioned work and thread-local structures, while All counting uses the optimized counter path.

Parallelism is not used for visualized execution, so animation remains ordered and deterministic. It is also avoided or adapted for smaller cases where scheduling costs could outweigh gains.

Evidence:

- `NQueen.Kernel/Solvers/BitmaskSolverRunConfigurator.cs -> BitmaskSolverRunConfigurator`.
- `NQueen.Kernel/Solvers/Engines/BitmaskParallelEngine.Unique.cs -> RunUnique`.
- `NQueen.Kernel/Solvers/BitmaskSolver.cs -> UseParallel/ParallelRootSplitDepth`.

## 8. High-level architecture

A presentation diagram can use four layers:

1. **Domain** - settings, modes, interfaces, context records and known counts.
2. **Kernel** - `BitmaskSolver`, search engine, symmetry counters and parallel execution.
3. **Front ends** - WPF MVVM application and Console runner.
4. **Support** - optional CUDA counter, Shared utilities, benchmarks and test projects.

Both front ends compose the same kernel through dependency injection and share `BitmaskSolverRunConfigurator`, preserving mode and storage behavior. The WPF UI adds visualization, progress, pause/cancel, save and GPU selection. The Console provides scripted and interactive execution. Test projects exercise the Domain, Kernel, Console and WPF behavior separately.

Evidence:

- Solution project list: `NQueen.slnx`.
- `NQueen.Kernel/Services/SolverServiceCollectionExtensions.cs -> AddBitmaskSolverServices`.
- `NQueen.GUI/Infrastructure/GuiServiceCollectionExtensions.cs -> AddGuiServices`.
- `NQueen.Console/Services/ConsoleServiceCollectionExtensions.cs -> AddNQueenServices`.
- `NQueen.Kernel/Solvers/BitmaskSolverRunConfigurator.cs -> Configure`.

## 9. User-facing capabilities

Verified current controls and outputs include:

- board-size input;
- solution-mode selection;
- visualization/hide display selection;
- visualization delay slider;
- Materialize/CountOnly storage selection;
- opt-in NVIDIA GPU selection for eligible CountOnly runs;
- Simulate, Cancel and supported Stop/Resume actions;
- progress bar and progress label;
- solution list and selected-solution details;
- solution count, elapsed time and memory consumption;
- animated queen-placement chessboard;
- saving displayed results.

Evidence:

- `NQueen.GUI/Views/InputPanel.xaml` - board, mode, display, storage and GPU controls.
- `NQueen.GUI/Views/SimulationPanel.xaml` - simulate, cancel, pause and progress controls.
- `NQueen.GUI/Views/SolutionListPanel.xaml` - solution list.
- `NQueen.GUI/Views/SelectedSolutionBar.xaml` - selected arrangement.
- `NQueen.GUI/Views/SolutionSummaryPanel.xaml` - count/time/memory summary.
- `NQueen.GUI/ViewModels/MainViewModel.Commands.cs -> MainViewModel.SimulateAsync/Cancel/TogglePause/Save`.

## 10. Testing and quality

The repository contains separate Unit and ViewModel test projects using xUnit and Shouldly, with shared test infrastructure. Tests cover solver modes, counts, symmetry, cancellation, concurrency, storage, progress, GUI state, visualization, validation and service registration.

Current repository evidence shows:

- Visual Studio Test Explorer currently reports 667 passed + 18 not-run Unit tests (685 discovered) and 238 passed ViewModel tests.
- A repository roadmap records the latest full unfiltered run as 866/866 overall (639 Unit + 227 ViewModel) and a later ViewModel suite as 238/238. These are historical snapshots, not a guarantee of the current live Test Explorer state.
- Latest recorded merged fast-subset coverage: 94.4% line / 82.6% branch overall including TestShared, and 94.2% / 79.8% for GUI, measured 2026-12-02 from 773 fast tests.

Coverage qualification: `CoverageReport/Cobertura.xml` in the current workspace reports an older 77.1% line / 59.6% branch snapshot. Therefore the 94.4/82.6 figures are repository-documented evidence but are not confirmed by this workspace's current Cobertura file; a fresh coverage run would be the final presentation value.

Evidence:

- `NQueen.UnitTests/NQueen.UnitTests.csproj` - unit-test dependencies and project references.
- `NQueen.ViewModelTests/NQueen.ViewModelTests.csproj` - WPF/ViewModel test dependencies.
- `docs/ROADMAP.md -> Current State` - test and coverage snapshots.
- `CHANGELOG.md -> Fast-subset coverage refresh` - coverage context and limitations.

## 11. Performance and benchmarking

Numerical performance is available, but the audience should be told which results are controlled BenchmarkDotNet measurements, manual measurements or GPU explorations.

### Historical BenchmarkDotNet baseline

The benchmark guide records an older .NET 10 profile measured on an i7-14700K:

| Profile | N | Result |
|---|---:|---:|
| Unique CountOnly | 16 | 183.3 ms |
| Unique CountOnly | 17 | 1,454.0 ms |
| Unique CountOnly | 18 | 9,093.3 ms |
| All CountOnly | 16 | 139.6 ms |
| All CountOnly | 18 | 7,056.0 ms |

These measurements predate later solver changes and are not a current release baseline.

### .NET 11 comparison context

A temporary N=16-18 CountOnly comparison reported small, workload-dependent differences; a repeated N=17 All run averaged approximately 1.3% faster on .NET 11. It did not isolate C# language-version effects.

### Console/GUI parity

At N=16, the benchmark guide reports matched kernel behavior and allocations for direct Console-style Solve and GUI-style async + sinks. GUI-style overhead was roughly 3-13 microseconds on sub-millisecond runs and was within noise at larger sizes.

### GPU status

An optional CUDA backend exists for All/Unique CountOnly N=4-21. Repository evidence includes many local RTX 4060 experiments, but the GPU work is marked experimental and has unverified GUI cancellation/watchdog and cross-device behavior. No GPU result should be presented as a controlled cross-platform benchmark without repeating the named environment and count validation.

Evidence:

- `NQueen.Benchmarking/README.md -> Historical local profile baseline` - N=16-18 baseline context.
- `NQueen.Benchmarking/README.md -> .NET 11 upgrade measurements` - runtime comparison limitations.
- `NQueen.Benchmarking/README.md -> Console vs GUI invocation parity` - front-end parity results.
- `NQueen.GpuSpike/README.md` - CUDA measurements and limitations.
- `docs/BASELINE-RESULTS.md` - application and runtime observations.

## 12. Engineering evolution visible from the current solution

The project now demonstrates several qualities beyond a basic educational solver:

- a shared kernel for Console and WPF;
- separation of count and materialization behavior;
- symmetry-aware counting and canonical solution handling;
- adaptive and configurable parallelism;
- lookup-backed high board counts;
- cancellation, pause, progress and stale-run isolation;
- result storage and compute-device separation;
- DI-based composition and replaceable test seams;
- native AOT publish support for the Console runner;
- BenchmarkDotNet, unit, ViewModel and coverage tooling;
- an extensive experimental record that distinguishes validated gains from discarded prototypes.

These characteristics show a focus on correctness, responsiveness and maintainability as well as raw speed.

## 13. Suggested presentation messages

1. **One problem, many computational modes** - Single, Unique and All answer related but meaningfully different questions. - *Visual: three large cards with examples and counts.*
2. **A simple search becomes a bitmask search** - Rows/diagonal conflicts are represented compactly to make every candidate decision fast. - *Visual: chessboard plus three colored bitmasks.*
3. **Do not store what you do not need** - CountOnly computes a result without retaining solutions; Materialize keeps a small sample. - *Visual: branching tree with a large count box and five board thumbnails.*
4. **Symmetry removes duplicate work** - Rotations and reflections are grouped so Unique mode can count fundamental arrangements. - *Visual: four equivalent chessboards collapsing into one.*
5. **Precomputed counts make high boards practical** - Published counts bypass enumeration for supported large-board requests. - *Visual: lookup-table highlight at N=21.*
6. **Parallel work is divided by prefixes** - Independent board prefixes are assigned across cores and combined safely. - *Visual: board split into branches feeding a total count.*
7. **The WPF experience is more than a result box** - Progress, chessboard animation, pause, cancel and saving make computation observable. - *Visual: WPF screenshot with result and animated board.*
8. **Console and WPF share the same solver** - One kernel and configurator keep front-end behavior consistent. - *Visual: architecture diagram.*
9. **Correctness is protected in layers** - Solver, symmetry, UI, cancellation and concurrency tests provide separate safeguards. - *Visual: test categories and pass-count badges.*
10. **Large boards reveal engineering trade-offs** - Lookup, memory, parallelism and UI responsiveness compete at scale. - *Visual: size-versus-mode decision chart.*
11. **Benchmark evidence is clearly scoped** - Repository results identify machine, runtime, mode and limitations rather than presenting isolated timings as universal truth. - *Visual: small benchmark chart labeled .NET 10 historical baseline.*
12. **Experiments are measured and often discarded** - GPU and algorithm prototypes remain separate when matched evidence does not justify production complexity. - *Visual: validated/negative result two-column comparison.*
13. **The project is an engineering progression** - It combines algorithmics, UI, tests, diagnostics and performance work in one application. - *Visual: four-stage progression from brute force to architecture.*

## 14. Recommended screenshots and visuals

- **WPF main window in Single Visualize mode** - demonstrates board selection, live chessboard, progress and pause/cancel controls.
- **WPF result panel for All or Unique CountOnly** - demonstrates storage choice, solution count, elapsed time and memory summary.
- **Solution-list and selected-board view** - demonstrates the five-example Materialize cap and board presentation.
- **Console interactive/non-interactive output** - demonstrates the headless runner and shared solver path.
- **Architecture diagram** - Domain, Kernel, WPF, Console, GPU, tests and benchmarks.
- **Symmetry diagram** - one board, rotations/reflections and the Unique representative concept.
- **Bitmask conceptual diagram** - occupied columns and diagonal masks with a branch decision.
- **Parallel split diagram** - fixed prefixes distributed across CPU cores.
- **Benchmark chart** - use only a clearly labeled historical .NET 10 BenchmarkDotNet chart or a fresh controlled .NET 11 rerun.
- **Repository-derived test/coverage panel** - 238 ViewModel tests and latest recorded coverage snapshot, with the Cobertura qualifier.
- **Lookup threshold slide** - CPU N<=20 enumeration versus known-count lookup at N>=21.

## 15. Open questions requiring developer confirmation

- A fresh coverage run is required to replace the stale/current discrepancy between the roadmap 94.4/82.6 snapshot and Cobertura.xml 77.1/59.6.
- Confirm whether a 238-test ViewModel inventory and 667-pass/18-not-run Unit inventory are enough for the presentation, or rerun the complete suite for final pass/fail numbers.
- Confirm whether GPU counts and timings will be shown. No current evidence is treated as a release-grade cross-device GPU benchmark.
- Confirm which benchmark chart should be used: historical .NET 10 baseline, .NET 11 comparison, Console/GUI parity or a fresh release run.
- Confirm whether the N=21 lookup behavior or a smaller, visually understandable board is best for a live demonstration.
- Confirm whether recent Git/GitHub/branch history should be included; this report deliberately does not infer dates or author intent from source alone.

## 16. Concise source-evidence index

- **Project layout:** `NQueen.slnx`; project `.csproj` files in the repository root folders.
- **Application purpose and modes:** `README.md`.
- **Board limits and thresholds:** `NQueen.Domain/Settings/BoardSettings.cs -> BoardSettings`; `NQueen.Domain/Settings/SimulationSettings.cs -> SimulationSettings`.
- **Known counts:** `NQueen.Domain/Utils/ExpectedSolutionCounts.cs -> ExpectedSolutionCounts`.
- **Solver dispatch and lookup:** `NQueen.Kernel/Solvers/BitmaskSolver.cs -> BitmaskSolver.Solve/HandleModeCommon`.
- **Search engine:** `NQueen.Kernel/Solvers/BitmaskSearchEngine.cs -> BitmaskSearchEngine.Run`.
- **All/Unique optimization:** `NQueen.Kernel/Solvers/BitmaskSolver.All.cs`; `NQueen.Kernel/Solvers/BitmaskSolver.Unique.cs`; `NQueen.Kernel/Solvers/BitmaskSolver.SymmetryClass.cs`.
- **Parallel configuration:** `NQueen.Kernel/Solvers/BitmaskSolverRunConfigurator.cs -> Configure`; `NQueen.Kernel/Solvers/Engines/BitmaskParallelEngine.Unique.cs -> RunUnique`.
- **WPF controls and behavior:** `NQueen.GUI/Views/*.xaml`; `NQueen.GUI/ViewModels/MainViewModel*.cs`.
- **Console behavior:** `NQueen.Console/Commands/ConsoleRunOptions.cs -> Parse`; `NQueen.Console/Services/ConsoleServiceCollectionExtensions.cs -> AddNQueenServices`.
- **Dependency composition:** `NQueen.Kernel/Services/SolverServiceCollectionExtensions.cs -> AddBitmaskSolverServices`; `NQueen.GUI/Infrastructure/GuiServiceCollectionExtensions.cs -> AddGuiServices`.
- **Tests:** `NQueen.UnitTests/`; `NQueen.ViewModelTests/`.
- **Benchmarks:** `NQueen.Benchmarking/README.md`; `docs/BASELINE-RESULTS.md`.
- **GPU evidence and limitations:** `NQueen.GpuSpike/README.md`.
- **Coverage/test snapshots:** `docs/ROADMAP.md -> Current State`; `CHANGELOG.md -> coverage entries`; `CoverageReport/Cobertura.xml`.
