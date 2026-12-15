# Copilot Instructions

## Project Guidelines

### Language & Framework
- C# 15, .NET 11, targeting `net11.0` or `net11.0-windows` for WPF projects.
- WPF for the GUI project (`NQueen.GUI`); console runner in `NQueen.Console`.

### Project Structure
| Project | Purpose |
|---|---|
| `NQueen.Domain` | Interfaces, models, enums, context records, settings, utilities — no solver logic |
| `NQueen.Kernel` | Solver implementations (`NQueen.Kernel.Solvers`) and DI extensions |
| `NQueen.Shared` | Cross-cutting helpers (parsing, numerics) |
| `NQueen.GUI` | WPF MVVM front-end |
| `NQueen.Console` | Console runner |
| `NQueen.UnitTests` | Kernel / domain unit tests |
| `NQueen.ViewModelTests` | ViewModel-level integration tests |
| `NQueen.TestShared` | Shared test infrastructure |
| `NQueen.Benchmarking` | BenchmarkDotNet benchmarks |

### Solver Conventions
- All solver classes live under `NQueen.Kernel.Solvers` (namespace and folder).
- `BitmaskSolver` is the single concrete solver; it is split across partial-class files:
  `BitmaskSolver.cs`, `BitmaskSolver.All.cs`, `BitmaskSolver.Single.cs`, `BitmaskSolver.Unique.cs`,
  `BitmaskSolver.CountUnique.cs`, `BitmaskSolver.Materialize.cs`.
- `BitboardNQueenSolver` is a `static` pure-count utility used internally by `BitmaskSolver`.
- Sink payload records live in `NQueen.Domain.Context`. `SolutionFoundInfo` and
  `QueenPlacedInfo` use `Memory<int>` for the board buffer; `ProgressInfo` carries a percentage.

### Interface Conventions
- `ISolverFrontEnd` — `DelayInMillisec` + `ProgressValue`; implemented by `BitmaskSolver`.
- `ISolverBackEnd` — `UseCountOnlyAllMode`, `UseCountOnlyUniqueMode`,
  `GetSimResultsAsync(SimulationContext)`; implemented by `BitmaskSolver`.
- Notifications and cancellation flow per-call via `SimulationContext`:
  `IProgress<ProgressInfo>` (progress), `IProgress<SolutionFoundInfo>` (solutions, synchronous
  via `SynchronousProgress<T>`), `ChannelWriter<QueenPlacedInfo>` (animation), and a
  `CancellationToken`. The GUI uses an unbounded FIFO when delay is positive and a conflating
  bounded channel with `DropOldest` when delay is zero.
- `ISolver` combines both: `ISolverBackEnd + ISolverFrontEnd`.

### Coding Style
- Global usings are declared per-project in `Usings.cs`.
- Prefer `partial` classes to split large ViewModels (e.g., `MainViewModel.Events.cs`).
- `[MethodImpl(AggressiveInlining | AggressiveOptimization)]` on hot-path solver methods.
- No magic strings for property names — use `nameof(...)`.

### Progress Updates
- Provide concise progress updates with only a summary at the end to conserve Copilot premium request usage near monthly limits.

### Branch Management
- Complete branch cleanup before starting or continuing new feature work.

### Changelog
- Update `CHANGELOG.md` under `[Unreleased]` for every meaningful change before merging to `main`.

### Roadmap
- `docs/ROADMAP.md` is the single canonical “where we are / what's next” document.
  At the start of any new session, read it first to load current state, the active
  track, and the backlog.
- When a tracked item ships, update `docs/ROADMAP.md` in the **same commit** as the
  `CHANGELOG.md` entry: move the item out of the roadmap, then refresh the
  “Current State” table (test count, coverage, branch) if those numbers changed.

### Performance Optimization
- Engage profiler/measurement workflow only for explicit performance tasks.
- Include N=19 occasionally in solver performance comparisons, with matching conditions and verified counts; avoid treating isolated timings as proof of a gain.
- The user clarified on 2026-12-15 that previously reported results used GPU unless explicitly identified as CPU. Do not infer unreported counts or run conditions.

### General Guidelines
- Keep responses extremely concise and provide only short summaries unless explicitly asking for detail.
- Parameterize related tests when useful, preserving coverage, clarity, and distinct failure diagnostics.

### Standing Rules (all sessions)
- Persist every user decision/answer here; never re-ask the same type of question.
- After each refactoring, review and apply applicable Visual Studio Error List suggestions, including appropriate modern C# features; preserve behavior and report unavailable diagnostics or deferred suggestions.
- Run relevant tests after each completed task to verify correctness.
- Minimize resources: reuse one terminal; never spawn multiple Developer PowerShell/terminal windows.
- Minimize token usage to the absolute minimum.
- Create a branch per relevant task. Create the pull request directly with a filled title and description, and provide its link; if authentication prevents creation, explain the blocker and provide a prefilled link.
- After the user merges the PR: switch to main, pull, delete merged branch (local+remote), remove stale artifacts, and get ready for the next task.
- Before long-running activities (benchmarks, publishes, full builds/tests), state an approximate duration and run them in the background with periodic progress checks.
