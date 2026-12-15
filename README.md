# NQueen

**NQueen — high-performance N-Queens solver with WPF visualisation, console runner, and BenchmarkDotNet benchmarks.**

[![CI](https://github.com/Ramin-Developer/NQueen/actions/workflows/ci.yml/badge.svg)](https://github.com/Ramin-Developer/NQueen/actions/workflows/ci.yml)
[![codecov](https://codecov.io/gh/Ramin-Developer/NQueen/branch/main/graph/badge.svg)](https://codecov.io/gh/Ramin-Developer/NQueen)

---

## Table of Contents

- [What it does](#what-it-does)
- [Features](#features)
- [Solution layout](#solution-layout)
- [Tech stack](#tech-stack)
- [Prerequisites](#prerequisites)
- [Build, test, and run](#build-test-and-run)
- [Benchmarks](#benchmarks)
- [Contributing](#contributing)
- [License](#license)

---

## What it does

Solves the N-Queens problem — placing N non-attacking queens on an N×N chessboard — across three modes:

| Mode | Description |
|---|---|
| **All** | Enumerate every distinct solution (or just count them) |
| **Unique** | Enumerate symmetry-reduced canonical solutions (or just count them) |
| **Single** | Find one valid placement quickly |

Results are streamed in real time to both a WPF chessboard visualisation and a solution-list panel. Progress reporting and cancellation are fully supported.

---

## Features

| Feature | Detail |
|---|---|
| **Bitmask solver** | `BitmaskSolver` — the single production solver, split across partial-class files for clarity |
| **Bitboard count** | `BitboardNQueenSolver` — static pure-count utility with half-board symmetry reduction and parallel partitioning |
| **Optional CUDA counting** | GUI opt-in for All or Unique / Hide / CountOnly, N=4–21; see [GPU benchmark notes](NQueen.GpuSpike/README.md) |
| **Symmetry reduction** | Unique mode prunes reflections and rotations via a canonical prefix gate |
| **Parallelism** | Chunk-of-1 dynamic partitioner over depth-2 work items; tuned for N ≥ 16 |
| **WPF UI** | MVVM front end — animated queen placement, solution list, board-size selector, progress bar |
| **Console runner** | Headless runner for scripted experiments; comparable hide-mode paths share the same solver configurator as the GUI |
| **Benchmarks** | BenchmarkDotNet suite (`FrontEndInvocationPathBenchmark`, `UniqueFastHalfBoardEvenOddBenchmark`, …) |
| **Tests** | Unit and ViewModel test suites; see the [roadmap](docs/ROADMAP.md#current-state) for the latest verified count |

---

## Solution layout

```
NQueen/
├── NQueen.Domain/          Interfaces, models, enums, context records, settings, utilities
├── NQueen.Kernel/          Solver implementations (BitmaskSolver, BitboardNQueenSolver) + DI extensions
├── NQueen.Gpu/             Optional NVIDIA CUDA All CountOnly backend
├── NQueen.GpuSpike/        Experimental CPU/GPU comparison harness
├── NQueen.Shared/          Cross-cutting helpers (parsing, numerics)
├── NQueen.GUI/             WPF MVVM front end (net11.0-windows)
├── NQueen.Console/         Console runner
├── NQueen.UnitTests/       Kernel / domain unit tests
├── NQueen.ViewModelTests/  ViewModel-level integration tests
├── NQueen.TestShared/      Shared test infrastructure
├── NQueen.Benchmarking/    BenchmarkDotNet benchmarks
├── docs/                   ROADMAP.md, GUI audit, benchmark artefacts
├── .github/workflows/      CI (build-test fast gate + non-blocking coverage report)
├── README.md
└── LICENSE.txt
```

---

## Tech stack

- **.NET 11 / C# 15** (`net11.0` / `net11.0-windows` for the GUI)
- **WPF** (MVVM via `CommunityToolkit.Mvvm`) for the GUI
- **BenchmarkDotNet** for reproducible microbenchmarks (0.16 preview required for .NET 11)
- **xUnit** + **Shouldly** for unit and view-model tests
- **FluentValidation** for input validation
- **Microsoft.Extensions.DependencyInjection** for DI composition
- Central package management via `Directory.Packages.props`; shared build settings in `Directory.Build.props`

---

## Prerequisites

| Requirement | Version |
|---|---|
| .NET SDK | **11.0** or later |
| OS (GUI / ViewModel tests) | Windows 10 / 11 (`net11.0-windows`) |
| OS (Console / unit tests) | Windows, Linux, or macOS |
| Optional GUI GPU counting | NVIDIA CUDA-capable GPU and compatible NVIDIA driver; no CUDA Toolkit required |

GPU counting is opt-in. In the GUI, choose **All** or **Unique**, **Hide**, **CountOnly**, and a board size from 4 to 21, then select **Use NVIDIA GPU**. A user-reported N=21 Unique run matched 39,333,324,973; the N=21 All GPU count (expected 314,666,222,712) remains to be verified. Unlike a real GPU calculation, CPU CountOnly at N=21 returns a known-count lookup. Result storage controls whether solutions are stored; the GPU checkbox selects the compute device. The CPU remains the default and is used for all other modes. If the selected GPU backend cannot run, the application reports an error instead of silently switching to CPU. GPU cancellation is observed between batches; an in-flight batch cannot be interrupted. A busy display GPU may reduce responsiveness, and long kernels can trigger the Windows display-driver timeout.

---

## Build, test, and run

From the repository root:

```bash
# Restore and build the whole solution
dotnet build --configuration Release

# Run the fast CI subset (excludes Slow, Heavy and SkipInCI tests)
dotnet test --configuration Release --filter "Speed!=Slow&Speed!=Heavy&SkipInCI!=true"

# Run every test including slow enumeration tests
dotnet test --configuration Release

# Run the console runner
dotnet run --project NQueen.Console --configuration Release

# Non-interactive examples
dotnet run --project NQueen.Console --configuration Release -- --mode unique --size 19 --count-only
dotnet run --project NQueen.Console --configuration Release -- --mode all --size 15 --count-only
```

For comparable non-visual runs, the GUI and Console both use the shared
`BitmaskSolverRunConfigurator` in `NQueen.Kernel`. That keeps parallelism, split depth,
pruning, count-only/materialize storage, and All-mode half-board rules aligned. The Console
always runs with `DisplayMode.Hide`; GUI-only visualization paths remain separate by design.
For `All + Hide + N >= 15`, half-board restriction is enabled automatically through the shared
configuration.

---

## Benchmarks

```bash
cd NQueen.Benchmarking
dotnet run -c Release

# Focus the GUI-vs-Console path comparison
dotnet run -c Release -- --filter "*FrontEndInvocationPathBenchmark*"
```

Key benchmark classes: `FrontEndInvocationPathBenchmark`, `UniqueFastHalfBoardEvenOddBenchmark`,
`AllCountOnlyRecursiveVsIterativeBenchmark`.

## Contributing

Open an issue or pull request and run the relevant tests before submitting changes.

## License

See [LICENSE.txt](LICENSE.txt).
