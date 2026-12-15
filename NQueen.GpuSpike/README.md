# Experimental CUDA CountOnly prototype

This standalone spike benchmarks the optional GPU path for counting all or unique N-Queens solutions. The GUI can opt in for All or Unique / Hide / CountOnly, N=4–20; CPU remains the default.

## Requirements and run

- Windows with an NVIDIA CUDA-capable GPU and a working NVIDIA display driver.
- .NET 11 SDK.
- The ILGPU CUDA backend compiles the kernel at runtime; installing the CUDA Toolkit or `nvcc` is not required for this prototype.

Run from the repository root:

```powershell
dotnet run -c Release --project NQueen.GpuSpike -- 16 17 18 19 20
```

Pass `--unique` to compare Unique counts instead of All counts. The default split depth is 6. To test a different task granularity, pass `--depth=5` or `--depth=7` after the board sizes. `--gpu-percent=75` assigns roughly 75% of generated prefix tasks to the GPU and the rest to CPU workers, concurrently; valid values are 0–100. `--skip-cpu-baseline` skips the separate production-solver run for faster tuning sweeps, but canonical-count validation remains enabled. `--cpu-first` runs the production CPU comparison before the GPU counter, making it possible to alternate their order. `--verify-solver` instead runs the opt-in application solver path and validates its count; its timing includes CUDA initialization. Each GPU launch is batched and synchronized, but a fixed task count cannot guarantee execution below the Windows display-driver timeout.

## Approach

The host enumerates symmetry-reduced corner and side-boundary prefixes. GPU work items finish those prefixes using 32-bit column availability, per-thread stack storage, and reversible absolute diagonal masks. Surviving leaves are classified into symmetry classes; All counts are weighted by class size, whereas Unique counts add one per accepted class. Counts are checked against known values and the production CPU solver.

The counter measurement includes host prefix generation, ILGPU kernel setup, device allocations, transfers, all batched kernels, and result transfer. CUDA context and accelerator initialization happen before the measured loop and are reported separately; the first counter call includes kernel compilation. The CPU baseline uses the production `BitmaskSolver` in the selected CountOnly mode with events disabled and adaptive parallel splitting. The hybrid option divides prefix tasks by count, not estimated work; it is an exploratory static split, not a tuned dynamic scheduler.

## Larger boards: feasibility assessment

N=21 is not currently supported by the GPU counter. The GUI, solver, CUDA wrapper, counter's `MaxN`, and spike each enforce the N=20 limit. The current CPU CountOnly path uses published-count lookup from N=21 when a count is available, so comparing a real GPU calculation to this lookup would not show a speedup. Any future GPU execution above N=20 should be explicitly selected as a real calculation, not silently replace the existing lookup behavior.

For N=21 the stored reference counts are 39,333,324,973 Unique and 314,666,222,712 All. Both fit the counter's signed 64-bit result type, and the 21-column masks and absolute diagonal bits fit the current 32-bit and 64-bit representations respectively. This is a bounds assessment, not a proof of correctness. The fixed per-thread board and stack, all size guards, and the spike's reference values must be updated together for an experiment; do not extend the GUI or solver range until verified.

The user-reported Unique GUI times grew from 9.6 s at N=19 to 73.8 s at N=20. Extrapolating that single roughly 7.7x ratio gives about 9.5 minutes at N=21. This is only an order-of-magnitude planning estimate, not a measurement or prediction; GPU load, task distribution, batch duration, and initialization may change it substantially. No N=21 GPU run has been performed. N=22 and higher are even less predictable and should not be inferred from that estimate.

At N=21 each generated prefix occupies 140 bytes in the device metadata, state, full-board prefix, task map, and output buffers, excluding allocation overhead. For illustration, 2 million prefixes would need about 267 MiB of those device buffers; the actual N=21 task count and memory peak are unmeasured, and host lists and copies add significant memory. A fixed 32,768-task batch does not guarantee a safe kernel duration on a Windows display GPU; a larger board could trigger the display-driver timeout or delay cancellation.

Before enabling N=21 in the application, run an isolated prototype on both All and Unique, verify each against its reference count and smaller-board regressions, measure initialization, full elapsed time, memory, maximum batch duration and cancellation responsiveness, and check the existing All path for regressions. Use an alternate accelerator or other independent verification where feasible. Report hardware, load, failures and variance; do not describe the lookup as a CPU search benchmark. Consider batch sizing and user-visible warnings before offering long real calculations.

## Status

On ILGPU 1.5.1, one exploratory Unique comparison gave N=18 GPU 1.33 s vs CPU 3.22 s, N=19 GPU 9.55 s vs CPU 23.65 s, and N=20 GPU 73.04 s vs CPU 190.97 s. N=18/19 were CPU-first, N=20 GPU-first, and device initialization (0.16–0.18 s) was excluded from GPU times. The N=20 run overlapped a build and test discovery, so its CPU timing may be affected. Counts matched the canonical Unique values. These are isolated runs, not controlled benchmark statistics.

With ILGPU 1.5.3, the actual CUDA Unique solver returned canonical counts for N=4–20; N=20 took 73.14 s including device initialization. This was a solver run, not a GUI measurement.

Exploratory measurements on an Intel Core i7-14700K / NVIDIA RTX 4060; not a statistically controlled benchmark. At N=18, GPU-only took 1.61 s versus 3.45 s for production CPU; tested hybrid shares (25–75% GPU) took 2.12–3.34 s. At N=19, depth-5 GPU-only repeated at 9.83/9.77 s; depth 6/7 took 9.93/11.05 s. Hybrid shares at 95/90/75/50/33% GPU took 10.61/11.57/14.69/18.53/21.86 s. At N=20, GPU-only took 75.24 s versus 188.60 s for CPU; hybrid shares at 95/90/75% GPU took 83.29/89.65/111.79 s. GPU-only was fastest at every measured size/share. These are exploratory measurements, not controlled benchmark statistics. See `CHANGELOG.md` for caveats and follow-up measurements.

Two alternating-order N=20 comparisons measured GPU 72.74/72.70 s plus 0.14/0.18 s device initialization versus CPU 188.97/193.14 s; both counts matched 39,029,188,884. One N=19 comparison was affected by load (GPU 12.54 s, CPU 41.93 s); the other measured 9.84 s versus 24.14 s. These runs used the benchmark counter rather than the GUI and do not establish controlled performance statistics.

A separate hardware verification used the actual opt-in solver and CUDA backend: N=4, 8, 12, 17, 19, and 20 all matched the known counts, with N=20 taking 72.52 s including device initialization. This did not measure WPF rendering or user interaction.
