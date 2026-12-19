# Experimental CUDA CountOnly prototype

This standalone spike benchmarks the optional GPU path for counting all or unique N-Queens solutions. The GUI can opt in for All or Unique / Hide / CountOnly, N=4–21; CPU remains the default.

## Requirements and run

- Windows with an NVIDIA CUDA-capable GPU and a working NVIDIA display driver.
- .NET 11 SDK.
- The ILGPU CUDA backend compiles the kernel at runtime; installing the CUDA Toolkit or `nvcc` is not required for this prototype.

Run from the repository root:

```powershell
dotnet run -c Release --project NQueen.GpuSpike -- 16 17 18 19 20
```

Pass `--unique` to compare Unique counts instead of All counts. The default split depth is 6. To test a different task granularity, pass `--depth=5` or `--depth=7` after the board sizes. `--gpu-percent=75` assigns roughly 75% of generated prefix tasks to the GPU and the rest to CPU workers, concurrently; valid values are 0–100. `--skip-cpu-baseline` skips the separate production-solver run for faster tuning sweeps, but canonical-count validation remains enabled. `--cpu-first` runs the production CPU comparison before the GPU counter, making it possible to alternate their order. `--verify-solver` instead runs the opt-in application solver path and validates its count; its timing includes CUDA initialization.

The spike accepts `--batch-size=8192` to compare task counts per synchronized launch; the application continues to use 32,768. The spike reports the sum and maximum of host-observed launch-and-synchronization times, excluding the warm-up launch. These timings include host and driver overhead and scheduling delays, and are not GPU hardware profiling. A fixed task count cannot guarantee execution below the Windows display-driver timeout; longer batches can also delay cancellation. `--batch-size` cannot be combined with `--verify-solver` because the latter uses the application's default.

## Approach

The host enumerates symmetry-reduced corner and side-boundary prefixes. GPU work items finish those prefixes using 32-bit column availability, per-thread stack storage, and reversible absolute diagonal masks. Surviving leaves are classified into symmetry classes; All counts are weighted by class size, whereas Unique counts add one per accepted class. Counts are checked against known values and the production CPU solver.

The counter measurement includes host prefix generation, ILGPU kernel setup, device allocations, transfers, all batched kernels, and result transfer. CUDA context and accelerator initialization happen before the measured loop and are reported separately; the first counter call includes kernel compilation. The CPU baseline uses the production `BitmaskSolver` in the selected CountOnly mode with events disabled and adaptive parallel splitting. At N=21 it is a known-count lookup, not an enumeration benchmark, and no speedup is reported. The hybrid option divides prefix tasks by count, not estimated work; it is an exploratory static split, not a tuned dynamic scheduler.

## Device-side reduction experiment (2026-12-16)

A disposable candidate retained production task generation and counting but reduced the per-task unsigned 64-bit results on the GPU after all count batches. Its hierarchical, zero-padded 256-thread reduction copied one result to the host. The optimization applied only to the 64-thread RTX 4060 CUDA path at 100% GPU share; other paths retained host summation. It retained the per-task device buffer and allocated intermediate buffers. At N=19, calculated result payload was 8 bytes versus 9,270,736 bytes for the baseline, not measured bus traffic or peak memory.

Fresh-process Release runs on RTX 4060 / driver 610.88, ILGPU 1.5.3, SDK 11.0.101, depth 6, 32,768-task batches and GPU-only. Each used 1,158,842 tasks and 36 batches. The order was baseline All / candidate All / candidate Unique / baseline Unique / candidate All / baseline All / baseline Unique / candidate Unique / baseline All / candidate All / candidate Unique / baseline Unique. Each process checked its loaded GPU assembly path and backing-file SHA-256; the baseline and candidate had distinct hashes. Counter elapsed includes generation, allocation, transfers, compilation, warm-up, synchronized batches and final aggregation; CUDA initialization was separately 0.134–0.154 s. Desktop load was uncontrolled; no device-kernel trace or reduction-only timing was captured.

| N=19 mode | Baseline counter elapsed (s) | Candidate counter elapsed (s) |
|---|---|---|
| All | 6.375 / 6.339 / 6.349 | 6.353 / 6.446 / 6.399 |
| Unique | 6.340 / 6.373 / 6.385 | 6.425 / 6.404 / 6.343 |

All counts matched 4,968,057,848 and Unique counts 621,012,754; both variants also matched known All and Unique counts for N=4–12 and 16. The candidate's unchanged host-sum fallback matched N=10 All and Unique at 25% and 50% GPU shares. The candidate mean was 0.71% higher for All and 0.39% higher for Unique; this small uncontrolled sample establishes no performance difference. Host-observed maximum batch durations ranged from 0.273 to 0.284 s, excluding the final reduction; they are not watchdog measurements. N=20/21, cancellation, 128-thread and local-memory paths were not tested. No production change was made; generalizing this approach would require validating mixed shares, cancellation and cleanup, partial groups, overflow and fallback paths. Temporary source and a report remain outside the repository; separate raw run logs were not retained.

## Burnside counting feasibility (2026-12-16)

For N >= 4, Burnside's lemma gives `Unique = (All + 2 * R90 + R180) / 8`, where each rotation term counts boards fixed by that rotation. The inverse quarter-turns have identical fixed sets. A board fixed by a horizontal or vertical reflection would put every queen on its central row or column; under a diagonal reflection an off-diagonal queen attacks its mirror. Thus all four reflection terms vanish. The numerator must be divisible by eight.

A disposable independent CPU experiment exhaustively enumerated boards for N=4–16, directly tested all eight transforms and canonical representatives, and checked both rotation counts against a separate rotation-orbit placement search. A second paired-row search agreed with both rotation counts through N=21. For N=17–21, All and Unique below are existing reference values, not newly enumerated totals; their Burnside results also matched.

| N | All (reference) | R90 | R180 | Unique (reference) |
|---:|---:|---:|---:|---:|
| 19 | 4,968,057,848 | 0 | 44,184 | 621,012,754 |
| 20 | 39,029,188,884 | 480 | 144,620 | 4,878,666,808 |
| 21 | 314,666,222,712 | 704 | 375,664 | 39,333,324,973 |

Five single-threaded CPU rotation-orbit runs on an i7-14700K, Windows, g++ 13.2 `-O3`, measured R180 N=19 / 20 / 21 at 0.027 / 0.194–0.196 / 0.257–0.265 s. These include setup and traversal but exclude process startup; machine load was uncontrolled. They are exploratory CPU times, not GPU speedups. The production GPU All path already prunes and classifies leaves, and its final scalar All count cannot recover the fixed-rotation counts. Experiment source and raw results remain in temporary session storage; no third-party source code was copied.

### End-to-end Burnside prototype

A separate disposable harness combined the previously tested first-row reflection GPU All search with CPU rotation-orbit enumeration and the formula above. It used the GPU's actually enumerated All count, not the production result or a lookup; the rotation executable internally used reference totals only for self-checking. Separate production All and Unique runs and the candidate matched known All and Unique counts for N=4–12, 16 and 19; the candidate's N=19 rotation counts were R90=0 and R180=44,184.

On RTX 4060 / driver 610.88, ILGPU 1.5.3, Release, depth 6, GPU-only and 32,768-task batches, three fresh-process N=19 runs per variant were interleaved as production / candidate / candidate / production / production / candidate. Production Unique used 1,158,842 tasks / 36 batches; the candidate used 2,009,553 / 62. Loaded assembly paths and backing-file SHA-256 hashes were checked on every run; desktop GPU load was uncontrolled.

| Variant | Total elapsed (s) | Maximum host-observed batch (s) |
|---|---|---|
| Production Unique | 6.520 / 6.497 / 6.598 | 0.272 / 0.275 / 0.276 |
| Reflection All + Burnside | 16.762 / 16.795 / 16.805 | 0.405 / 0.395 / 0.390 |

Total includes CUDA initialization, GPU counting and, for the candidate, CPU subprocess and rotation work; it excludes .NET startup, identity checks and GPU disposal. Candidate CPU subprocess wall time was 0.050–0.068 s, including 0.027–0.028 s measured rotation computation. Both variants returned Unique 621,012,754; candidate All was 4,968,057,848. The candidate mean was about 2.57 times production. Since its All traversal was the previously slower reflection prototype, this rejects this combination, not Burnside counting generally. N=20/21, cancellation and mixed CPU/GPU sharing were not tested. Host batch timings do not establish watchdog safety. A 120-second per-process limit and 60-second no-output stall limit with one retry were configured; no stall, retry or device error occurred. Logs and source remain in temporary experiment storage; production was unchanged.

## Border decomposition and orientation experiment (2026-12-16)

An independently written, disposable All-only prototype enumerated nonattacking queens on the outer rows and columns. It retained the lexicographically smallest border tuple across the eight board symmetries, enumerated all completions of that border, and weighted each completion by the number of distinct borders in its orbit. Corners represent one queen even when they occupy two edges. Prefixed inner rows were generated on the host; GPU work items completed the remaining rows using shared-memory DFS stacks. Two variants traversed each retained border from its top or bottom, respectively; this is a fixed orientation comparison, not a per-border orientation heuristic. No external source code was copied.

For All, every board has exactly one border and a border orbit partitions its board orbit. Thus each completion of the chosen border contributes once for each distinct border in that orbit. For Unique, counting every completion of the selected border is insufficient if that border has a nontrivial stabilizer: completions must also be deduplicated under the transformations that preserve the border. A separate exhaustive CPU check enumerated all boards for N=4–12 and independently compared the border-weighted All and stabilizer-deduplicated Unique totals with direct canonicalization and known counts. This check is not an implementation or GPU validation of Unique counting.

Release, RTX 4060 / driver 610.88, ILGPU 1.5.3, SDK 11.0.101, GPU-only and 32,768-task batches. Both prototype orientations returned the known All counts for N=4–12, 16 and 19. At N=19, three fresh-process runs of each variant were interleaved as production / forward / reverse / reverse / forward / production / production / forward / reverse. Loaded prototype and production assembly paths and SHA-256 hashes were checked on every run. Production used its default depth 6; the prototype used depth 4 to limit its much larger task array. The prototype was not tuned across depths. CUDA initialization was excluded; elapsed time includes generation, allocation, transfers, compilation and the counter. Desktop GPU load was uncontrolled.

| N=19 All | Counter elapsed (s) | Maximum host-observed batch (s) | Tasks / batches |
|---|---|---|---|
| Production, depth 6 | 6.366 / 6.397 / 6.372 | 0.289 / 0.294 / 0.277 | 1,158,842 / 36 |
| Border forward, depth 4 | 23.594 / 23.544 / 23.550 | 0.454 / 0.452 / 0.441 | 5,775,946 / 177 |
| Border reverse, depth 4 | 16.200 / 16.191 / 16.089 | 0.753 / 0.746 / 0.718 | 4,786,462 / 147 |

Every run returned 4,968,057,848. Reverse averaged about 31% less elapsed time than forward in this prototype, but still took about 2.53 times the production mean. Task count and work distribution change with orientation, so these runs do not isolate the cause. The algorithms, representations and split depths differ from production; this is not a single-variable benchmark. Host-observed batch durations are not watchdog measurements and do not establish cancellation responsiveness or driver safety. The prototype did not implement Unique, CPU/GPU sharing or cancellation; N=20/21 and adaptive orientation were not tested in this experiment. The prototype was discarded rather than integrated. Source, verification harness and raw results remain in temporary experiment storage, not a persistent repository benchmark.

### Adaptive orientation follow-up

A separate All-only prototype chose forward or reverse once per canonical border. For each orientation, it counted legal extension nodes over the first three unfixed rows; reverse was selected only when its score was lower, with ties selecting forward. It retained the border orbit weights, corner handling and GPU search kernel. The fixed and adaptive variants used the same immutable executable, kernel, split depth 4 and 64-thread groups; the production comparison used its own counter and depth 6. Heuristic preprocessing is included in elapsed time.

Release, RTX 4060 / driver 610.88, ILGPU 1.5.3, SDK 11.0.101, GPU-only and 32,768-task batches. Two interleaved blocks each ran forward / reverse / adaptive / production / reverse / production / forward / adaptive / production / adaptive / reverse / forward, with a fresh process for every run. Each process checked loaded assembly paths and backing-file hashes. CUDA initialization was excluded; desktop GPU load was uncontrolled.

| N=19 All | Counter elapsed (s) | Mean (s) | Maximum host-observed batch range (s) | Tasks / batches |
|---|---|---:|---|---|
| Fixed forward | 23.629 / 23.532 / 23.519 / 23.662 / 23.585 / 23.661 | 23.598 | 0.439–0.450 | 5,775,946 / 177 |
| Fixed reverse | 16.362 / 16.189 / 16.070 / 16.130 / 16.219 / 16.140 | 16.185 | 0.700–0.786 | 4,786,462 / 147 |
| Adaptive | 17.105 / 17.001 / 17.201 / 17.202 / 17.056 / 16.987 | 17.092 | 0.667–0.806 | 4,703,535 / 144 |
| Production, depth 6 | 6.447 / 6.414 / 6.475 / 6.494 / 6.430 / 6.409 | 6.445 | 0.278–0.309 | 1,158,842 / 36 |

All 64 GPU runs matched known counts for N=4–12, 16 and 19; N=19 returned 4,968,057,848. A separate exhaustive CPU check covered border symmetry and Unique for N=4–12; the GPU prototype did not implement Unique. Adaptive averaged 5.6% slower than fixed reverse despite generating fewer prefixes; about 0.020 s per run was spent on the heuristic itself. The cause of the slower batches was not established. The comparison with production is not isolated because its algorithm and split depth differ. This heuristic was discarded; other orientation strategies remain untested.

N=20/21, cancellation and mixed CPU/GPU shares were not tested. Host batch durations do not establish watchdog safety. A controller monitored phase and batch output with a 120-second process limit and 25-second silence limit; no GPU benchmark stalled or required retry. Its timeout handling was separately tested with a deliberately sleeping process. Sources, raw logs, memory measurements and reproducer remain in temporary experiment storage; no production code was changed.

## All-only reflection decomposition experiment (2026-12-16)

The existing corner/side-boundary constraints and leaf classifier jointly determine All weights and Unique representatives; simply flipping their prefixes would not preserve those invariants. A separate disposable All-only prototype independently tested a simpler alternative: top-down DFS over first-row left-half placements weighted by two, plus the fully enumerated center root weighted by one for odd boards. It split at depth 6, used 64-thread groups and two shared DFS arrays, and had no Unique classifier. It did not implement border constellations or bottom-up orientation.

On RTX 4060 / driver 610.88, ILGPU 1.5.3, SDK 11.0.101, Release, GPU-only and 32,768-task batches, production and prototype matched canonical All counts at N=8, 9, 10, 12, 16 and 19; N=9 exercises the odd-center case. N=19 runs used fresh processes in production / candidate / candidate / production / production / candidate order. Startup checks verified the loaded assembly path and SHA-256 for each variant. CUDA initialization was excluded; desktop GPU load was uncontrolled.

| Variant | Counter elapsed (s) | Maximum host-observed batch (ms) | Tasks / batches |
|---|---|---|---|
| Production | 6.480 / 6.504 / 6.476 | 282.2 / 304.1 / 289.8 | 1,158,842 / 36 |
| Reflection candidate | 16.551 / 16.755 / 16.639 | 398.9 / 392.3 / 402.9 | 2,009,553 / 62 |

All N=19 runs returned 4,968,057,848. Mean elapsed was about 2.57 times production; this candidate was discarded. OS process peak working sets were 410,730,496–411,828,224 bytes for production and 316,641,280–317,927,424 bytes for the candidate. Private bytes sampled at 10 ms peaked at 585,883,648–596,017,152 and 456,396,800–458,817,536 bytes respectively; sampled peaks may be missed. Estimated device payloads were 92,707,360 and 80,382,120 bytes, not measured VRAM peaks. Batch timings include host launch and synchronization and do not establish watchdog safety.

The prototype did not test Unique, mixed CPU/GPU shares, cancellation, bottom-up orientation or N=20/21, and is not production-ready. This result rules out neither alternative border decomposition nor task orientation. Its source, runner and raw results remain in session artifacts rather than a persistent repository benchmark; no third-party source code was copied.

## Larger boards: feasibility assessment

N=21 is available for explicitly selected GPU calculations. The current CPU CountOnly path uses published-count lookup from N=21 when a count is available, so comparing a real GPU calculation to this lookup would not show a speedup.

For N=21 the stored reference counts are 39,333,324,973 Unique and 314,666,222,712 All. Both fit the counter's signed 64-bit result type, and the 21-column masks and absolute diagonal bits fit the current 32-bit and 64-bit representations respectively. The user confirmed that a Unique GUI run returned the reference count in 600.1 s on the RTX 4060. A later GPU spike run returned the reference All count; details are below. An end-to-end full-solver run through `BitmaskSolver` also returned the canonical All count in 394.799 s including initialization.

The N=21 Unique result is one user-reported run, not a controlled benchmark; GPU load, task distribution, batch duration, and initialization may affect elapsed time. The preceding N=20 Unique GUI time was 73.8 s. N=22 and higher are unsupported and should not be inferred from these measurements.

At depth 6, each generated prefix uses 80 bytes in the device metadata, state, six-row prefix, task map, and output buffers, excluding allocation overhead. The previously observed 2,778,575 N=21 tasks would require about 212 MiB for those buffers; actual peak device and host memory include other allocations, lists and copies. A fixed 32,768-task batch does not guarantee a safe kernel duration on a Windows display GPU; a larger board could trigger the display-driver timeout or delay cancellation.

Further validation should exercise N=21 All through the full solver and GUI, repeat Unique and smaller-board regressions, and measure cancellation responsiveness where feasible. Use an alternate accelerator or other independent verification where feasible. Report hardware, load, failures and variance; do not describe the lookup as a CPU search benchmark. Batch sizing and display-driver safety remain open concerns.

### N=21 All GPU counter validation (2026-12-16)

A fresh Release spike run on the NVIDIA GeForce RTX 4060, driver 610.88, with ILGPU 1.5.3 and SDK 11.0.101 used depth 6, 100% GPU tasks and 32,768-task batches. It enumerated 2,778,575 prefixes and returned **314,666,222,712**, matching the reference. The spike called the production GPU counter, not the full solver or GUI; the reference count was used for validation after counting. CUDA initialization took 0.181 s; counter elapsed was 398.127 s, including 0.227 s prefix generation. Process wall time was 399.626 s. The 85 synchronized batches totaled 397.616 s; the longest host-observed batch was 8.592 s.

The process's OS-reported peak working set observed by the monitor was 633.68 MiB. Maximum sampled private bytes were 945.76 MiB; maximum sampled device-wide GPU memory was 2,233 of 8,188 MiB, including display and other applications (first sample: 1,763 MiB). The monitor took 193 samples about 2.07 s apart, so sampled peaks can miss short-lived spikes. Per-process GPU memory was unavailable under WDDM. Display load was not isolated; this single run is not a controlled performance comparison. Kernel selection follows the RTX 4060 name and capability checks but was not independently traced. The host-observed batch time does not establish watchdog safety or cancellation responsiveness.

Reproduce with `dotnet run -c Release --project NQueen.GpuSpike -- 21 --depth=6 --gpu-percent=100 --batch-size=32768 --skip-cpu-baseline`. This skips the separate CPU baseline, which would be a known-count lookup at N=21.

## Batch-size investigation (2026-12-15)

Release spike, All / GPU-only, depth 6, ILGPU 1.5.3, SDK 11.0.101, RTX 4060, driver 610.88. Each run used a fresh process, validated its canonical count, and measured the counter end-to-end including prefix generation and kernel compilation but excluding CUDA initialization (0.13–0.19 s). Display GPU load was not controlled. N=19 runs were interleaved as 32,768 / 8,192 / 8,192 / 32,768 / 32,768 / 8,192; N=20 ran once at 8,192 then once at 32,768.

| N | Batch size | End-to-end (s) | Maximum host-observed batch (s) |
|---:|---:|---|---|
| 19 | 32,768 | 9.488 / 9.616 / 9.656 | 0.399 / 0.407 / 0.408 |
| 19 | 8,192 | 12.565 / 12.729 / 12.788 | 0.145 / 0.148 / 0.147 |
| 20 | 32,768 | 74.622 | 2.190 |
| 20 | 8,192 | 96.748 | 0.777 |

N=19 prefix generation took 0.157–0.200 s; at N=20 it took 0.220–0.255 s. Synchronized batches accounted for 9.088–9.248 s at N=19 with the default batch and 74.121 s in the N=20 default run. These are host-observed elapsed times, not pure GPU execution or proof of a particular kernel bottleneck. A single `nvidia-smi` sample during the sweep showed 100% GPU utilization, which does not establish occupancy or rule out divergence. Kernel profiling was unavailable at the time; subsequent captures are described below.

The smaller batch was about 32% slower by the N=19 means and about 30% slower in the single N=20 comparison, while reducing the observed maximum batch time. The N=20 comparison is not replicated, and none of these measurements guarantee cancellation latency or display-driver safety; the 2.190 s host time is not a GPU watchdog measurement. Production remains at 32,768.

## N=19 kernel profiling and stack experiment (2026-12-15)

Nsight Compute 2026.4.1 on RTX 4060, driver 610.88, profiled one first and one middle `Kernel_CountKernel` launch in separate Release All / GPU-only runs (depth 6, batch size 32,768, ILGPU 1.5.3). Both full runs returned 4,968,057,848. Each sample used 43 blocks of 768 threads; the first used 18 profiler replay passes, the middle 22. Timings under replay are not normal application timings, and two batches do not represent every workload.

| Metric | First batch | Middle batch |
|---|---:|---:|
| Profiled kernel duration | 200.76 ms | 271.58 ms |
| Achieved occupancy | 73.73% | 75.19% |
| Active threads per warp | 10.54 | 10.16 |
| Registers per thread | 33 | 33 |
| Scheduler cycles with no eligible warp | 61.02% | 59.60% |
| L2 throughput / peak | 79.21% | 75.29% |
| DRAM throughput / peak | 0.60% | 0.61% |

The middle capture's source counters show frequent local load/store instructions and memory-related stalls; generated code had no C# line attribution, so those instructions cannot be conclusively assigned to either array. Low active-lane counts can reflect branching, early thread completion, and other effects. Zero reported local-memory *spills* does not mean the explicitly allocated local arrays incur no local-memory accesses. These are observations, not proof of a specific bottleneck or a guaranteed speedup.

An experiment packed each DFS row's saved alternatives and queen into one 64-bit local stack entry to reduce backtracking loads. Six unprofiled fresh-process N=19 All runs, ordered baseline / candidate / candidate / baseline / baseline / candidate, all matched 4,968,057,848. Baseline end-to-end times were 9.396 / 9.329 / 9.367 s; candidate times were 13.464 / 13.479 / 13.232 s, about 43% slower by the means. Initialization was excluded; display GPU load was not controlled. Small-board All/Unique CUDA checks and 12 GPU counter tests also passed. The candidate was discarded; no production solver change was retained. No N=20 or N=21 candidate run was made.

## GPU task grouping experiment (2026-12-15)

A discarded prototype stably bucketed GPU task indices by corner/side class and a two-row lookahead score: the legal moves at the prefix row plus the legal moves at the next row across those children. It preserved task payloads and CPU/GPU assignment, and estimated work on the host. This heuristic does not measure full subtree size. Its preprocessing was included in end-to-end time, but not separately timed.

Release spike, RTX 4060 / driver 610.88, ILGPU 1.5.3, SDK 11.0.101, GPU-only, depth 6, 32,768-task batches. Each run used a fresh process, including prefix generation, grouping where applicable, device allocation and kernel compilation but excluding CUDA initialization. Display GPU load was not controlled. Runs were ordered baseline / candidate / candidate / baseline, with an additional baseline / candidate pair for N=17. All runs matched their canonical counts.

| N and mode | Baseline end-to-end (s) | Grouped end-to-end (s) | Slower by mean |
|---|---|---|---:|
| 17 All | 0.429 / 0.426 / 0.428 | 0.447 / 0.455 / 0.454 | 5.7% |
| 17 Unique | 0.425 / 0.427 / 0.422 | 0.478 / 0.452 / 0.449 | 8.2% |
| 19 All | 9.431 / 9.375 | 10.238 / 10.227 | 8.8% |
| 19 Unique | 9.423 / 9.224 | 10.234 / 10.044 | 8.7% |
| 20 All | 70.995 / 72.307 | 79.691 / 79.379 | 11.0% |

N=19 All synchronized batch totals were 8.995–9.014 s baseline and 9.808–9.827 s grouped; N=20 All totals were 70.551–71.841 s baseline and 78.883–79.188 s grouped. Maximum host-observed N=20 batch times were 2.091–2.119 s baseline and 2.048–2.068 s grouped; these are not GPU watchdog timings and do not guarantee display-driver safety. The candidate also passed small-board All/Unique CUDA checks and 12 GPU counter tests. No N=20 Unique or N=21 candidate run or candidate kernel profile was performed; the cause of the slowdown is unmeasured. The prototype was discarded, leaving the production task order unchanged. These results reject this estimator under the tested conditions, not every possible grouping strategy.

## Dynamic scheduling experiment (2026-12-15)

An experimental kernel used up to 24,576 worker threads per 32,768-task batch. Each worker claimed individual task indices via a global atomic counter until the batch was exhausted; the counter was reset between synchronized batches. The DFS and output per task were unchanged. The experimental baseline also allocated and initialized the queue buffer, but used the original static kernel. Both variants included the buffer setup; this is not a byte-for-byte production baseline.

Release spike, All / GPU-only, depth 6, RTX 4060 / driver 610.88, ILGPU 1.5.3, .NET 11 SDK. Fresh processes included prefix generation, allocations and kernel compilation but excluded CUDA initialization (0.135–0.162 s). Display GPU load was not controlled. N=19 order was baseline / dynamic / dynamic / baseline; N=20 used that order followed by dynamic / baseline / baseline / dynamic. All runs matched canonical counts (N=19: 4,968,057,848; N=20: 39,029,188,884).

| N | Baseline end-to-end (s) | Dynamic end-to-end (s) | Difference by mean |
|---|---|---|---:|
| 19 | 9.410 / 9.438 | 9.286 / 9.330 | 1.2% faster |
| 20 | 72.005 / 71.980 / 71.788 / 71.788 | 70.838 / 71.100 / 71.445 / 70.947 | 1.1% faster |

N=20 maximum host-observed batch times were 2.130 / 2.139 / 2.135 / 2.133 s baseline and 2.123 / 2.120 / 2.086 / 2.110 s dynamic; these are not GPU watchdog timings and cannot establish display-driver safety. CUDA All and Unique counts also matched at N=8, 12 and 16 for the candidate. N=20 Unique and N=21 were not tested, nor were cancellation latency or kernel hardware counters. The small timing difference is not sufficient evidence to justify production complexity, and the prototype was removed. These results do not rule out other queue designs or task granularities.

## Shared-memory DFS stack (2026-12-15)

The CUDA kernel stores saved DFS alternatives in shared memory, indexed by row and thread within a group. The verified NVIDIA GeForce RTX 4060 uses 64 threads per group; other capable CUDA devices use 128. Board state remains thread-local. Devices that do not meet the shared-kernel capability checks and other accelerators retain the local-stack kernel. Batches, task mapping, progress and cancellation checks remain in the counter. The shared stack uses 5,376 bytes per 64-thread group or 10,752 bytes per 128-thread group. A fixed batch size does not guarantee display-driver safety or cancellation latency.

Release, RTX 4060 / driver 610.88, Windows WDDM, i7-14700K, ILGPU 1.5.3, SDK 11.0.101, GPU-only, depth 6, 32,768-task batches. Fresh processes included prefix generation, allocations and kernel compilation but excluded CUDA initialization; display GPU load was not controlled. At N=19, a matched experimental harness used identical 128-thread launch geometry and task mapping for both variants, differing only in stack allocation and addressing. Runs were ordered local / shared / shared / local / local / shared. All returned canonical counts.

| N=19 mode | Local end-to-end (s) | Shared end-to-end (s) | Faster by mean |
|---|---|---|---:|
| All | 9.279 / 9.198 / 9.170 | 6.674 / 6.706 / 6.622 | 27.7% |
| Unique | 9.182 / 9.177 / 9.185 | 6.764 / 6.689 / 6.716 | 26.8% |

Integrated counter N=19 All took 6.743 / 6.692 s and Unique 6.748 / 6.717 s. Single integrated N=20 runs returned 39,029,188,884 All in 49.323 s and 4,878,666,808 Unique in 49.406 s. A single N=21 Unique run returned 39,333,324,973 in 405.649 s, excluding 0.162 s initialization. These N=20/21 measurements were not interleaved with a production baseline. Integrated maximum host-observed batch times were 1.617 s for N=20 All, 1.619 s for N=20 Unique and 8.959 s for N=21 Unique. These are not GPU watchdog timings and do not guarantee display-driver safety; cancellation is observed between batches. CUDA checks also covered small boards, mapped partial batches and mixed shares. N=21 All was not run. Occupancy was not measured because hardware performance-counter access was denied. No GPU memory-leak conclusion follows from these performance runs.

## Shared-stack group-size experiment (2026-12-15)

Release snapshots compared 64, 128 and 256 threads per group on Windows WDDM, i7-14700K, RTX 4060, driver 610.88, ILGPU 1.5.3 and SDK 11.0.101. Each variant used the corresponding shared-stack stride, allocation, capability guard and launch geometry. The only production-source difference was the group-size constant. Separate binaries were built outside the repository; a startup hook checked the loaded GPU assembly path and SHA-256 on every run. Each fresh process used GPU-only, depth 6 and 32,768-task batches. Display GPU load was not controlled.

Counter elapsed includes prefix generation, allocations, kernel setup and warm-up, launches, synchronization and aggregation; CUDA initialization is excluded. Maximum batches below are host-observed launch-and-synchronization times, not GPU-event or watchdog measurements. Counts matched in every run: N=19 All 4,968,057,848 and Unique 621,012,754; N=20 All 39,029,188,884 and Unique 4,878,666,808.

| N / mode | Group | Counter elapsed (s) | Maximum batch (s) | Mean change vs 128 |
|---|---:|---|---|---:|
| 19 / All | 128 | 6.717 / 6.697 / 6.657 | 0.296 / 0.297 / 0.298 | baseline |
| 19 / All | 64 | 6.393 / 6.409 / 6.408 | 0.280 / 0.282 / 0.283 | 4.3% faster |
| 19 / All | 256 | 7.123 / 7.052 / 7.117 | 0.335 / 0.336 / 0.319 | 6.1% slower |
| 19 / Unique | 128 | 6.766 / 6.642 / 6.752 | 0.319 / 0.311 / 0.315 | baseline |
| 19 / Unique | 64 | 6.423 / 6.411 / 6.400 | 0.289 / 0.287 / 0.280 | 4.6% faster |
| 19 / Unique | 256 | 7.020 / 7.027 / 6.991 | 0.312 / 0.325 / 0.321 | 4.4% slower |
| 20 / All | 128 | 49.333 / 49.624 / 49.454 | 1.521 / 1.484 / 1.547 | baseline |
| 20 / All | 64 | 47.731 / 47.882 / 47.706 | 1.504 / 1.423 / 1.486 | 3.4% faster |
| 20 / Unique | 128 | 49.302 / 49.975 / 49.906 | 1.564 / 1.578 / 1.584 | baseline |
| 20 / Unique | 64 | 47.521 / 47.871 / 47.681 | 1.448 / 1.508 / 1.591 | 4.1% faster |

N=19 run order (group followed by A for All or U for Unique): 128A / 64U / 256A / 64A / 128U / 256U; 256U / 128A / 64U / 256A / 64A / 128U; 64A / 256U / 128U / 256A / 128A / 64U. N=20: 128A / 64U / 64A / 128U; 64U / 128A / 128U / 64A; 64A / 128U / 128A / 64U. The 256 variant was not measured at N=20.

Shared memory per group was 5,376 / 10,752 / 21,504 bytes at 64 / 128 / 256 respectively. Task-buffer estimates, independent of group size, were 88.41 MiB at N=19 and 143.43 MiB at N=20, excluding allocator overhead; process peak memory was not measured. Focused test runs with CUDA enabled passed 21/21 for 128 and 24/24 for each candidate, covering small-board All/Unique and mixed shares, partial batches, cancellation, and synthetic N=21 deep-prefix cases; CPU-accelerator tests covered the fallback. No full N=21 candidate run or insufficient-capability CUDA fallback test was performed.

The 64-thread variant is promising on this RTX 4060, but one device cannot establish a portable default. Production therefore selects 64 only when ILGPU reports the exact device name `NVIDIA GeForce RTX 4060`; CUDA devices with other names and all non-CUDA accelerators retain their existing 128-thread shared kernel or local-stack fallback as appropriate. An exact-name match intentionally fails closed if the runtime uses a different name. The data do not establish why 64 was faster, and do not prove cancellation latency or driver-watchdog safety. Isolated experiment builds remain in session storage, not as a persistent repository benchmark.

The production selector and both shared-kernel geometries were verified with CUDA-enabled tests. On the RTX 4060, N=19 All and Unique returned canonical counts 4,968,057,848 and 621,012,754 in 6.475 s and 6.427 s respectively, with maximum host-observed batches 287.3 ms and 274.3 ms. These are single post-change runs, not another controlled comparison.

## Shared-stack profiling follow-up (2026-12-15)

Release spike on Windows WDDM, i7-14700K, RTX 4060, driver 610.88, ILGPU 1.5.3 and SDK 11.0.101. Three fresh-process N=19 runs per mode were interleaved All / Unique / All / Unique / All / Unique, with GPU-only, depth 6, compact prefixes and 32,768-task batches. Every run used 1,158,842 tasks and 36 batches and matched its canonical count: 4,968,057,848 All and 621,012,754 Unique. Display GPU load was not isolated.

| Mode | Counter elapsed (s) | Mean prefix generation (s) | Mean synchronized batches (s) | Mean maximum batch (s) |
|---|---|---:|---:|---:|
| All | 6.669 / 6.780 / 6.837 | 0.098 | 6.462 | 0.317 |
| Unique | 6.703 / 6.740 / 6.818 | 0.097 | 6.448 | 0.318 |

Counter elapsed includes prefix generation, allocations and transfers, kernel setup and warm-up, launches and synchronization, and result transfer. CUDA initialization took 0.134–0.162 s separately. Synchronized batches account for about 95.5% of mean counter elapsed; they include host launch and synchronization overhead, not just GPU execution. The spike reports batch sum and maximum, not individual first or middle batch timings. These host timings do not establish display-driver watchdog safety or cancellation latency.

Nsight Compute 2026.4.1 was available, but querying GPU metrics returned `ERR_NVGPUCTRPERM`; no shared-kernel hardware counters were collected. Nsight Systems was not available on PATH. The available Visual Studio trace was allocation-only and not a CPU or CUDA kernel trace for this run. A 500 ms `nvidia-smi` sample reached 100% GPU utilization, but coarse device-wide telemetry cannot establish the limiting resource. The measurements show that batched counting dominates this scope; they do not distinguish divergence, scheduling, memory latency, launch overhead or other causes. No optimization was selected on this evidence.

Reproduce the timing runs after building Release with `dotnet NQueen.GpuSpike\bin\Release\net11.0\NQueen.GpuSpike.dll 19 --skip-cpu-baseline`; add `--unique` for Unique.

### Elevated detailed shared-stack capture

After the preceding permission denial, two Nsight Compute 2026.4.1 captures succeeded in a single user-approved elevated session without changing NVIDIA counter permissions. A fresh Release build of the actual spike referenced the production `NQueen.Gpu` shared kernel. The environment was Windows WDDM, RTX 4060, driver 610.88, ILGPU 1.5.3, SDK 11.0.101, N=19 All, depth 6, 100% GPU and 32,768 tasks per full batch. A separate unprofiled complete run verified 4,968,057,848. Each profiled process was stopped after its selected capture; it did not itself verify the full count.

| Metric | First batch | Batch 17 |
|---|---:|---:|
| Kernel replay passes | 22 | 24 |
| Profiled duration | 131.48 ms | 210.24 ms |
| Achieved occupancy | 49.71% | 50.98% |
| Active threads per warp | 10.53 / 32 | 10.39 / 32 |
| Scheduler cycles with no eligible warp | 42.10% | 40.21% |
| L2 throughput / peak | 68.23% | 72.26% |
| DRAM throughput / peak | 0.55% | 0.58% |

Each capture targeted one 256-block launch of `Kernel_CountSharedKernel`, with 128 threads per block. The preceding one-task launch was warm-up; kernel replay skips were 1 and 17. Replay duration is not ordinary application timing. Two batches do not represent all 36; GPU load was not isolated. A warning reported slow workload launching, but both captures completed. No driver safety or cancellation-latency conclusion follows.

Sampled instruction dependencies include a local-memory load followed by a long-scoreboard consumer. Nearby generated instructions decrement a register, load local and shared memory, and shift the local result, resembling backtracking's board and stack reads. The generated instructions lacked C# line attribution, so this correspondence is a hypothesis, not a confirmed source-level cause or speedup. Backtracking state is a possible avenue for an independently implemented experiment. Reducing shared-memory use to improve theoretical occupancy is also a hypothesis; higher occupancy alone does not establish improved performance. No production code was changed.

To reproduce, build the Release spike and run Nsight Compute as administrator on the target machine. For example, with `ncu` and the built `NQueen.GpuSpike.exe` on PATH, use `ncu --replay-mode kernel --kernel-name regex:Kernel_CountSharedKernel --launch-skip 1 --launch-count 1 --kill 1 --section SpeedOfLight --section LaunchStats --section Occupancy --section ComputeWorkloadAnalysis --section InstructionStats --section MemoryWorkloadAnalysis --section SchedulerStats --section WarpStateStats --section SourceCounters --export n19-first NQueen.GpuSpike.exe 19 --depth=6 --gpu-percent=100 --batch-size=32768 --skip-cpu-baseline`; change the skip to 17 for batch 17. The `--kill 1` capture does not validate the full count, so run the application separately without profiling as well.

### Production 64-thread timing follow-up (2026-12-19)

Six fresh Release processes alternated All and Unique (three runs per mode) on Windows WDDM, Intel Core i7-14700K, RTX 4060 (8,188 MiB), driver 610.88, ILGPU 1.5.3 and .NET SDK 11.0.101. Each used N=19, depth 6, 100% GPU tasks, 32,768-task batches and `--skip-cpu-baseline`; production selected its 64-thread shared-stack kernel. GPU utilization snapshots were 0% before and 4% after the run series, but load was not continuously monitored or controlled. All runs processed 1,158,842 tasks in 36 batches and returned the canonical count.

| Mode | Count | Counter elapsed (s), mean (range) | Synchronized batches (s), mean (range) | Prefix generation (mean) | Maximum batch (s), range |
|---|---:|---|---|---:|---|
| All | 4,968,057,848 | 6.418 (6.401–6.439) | 6.107 (6.086–6.138) | 96 ms | 0.284–0.299 |
| Unique | 621,012,754 | 6.428 (6.393–6.463) | 6.122 (6.080–6.159) | 95 ms | 0.280–0.284 |

Elapsed-time sample CV was 0.30% for All and 0.54% for Unique. CUDA initialization (138–186 ms) is excluded from counter elapsed; counter elapsed includes compilation, warm-up and other counter work. Synchronized batches account for about 95% of observed counter elapsed, but host batch durations include launch and synchronization and are not kernel-only timings. Nsight Compute 2026.4.1 was installed, but querying metrics returned `ERR_NVGPUCTRPERM`; Nsight Systems was not available on PATH. The earlier elevated detailed capture used 128 threads per block, not this production 64-thread path, so its hardware counters alone do not characterize this run.

### Elevated production 64-thread capture (2026-12-19)

After reopening Visual Studio as administrator, Nsight Compute 2026.4.1 successfully captured two launches of the production `Kernel_CountSharedKernel64` without changing NVIDIA counter permissions. Conditions: Windows WDDM, RTX 4060 (8,188 MiB), driver 610.88, ILGPU 1.5.3, SDK 11.0.101, Release, N=19 All, depth 6, 100% GPU tasks and 32,768 tasks per full batch. GPU utilization snapshots were 9% before and after the captures; load was not isolated. A separate unprofiled run returned the canonical count 4,968,057,848 in 6.468 s counter elapsed, with 1,158,842 tasks, 36 batches and a 286 ms maximum host-observed batch.

| Metric | First batch | Batch 17 |
|---|---:|---:|
| Kernel replay passes | 22 | 24 |
| Kernel duration under replay | 130.71 ms | 211.52 ms |
| Achieved occupancy | 50.27% | 52.30% |
| Active threads per warp | 10.53 / 32 | 10.39 / 32 |
| Scheduler cycles with no eligible warp | 42.45% | 40.33% |
| L2 throughput / peak | 68.84% | 73.21% |
| DRAM throughput / peak | 0.55% | 0.64% |

Nsight's warp-state analysis reports approximately 5.4 and 4.8 cycles per warp per instruction interval waiting on L1TEX scoreboard dependencies, with 1.16 and 1.26 eligible warps per scheduler. That stall category includes local, global, surface and texture operations; it does not identify a specific access. The reports show no local or shared spilling requests, but sampled instructions include explicit local and shared loads. There is no C# line mapping that identifies a particular array or operation. Dependent local DFS-state loads are therefore an investigation hypothesis, not a confirmed cause. L2 hit rate was about 99.6% in both captures. Each block used 31 registers per thread and 5.38 KiB static shared memory; theoretical occupancy was 66.67%, limited by shared-memory use, but higher occupancy alone does not establish a speedup.

Both launches used 512 blocks of 64 threads. The captures used the documented sections and command above with launch skips 1 and 17; `--kill 1` stopped each profiled process after capture, so the profiled runs themselves did not verify the full count. Replay durations are not normal application timings. Capture wall times were 23.7 and 42.4 s; Nsight warned about slow workload launching, but both completed. Two replayed batches are not representative proof of the limiting resource, display-driver safety, cancellation latency or a speedup. Low active lanes and eligible-warp availability motivate investigating divergence and dependency latency, but do not by themselves establish the root cause. The `.ncu-repz` reports are retained as local session artifacts, not committed to the repository.

## Packed shared-stack backtracking experiment (2026-12-15)

An isolated candidate stored the placed-column index in bits 27–31 of each 32-bit stack entry alongside saved alternatives, reconstructing the placed bit during backtracking instead of reading it from the local board. The board remained populated for symmetry classification. For supported N up to 21, the alternatives fit below bit 27 and the column index fits in five bits. This is distinct from the earlier discarded packed 64-bit local-stack experiment. The candidate was discarded; production code is unchanged.

Release, Windows WDDM, i7-14700K, RTX 4060, driver 610.88, ILGPU 1.5.3, SDK 11.0.101, N=19, GPU-only, depth 6, 32,768-task batches. Separate baseline and candidate builds used an identical startup hook to check the loaded GPU assembly path and SHA-256 for every fresh process. Desktop GPU load was not controlled. Counter time includes generation, allocations, kernel setup and warm-up, batches and aggregation; CUDA initialization is excluded. Batch totals and maxima are host-observed launch-and-synchronization times, not GPU-event or watchdog timings.

| Mode / build | Counter elapsed (s) | Batch total (s) | Maximum batch (s) |
|---|---|---|---|
| All / baseline | 6.678 / 6.740 / 6.830 | 6.381 / 6.438 / 6.526 | 0.299 / 0.316 / 0.305 |
| All / candidate | 6.902 / 6.813 / 6.924 | 6.562 / 6.512 / 6.619 | 0.302 / 0.306 / 0.304 |
| Unique / baseline | 6.723 / 6.709 / 6.848 | 6.418 / 6.408 / 6.541 | 0.306 / 0.323 / 0.309 |
| Unique / candidate | 6.883 / 6.968 / 6.932 | 6.580 / 6.636 / 6.616 | 0.315 / 0.308 / 0.305 |

Run order, B for baseline and C for candidate, A for All and U for Unique: BA / CA / CU / BU / CA / BA / BU / CU / BA / CA / CU / BU. Every run processed 1,158,842 tasks in 36 batches and matched 4,968,057,848 All or 621,012,754 Unique. Candidate mean elapsed was 1.9% slower for All and 2.5% slower for Unique in this small sample; N=20 was not run. The candidate passed 32 focused tests, including CUDA shared-stack tests, small-board share checks and the synthetic N=21 deep-prefix case. This is not exhaustive N=21 validation. Device task buffers were estimated at 88.4 MiB; peak memory was not measured. No new hardware profile was collected, so these timings do not establish the original stall's cause.

An initial comparison was invalid because both labeled builds accidentally ran the original binary; it was excluded and the entire comparison above was rerun with verified paths and hashes. The temporary experiment source, binaries, tests and provenance hook were retained as session artifacts, not shipped as a reproducible repository benchmark.

## Compact prefix storage (2026-12-15)

Tasks store only the `depth` occupied board rows instead of `N` rows. Both CPU and GPU task consumers use that prefix stride; list growth and copies remain. This is a peak-memory optimization, not a confirmed leak fix.

A temporary fresh-process Release harness measured the counter on an RTX 4060, ILGPU 1.5.3, SDK 11.0.101, All, 100% GPU, depth 6 and 32,768-task batches. Counter elapsed time included generation, compilation, allocation, transfers and counting, but excluded CUDA initialization. Working set is the OS process peak; private bytes were sampled every 10 ms after initialization and may miss peaks. Display load was uncontrolled; baseline runs preceded candidate runs rather than being interleaved. The harness was temporary and is not included in the repository.

| N | Variant | End-to-end (s) | Allocated bytes | Peak working set (MiB) | Sampled peak private (MiB) |
|---|---|---|---|---|---|
| 19 | Before | 7.108 / 7.160 | 593,231,264 / 593,324,840 | 501.3 / 500.2 | 762.5 / 761.1 |
| 19 | Compact | 7.018 / 6.953 | 330,331,352 / 330,441,416 | 396.4 / 390.6 | 568.5 / 566.6 |
| 20 | Before | 51.023 | 1,111,596,496 | 721.7 | 1,159.2 |
| 20 | Compact | 49.705 | 601,674,112 | 536.3 | 810.9 |

All counts matched: N=19 4,968,057,848 and N=20 39,029,188,884. N=19 Unique also matched 621,012,754 before and after. The measured N=20 allocations fell about 46% and peak working set about 26%; a single comparison is not sufficient to establish an elapsed-time improvement. N=21 was not measured with this change. CUDA partial-batch, mixed-share and cancellation tests and CPU-accelerator count tests also passed.

## Shared-stack task depth investigation (2026-12-15)

Release spike on Windows, i7-14700K, RTX 4060, driver 610.88, ILGPU 1.5.3, SDK 11.0.101, GPU-only, 32,768-task batches and compact prefixes. Each run was a fresh process. Counter elapsed time includes prefix generation, allocations, transfers, kernel compilation, warm-up, synchronized batches and reduction; CUDA initialization was measured separately. Display GPU load was uncontrolled; snapshots before and after showed 7% and 6% utilization respectively, not continuous load measurements.

At N=19, three interleaved repetitions per depth and mode all returned the canonical All count 4,968,057,848 or Unique count 621,012,754. CUDA initialization ranged from 0.135 to 0.200 s. Maximum batch times are host-observed launch-and-synchronization times, not GPU watchdog measurements.

| Depth / mode | Counter elapsed (s) | Maximum batch (s) |
|---|---|---|
| 5 / All | 6.309 / 6.295 / 6.303 | 1.960 / 1.962 / 1.959 |
| 5 / Unique | 6.229 / 6.275 / 6.259 | 1.964 / 1.963 / 1.991 |
| 6 / All | 6.708 / 6.721 / 6.660 | 0.301 / 0.307 / 0.312 |
| 6 / Unique | 6.664 / 6.748 / 6.702 | 0.301 / 0.300 / 0.305 |
| 7 / All | 7.622 / 7.623 / 7.735 | 0.051 / 0.052 / 0.053 |
| 7 / Unique | 7.661 / 7.675 / 7.698 | 0.055 / 0.056 / 0.053 |

Run order, with A for All and U for Unique: 5A / 6U / 7A / 5U / 6A / 7U; 6A / 7U / 5A / 6U / 7A / 5U; 7A / 5U / 6A / 7U / 5A / 6U. Depth 5 was 5.9% and 6.7% faster by the means for All and Unique respectively; depth 7 was about 14.4–14.5% slower than depth 6.

| N=20 depth / mode | Counter elapsed (s) | Initialization (s) | Maximum batch (s) | Tasks |
|---|---:|---:|---:|---:|
| 5 / All | 48.094 | 0.155 | 11.945 | 221,593 |
| 6 / All | 49.820 | 0.152 | 1.496 | 1,879,998 |
| 5 / Unique | 47.813 | 0.163 | 11.569 | 221,593 |
| 6 / Unique | 50.208 | 0.144 | 1.575 | 1,879,998 |

These are single N=20 runs in table order, with canonical counts of 39,029,188,884 All and 4,878,666,808 Unique. Depth 5 was 3.5% and 4.8% faster respectively, but the longest observed batches were over seven times longer. Cancellation is checked between synchronized batches; neither cancellation latency nor driver-watchdog safety was measured. Depth 6 remains the default: these results do not justify trading significantly longer batches for the observed time savings. N=21 was not tested.

The estimated device task-buffer payload is `(56 + 4 * depth)` bytes per task, excluding allocator and CUDA overhead. At N=19 the estimates are 10.8, 88.4 and 618.8 MiB for depths 5, 6 and 7; at N=20 they are 16.1 and 143.4 MiB for depths 5 and 6. These are not measured device peaks, and host memory was not sampled.

Reproduce a case after building Release with `dotnet NQueen.GpuSpike\bin\Release\net11.0\NQueen.GpuSpike.dll 19 --depth=5 --skip-cpu-baseline`; change the depth and board size and add `--unique` as needed.

## Status

On ILGPU 1.5.1, one exploratory Unique comparison gave N=18 GPU 1.33 s vs CPU 3.22 s, N=19 GPU 9.55 s vs CPU 23.65 s, and N=20 GPU 73.04 s vs CPU 190.97 s. N=18/19 were CPU-first, N=20 GPU-first, and device initialization (0.16–0.18 s) was excluded from GPU times. The N=20 run overlapped a build and test discovery, so its CPU timing may be affected. Counts matched the canonical Unique values. These are isolated runs, not controlled benchmark statistics.

With ILGPU 1.5.3, the actual CUDA Unique solver returned canonical counts for N=4–20; N=20 took 73.14 s including device initialization. This was a solver run, not a GUI measurement.

Exploratory measurements on an Intel Core i7-14700K / NVIDIA RTX 4060; not a statistically controlled benchmark. At N=18, GPU-only took 1.61 s versus 3.45 s for production CPU; tested hybrid shares (25–75% GPU) took 2.12–3.34 s. At N=19, depth-5 GPU-only repeated at 9.83/9.77 s; depth 6/7 took 9.93/11.05 s. Hybrid shares at 95/90/75/50/33% GPU took 10.61/11.57/14.69/18.53/21.86 s. At N=20, GPU-only took 75.24 s versus 188.60 s for CPU; hybrid shares at 95/90/75% GPU took 83.29/89.65/111.79 s. GPU-only was fastest at every measured size/share. These are exploratory measurements, not controlled benchmark statistics. See `CHANGELOG.md` for caveats and follow-up measurements.

Two alternating-order N=20 comparisons measured GPU 72.74/72.70 s plus 0.14/0.18 s device initialization versus CPU 188.97/193.14 s; both counts matched 39,029,188,884. One N=19 comparison was affected by load (GPU 12.54 s, CPU 41.93 s); the other measured 9.84 s versus 24.14 s. These runs used the benchmark counter rather than the GUI and do not establish controlled performance statistics.

A separate hardware verification used the actual opt-in solver and CUDA backend: N=4, 8, 12, 17, 19, and 20 all matched the known counts, with N=20 taking 72.52 s including device initialization. This did not measure WPF rendering or user interaction.
