# NQueen.Benchmarking

BenchmarkDotNet harness for solver performance investigations. Run benchmarks from this directory in Release configuration so the local solution bounds project discovery.

## Profiles

`Program.cs` supports named local profiles through either a positional argument or the `BENCHMARK_PROFILE` environment variable:

| Profile | Benchmarks | Purpose |
|---|---|---|
| `canonical` | `UniqueFastHalfBoardEvenOddBenchmark`, `AllCountOnlyParallelScalingBenchmark`, `AllCountOnlyRecursiveVsIterativeBenchmark`, `FrontEndInvocationPathBenchmark` | Default evidence set before solver-performance work |
| `unique` | `UniqueFastHalfBoardEvenOddBenchmark` | Unique CountOnly symmetry-class baseline at N=16/17/18 |
| `all` | `AllCountOnlyParallelScalingBenchmark`, `AllCountOnlyRecursiveVsIterativeBenchmark` | All CountOnly symmetry-class baseline and direct bitboard iterative-vs-recursive comparison |
| `frontend` | `FrontEndInvocationPathBenchmark` | GUI-style vs console-style invocation comparison |
| `parity` | `ModeParityBenchmark` | Solver mode and storage-mode comparison |
| `console` | `ConsolePruningImpactAllBenchmark`, `ConsolePruningImpactUniqueBenchmark` | Historical console pruning comparison |

Some benchmark class names and result labels retain historical half-board or packed-set terminology. The current Unique and All CountOnly solver paths use symmetry classes for N=8–20; N=21 and above uses known-count lookup when available. The direct bitboard comparison measures a separate utility path, not the All solver path at N=16/18.

The single-size `AllCountOnlyN18Benchmark`, `UniqueCountPackedBenchmark`, and `NQueenBench` use fixed defaults of N=18, 16, and 20 respectively. Their reports no longer include a `BoardSize` parameter column; multi-size benchmarks retain theirs.

## Commands

```powershell
# From the repository root
Set-Location .\NQueen.Benchmarking

# Default canonical profile
dotnet run -c Release --project .\NQueen.Benchmarking.csproj

# A focused profile
dotnet run -c Release --project .\NQueen.Benchmarking.csproj -- unique
dotnet run -c Release --project .\NQueen.Benchmarking.csproj -- all
dotnet run -c Release --project .\NQueen.Benchmarking.csproj -- frontend

# Equivalent environment-variable form
$env:BENCHMARK_PROFILE = "canonical"
dotnet run -c Release --project .\NQueen.Benchmarking.csproj
Remove-Item Env:BENCHMARK_PROFILE

# BenchmarkDotNet filter/list/export arguments still go through BenchmarkSwitcher
dotnet run -c Release --project .\NQueen.Benchmarking.csproj -- --list flat
dotnet run -c Release --project .\NQueen.Benchmarking.csproj -- --filter *UniqueFastHalfBoardEvenOddBenchmark*
```

Set `BENCHMARK_MODE=1` to force BenchmarkDotNet assembly-switcher behavior even without `--` arguments.

## CPU baseline and duplicate-project discovery (2026-12-22)

A preserved local experiment worktree inside `BenchmarkDotNet.Artifacts` caused the normal generated-project toolchain to find two `NQueen.Benchmarking.csproj` files and execute zero benchmarks. Before the local solution was added, changing the working directory did not avoid the search. With `NQueen.Benchmarking.sln` present, launching from the benchmark directory narrows discovery and allows the isolated-process toolchain to run without moving or deleting preserved evidence. Launching from the repository root can still fail, as can another matching project within the benchmark directory. Check for a successful child process and a nonzero executed-benchmark count; the runner may return exit code zero even when no benchmark runs.

A CPU-only isolated-process dry run from the benchmark directory executed one benchmark and validated the N=18 All count of 666,090,624 in setup. This single cold-start observation is a discovery check, not performance evidence:

```powershell
dotnet run -c Release --project .\NQueen.Benchmarking.csproj -- --filter '*AllCountOnlyN18Benchmark*' --job dry --launchCount 1 --warmupCount 0 --iterationCount 1 --runOncePerIteration
```

Before that fix, a bounded CPU-only in-process run succeeded from the benchmark project directory:

```powershell
Set-Location 'D:\Repos\Code\NQueen\NQueen.Benchmarking'
dotnet run -c Release --project .\NQueen.Benchmarking.csproj -- --filter '*AllCountOnlyN18Benchmark*' --inProcess --job short --launchCount 1 --warmupCount 1 --iterationCount 3 --runOncePerIteration
```

On Windows 11 / i7-14700K / .NET 11.0.1, the N=18 All CountOnly parallel benchmark averaged **3.014 s**, standard deviation **0.0028 s**, with one launch, one warmup, and three measured iterations. This is a short baseline, not a measured improvement; in-process results are not directly comparable to isolated-process results. At the time, the benchmark did not assert its result; a separate CPU console run with different configuration returned the canonical All N=18 count, **666,090,624**, but did not independently validate the benchmark's configuration. The benchmark now checks its exact configuration against the canonical count in untimed global setup and fails if the count is missing or incorrect. This checks setup, not every measured invocation.

An instrumented N=15 Unique materialize/count-only test passed and showed time in the symmetry-class backtracking path. Its instrumentation elapsed-time percentages include nested recursive calls and do not establish a specific optimization or uninstrumented speedup. The instrumented test compared two solver counts rather than checking a canonical value. No GPU workload was run. Obtain matched before/after measurements and canonical counts for the exact configurations before adopting a candidate.

## Small-board Unique scheduling investigation (2026-12-22)

Release CPU instrumentation of the canonical-count test for N=1–9 showed seven calls to `RunUnique` for N=1–7, including time in `Parallel.ForEach`; the test passed. The trace did not attribute each call to a board size and instrumentation timings are not uninstrumented benchmarks. A subsequent console comparison used default processor count versus `DOTNET_PROCESSOR_COUNT=2`, which makes the existing parallel loop use one worker; it is **not** a serial-loop implementation. One warm-up process per condition and five alternating-order process pairs for each of N=4–7 all returned canonical counts. External process elapsed times were dominated by startup (roughly 80–100 ms for most runs); N=6 included a particularly large outlier. N=1–3 were not compared because the console rejects them. This noisy control cannot establish a scheduling speedup; no production change was made. A valid follow-up needs a warmed same-process comparison of actual serial and parallel paths, canonical checks and allocation measurements.

## CPU symmetry-boundary experiment (2026-12-22)

A candidate switched non-corner symmetry-class recursion to a separate path after the `bound2` pruning row, avoiding repeated boundary checks while retaining the cancellation poll and leaf checks. The N=18 instrumented call tree identified recursion as hot but did not attribute time to those checks; recursive, parallel totals are not wall-clock shares. The candidate was not merged.

On Windows 11 / i7-14700K / .NET 11.0.1, six alternating-order process pairs used Release builds of commit `04b8f49` and the candidate. Each process validated once, warmed up once, then timed three calls to the exact N=18 All CountOnly benchmark method with `Stopwatch`; every timed result was 666,090,624. These are direct timings, **not BenchmarkDotNet jobs**. The high-performance power plan and inherited environment were the same; affinity, background load and thermals were uncontrolled. N=19 was not measured.

| Pair | Order | Baseline mean (ms) | Candidate mean (ms) |
|---|---|---:|---:|
| 1 | baseline, candidate | 3053.071 | 3036.256 |
| 2 | candidate, baseline | 3061.610 | 3100.545 |
| 3 | baseline, candidate | 3015.599 | 3045.169 |
| 4 | candidate, baseline | 3028.642 | 3035.729 |
| 5 | baseline, candidate | 3013.357 | 3030.156 |
| 6 | candidate, baseline | 3059.041 | 3033.903 |

Across process means the candidate averaged 3046.960 ms versus 3038.553 ms for baseline (+0.277%); the paired-difference sample standard deviation was 25.351 ms. This small, noisy sample establishes no speedup. Both variants matched published All and Unique counts for N=1–14 and N=18, including the exact All benchmark configuration; each passed the same 37 focused tests. N<8 does not exercise the modified recursion. A later timer-based cancellation test failed on baseline: it returned the full All count after cancellation was requested. The test did not establish when the request reached the solver; the candidate cancellation test was not run. No GPU workload was run.

### CPU cancellation follow-up

On the unchanged production solver at commit `5652afd`, six CPU-only controls ran N=18 All or Unique CountOnly with parallelism enabled and events disabled. A dedicated thread observed `BoardSize == 18`, slept 200 ms, checked that the returned task was pending, and requested cancellation; a stopwatch recorded the request and the awaiting continuation. The table gives partial counts and elapsed milliseconds from invoking the solver:

| Mode | Trial | Cancel (ms) | Await completed (ms) | Count |
|---|---:|---:|---:|---:|
| All | 1 | 216 | 222 | 10,130,560 |
| All | 2 | 213 | 214 | 23,141,448 |
| All | 3 | 224 | 225 | 59,229,784 |
| Unique | 1 | 225 | 226 | 7,350,984 |
| Unique | 2 | 205 | 206 | 6,475,718 |
| Unique | 3 | 213 | 214 | 7,205,190 |

Each count was below the canonical full count, 666,090,624 All or 83,263,591 Unique. The control used a dedicated cancellation thread rather than a thread-pool delay; however, observing `BoardSize` and a pending task does not synchronize with entry into the search, and completion timestamps include continuation scheduling. These observations do not explain the earlier failure, prove in-search cancellation in every run, or establish a latency bound. Deterministic unit tests also verify that pre-canceled N=18 All and Unique calls return no solutions and do not cancel a subsequent N=8 call on the same solver. The candidate's cancellation remains unverified. No GPU workload was run.

## .NET 11 upgrade measurements

The post-upgrade [.NET 10 / C# 14 vs .NET 11 / C# 15 comparison](../docs/BASELINE-RESULTS.md#net-10-vs-net-11-countonly-comparison-2026-11-22) measured Unique and All CountOnly at N=16–18 on 2026-11-22. Results showed small, workload-dependent differences; a repeated N=17 All comparison averaged about 1.3% faster on .NET 11. The comparison used a temporary harness, not the named profiles above; see the report for the configuration, validation and limitations. It does not isolate a C# language-version effect.

## Historical local profile baseline (.NET 10)

Measured on 2026-10-01 with BenchmarkDotNet 0.15.8, Windows 11 10.0.26300.9550, Intel Core i7-14700K, .NET SDK 10.0.401, and .NET 10.0.12 runtime. These predate subsequent solver changes and are not a current .NET 11 profile baseline; rerun the named profiles before using them for comparisons.

| Profile | Benchmark | BoardSize | Mean | Error | StdDev |
|---|---|---:|---:|---:|---:|
| `unique` | Unique Count-Only Fast Half-Board | 16 | 183.3 ms | 0.86 ms | 0.80 ms |
| `unique` | Unique Count-Only Fast Half-Board | 17 | 1,454.0 ms | 6.29 ms | 5.88 ms |
| `unique` | Unique Count-Only Fast Half-Board | 18 | 9,093.3 ms | 56.54 ms | 52.88 ms |
| `all` | All Parallel Count-Only Scaling | 16 | 139.6 ms | 0.43 ms | 0.36 ms |
| `all` | All Parallel Count-Only Scaling | 18 | 7,056.0 ms | 29.72 ms | 26.35 ms |
| `all` | Recursive Search | 16 | 145.7 ms | 0.72 ms | 0.67 ms |
| `all` | Iterative Search (production) | 16 | 140.4 ms | 0.71 ms | 0.66 ms |
| `all` | Recursive Search | 18 | 7,408.6 ms | 45.16 ms | 42.25 ms |
| `all` | Iterative Search (production) | 18 | 7,126.4 ms | 23.87 ms | 21.16 ms |

## Manual validation context

Manual GUI/console timings are useful context but should not replace BenchmarkDotNet baselines. Include N=19 occasionally in solver comparisons, verifying Unique `621,012,754` and All `4,968,057,848` and using matched run conditions. Keep N=20 Unique CountOnly available as a real simulation path; verify the displayed count against `ExpectedSolutionCounts.GetUnique(20)` (`4,878,666,808`) before using a manual timing as evidence.

Historical manual observations and the exploratory .NET 11 N=19 reference are recorded in [baseline results](../docs/BASELINE-RESULTS.md).

### Chessboard lookup exploration

A temporary Release/.NET 11 Stopwatch harness compared `ChessboardViewModel.PlaceQueens` with a direct first-match scan on an i7-14700K. It used synthetic positions, three process launches, nine alternating-order rounds per size, and a longer N=4 warm-up to reduce tiering effects. The direct scan retained the per-position search and compared image paths against the original before timing. No WPF bindings or rendering were included.

| Board size | Original, us/call | Direct scan, us/call | Original / scan, bytes/call |
|---|---:|---:|---:|
| 4 | 0.119–0.134 | 0.092–0.104 | 864 / 544 |
| 8 | 0.476–0.483 | 0.381–0.397 | 1,792 / 1,088 |
| 10 | 0.918–0.954 | 0.792–0.822 | 2,224 / 1,360 |
| 20 | 5.860–6.982 | 6.719–6.994 | 4,320 / 2,720 |
| 37 | 42.293–42.999 | 41.543–42.736 | 7,992 / 5,032 |

These are ranges of process medians, not BenchmarkDotNet confidence intervals. The direct scan saved allocations and fractions of a microsecond at N=4–10; N=20 timings were inconsistent and N=37 was similar. A per-call dictionary prototype also allocated substantially more and slowed N=4. Neither establishes a user-visible improvement, so no production change was made. `Squares` is publicly mutable and can contain duplicates; any future index must preserve first-match and mutation behavior.

Manual command-line validation path:

```powershell
dotnet run -c Release --project NQueen.Console -- --mode unique --size 20 --count-only
```

Only use the elapsed time as performance evidence if the simulation completes and the output count is `4,878,666,808`.

## Optimization comparison notes

On `perf/solver-optimization-pass`, a short local comparison (`--warmupCount 1 --iterationCount 3`) of
`UniqueFastHalfBoardEvenOddBenchmark` measured the incremental-reflection/no-reflection DFS split against
the same-session baseline:

| BoardSize | Baseline mean | Optimized mean | Delta |
|---:|---:|---:|---:|
| 16 | 186.2 ms | 177.9 ms | -4.5% |
| 17 | 1,457.2 ms | 1,351.4 ms | -7.3% |
| 18 | 8,866.6 ms | 8,507.7 ms | -4.0% |

Manual N=20 Unique CountOnly validation on the same branch also improved from approximately
`575 s` to approximately `556 s`. Treat that as manual simulation evidence, not a replacement for
the focused BenchmarkDotNet comparison above.

Treat these as focused PR evidence; keep the full `unique` profile available for final release-grade confirmation.

## Console vs GUI invocation parity (2026-10-03, `perf/console-gui-parity`)

`frontend` profile, N = 8/12/14/16, all mode x storage scenarios, ShortRun + MemoryDiagnoser.
Both front ends use `BitmaskSolverRunConfigurator` -> `BitmaskSolver.Solve`; GUI-style adds
`GetSimResultsAsync` (Task.Run) plus progress/solution sinks.

| N | Scenario | Console (direct Solve) | GUI-style (async + sinks) |
|---|---|---|---|
| 8 | Single / Unique Mat / All Mat | 0.17 / 1.6 / 8.1 us | 3.0 / 6.1 / 14.7 us |
| 12 | Unique CountOnly / All CountOnly | 201 / 183 us | 205 / 194 us |
| 14 | All Mat / All CountOnly | 1.78 / 1.76 ms | 1.81 / 1.84 ms |
| 16 | Unique Mat / Unique CountOnly | 61.0 / 60.2 ms | 60.7 / 60.6 ms |
| 16 | All Mat / All CountOnly | 60.4 / 61.3 ms | 61.3 / 61.2 ms |

Findings: identical kernel path and allocations (Alloc Ratio 1.00-1.01, e.g. ~205 KB at N=16).
GUI-style adds a fixed ~3-13 us (thread-pool hop + sinks), visible only for sub-millisecond runs
(Single, N<=8) and within noise (<=5%) from N=12. App-reported memory (`Process.WorkingSet64`,
rounded to 10 MB) differs by host process (WPF vs console), not by solver path.

End-to-end check (real `MainViewModel.SimulateCommand` vs real `NQueen.ConsoleApp --mode --size`, Release, Hide):

| N | Unique CountOnly (Console / GUI) | All CountOnly | All Materialize |
|---|---|---|---|
| 16 | 0.3 / 0.1 s | 0.2 / 0.1 s | 0.2 / 0.1 s |
| 17 | 0.7 / 0.7 s | 0.7 / 0.4 s | 0.6 / 0.4 s |
| 18 | 3.3 / 3.0 s | 3.3 / 3.0 s | 3.5 / 3.0 s |

Counts identical. Console numbers are a cold single run per process (includes JIT/tiering);
GUI numbers are the second run in a warm process, which explains the small GUI advantage.
GUI-reported memory (`WorkingSet64`) was a flat 80 MB in the headless host for every case;
the console non-interactive runner does not print memory.
