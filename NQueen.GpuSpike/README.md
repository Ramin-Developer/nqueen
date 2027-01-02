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

## CUDA telemetry validation (2026-12-23)

Two user-approved live attempts ran the fixed 32-thread diagnostic on the RTX 4060, one kernel per attempt and no warm-up. Both used newly created protected evidence directories: `Results\live-cuda-diagnostic-20261223-1223` and `Results\live-cuda-diagnostic-20261223-retry1`. In both, ILGPU preparation completed and the worker's selected CUDA UUID/LUID matched the independent adapter observation. Each native query reported 377 selected-adapter instances and 13 owner-PID instances across 3D, copy, video, overlay, security, OFA and VR engine types. One 3D sample was positive in each run: 0.7545% in the first and 2.6398% in the second; the other recorded owner samples were zero. These samples were logged in the same second as the launch, but PDH measurement intervals are explicitly unverified; they do not prove the kernel caused those readings, and no CUDA-labelled engine appeared.

The native stream retains raw PDH status, local FILETIME collection timestamp, first/second raw values and multi-count alongside formatted values, and rejects mismatched instance sets. Persisted raw details are owner-only. The FILETIME is a collection timestamp, not a proven utilization interval. Fake-API bounds, handle, and mismatch tests and the real Windows CPU rate-counter control passed before the live observation below.

### Minimum evidence for a GPU-utilization interval

A point reading or a collection timestamp is not an interval. Before interpreting a utilization value as overlapping a launch, record the counter/provider and driver/API semantics and version, raw status/value pair, its documented measurement-window start and end, and the collector's monotonic timestamps and frequency. Validate the interval calculation against a control with known boundaries; local FILETIME, timestamp proximity, or `FirstValue`/`SecondValue` alone cannot substitute for documented interval semantics. Reject invalid status, non-advancing clocks, missing values, resets, instance-set changes, and stale or discontinuous samples rather than treating them as zero.

The coverage must enumerate the selected adapter's complete engine-instance set throughout setup, dispatch, synchronization, and a post-completion window, recording additions/removals and collection gaps. Correlate owner-process identity and engine instances, retain selected-adapter-wide observations to expose competing work, and independently validate CUDA-to-adapter mapping. To claim overlap, a valid measurement interval must intersect the monotonic host launch-to-synchronization interval; to attribute the reading to this workload additionally requires validated owner/engine semantics and exclusion or accounting of competing workloads. Even that would not establish a desktop freeze or its cause without independently correlated input/present latency evidence. Missing semantics or coverage means **INCONCLUSIVE**, never “idle.” No live telemetry or GPU activity is authorized by these criteria.

### Offline review: PDH raw data does not establish the interval (2026-12-29)

The current `NativePdhSource` samples `\GPU Engine(*)\Utilization Percentage`, brackets the collect/array calls with host monotonic timestamps, and stores the raw array's `TimeStamp`, `FirstValue`, `SecondValue`, and `MultiCount`. Microsoft's [`PDH_RAW_COUNTER` documentation](https://learn.microsoft.com/en-us/windows/win32/api/pdh/ns-pdh-pdh_raw_counter) defines `TimeStamp` as local collection time and says the structure is returned without interpretation; its raw fields alone do not specify the provider's utilization window. The collector uses `PdhGetRawCounterArrayW` and does not retrieve/store the counter type. The separate [`PdhGetRawCounterValue` API](https://learn.microsoft.com/en-us/windows/win32/api/pdh/nf-pdh-pdhgetrawcountervalue) can return a counter type, but that alone would not document the GPU Engine provider's measurement-window semantics. Therefore the retained PDH samples cannot be converted into a trustworthy utilization interval or establish kernel overlap. This is a limitation of the evidence, not a finding that the GPU was idle or busy.

For a future separately reviewed experiment, prefer kernel execution boundaries from an application-aware CUDA trace over inferring them from PDH deltas. NVIDIA's [Nsight Systems analysis guide](https://docs.nvidia.com/nsight-systems/AnalysisGuide/index.html) documents per-kernel start/duration and API/queue/kernel phases; its [user guide](https://docs.nvidia.com/nsight-systems/UserGuide/) describes projecting NVTX CPU ranges onto associated GPU activity. Pair such target-work timestamps with a bounded Windows GPU/presentation ETW trace only if desktop responsiveness is the question, and validate event loss and cross-timeline clock correlation. Nsight is not proof of complete system-wide competing-work coverage, and ETW queue packets are not themselves kernel execution. No profiler or GPU was queried for this review; no run is authorized.

### GPU investigation handoff (2026-12-29)

The cause of the reported GPU blockage remains unknown. Separate performance from desktop responsiveness: four earlier Nsight Compute replay captures of selected N=19 batches reported approximately 10.5 active threads per 32-thread warp; uneven task lengths and branching are leads, not proven causes of that observation or a desktop freeze. Replay changes execution and the captures do not represent every batch; see **Integrated tail-stack profile** below. In a separate supervised N=19 run, the canonical count was returned and the user reported no desktop lag or freezing; that observation is subjective and does not rule out an intermittent issue. Existing PDH and ETW evidence cannot establish kernel overlap or the cause of a freeze.

For the next session, review a narrowly scoped, single-run CUDA timeline plan to distinguish kernel execution from host/API and queue delays. If the question is desktop freezing, separately plan desktop/presentation correlation, controls, trace loss and clock validation; a CUDA timeline alone cannot prove responsiveness, competing-work coverage or causation. Account for profiler overhead and keep system-wide traces local. A bounded local availability check found no `nsys.exe` on PATH or in the inspected standard NVIDIA folders; this is not proof it is absent elsewhere. WPR and Nsight Compute were found, but no GPU was queried. Keep the existing locks and request fresh explicit approval after reviewing any live scope; do not retry or escalate automatically.

### User responsiveness observations (2027-01-02)

The user reported unprofiled GPU / All / CountOnly / Hide GUI runs with no observed responsiveness issues. The reported counts match the canonical All counts:

| N | Start time (local, user reported) | Solutions | Elapsed | Memory usage (user reported) |
|---|---|---:|---:|---:|
| 19 | 16:55 | 4,968,057,848 | 5.6 (unit not specified) | 710 MB |
| 21 | 17:14 | 314,666,222,712 | 358.5 s | 8,300 MB |
| 20 | 17:26 | 39,029,188,884 | 42.2 s | 1,150 MB |

For N=21 and N=20, Edge open and Visual Studio closed were requested, but the user's results did not explicitly confirm those conditions. The N=20 start time was corrected by the user. Memory measurement type and sampling method were not specified. These are subjective observations, not instrumented desktop latency measurements, controlled comparisons, or proof that the intermittent blockage is fixed; its cause remains unknown.

### Trace-finalization preparation (2027-01-02)

The locked streaming coordinator can optionally call a bounded named-session stop after validating completion hold and retained owner identity, then recheck the owner before the existing Job termination. The stop helper reserves time for cleanup, rejects short budgets and stop errors, and returns bounded output for the supervisor journal. Its deadlines and cleanup are best effort, not a hard guarantee that the worker is terminated within its hold. Synthetic tests exercise ordering, invalid holds, stop failures and owner changes; a Windows inert-worker test verifies Job cleanup when a stop helper times out.

A CPU-only interactive Nsight session stopped with a deferred report while an inert Job-owned worker was held, then finalized the matching collection after observed worker cleanup. Nsight's session had already ended by shutdown; a named-session listing confirmed its absence. A separately Job-scoped `nsys start` caused the new session to disappear when that Job closed; retaining a longer-lived outer Job allowed the CPU lifecycle to finish. These checks do not establish CUDA trace completeness, GPU cleanup or desktop responsiveness. Nsight may query GPU metadata even when no CUDA workload runs.

The supervisor can optionally verify the worker belongs to its exact retained Job before resuming, explicitly terminate that Job, and query until its active-process count reaches zero within a bounded cleanup interval. Failure raises `CleanupIncomplete`, preserving any primary failure as its cause; existing callers retain their previous behavior. CPU tests cover actual nested Jobs, a held descendant, identity mismatch, failed termination or query, and a count that never reaches zero. The accounting check covers processes associated with that Job; it does not prove that a profiler session, escaped or externally created processes, or native GPU work are gone.

A new opt-in observer can also borrow the exact Job handle alongside the worker handle and deadline, enabling a trusted callback to check a separately retained descendant process against that Job. It requires verified cleanup and is mutually exclusive with the existing observer. CPU tests check a descendant and an unrelated process. The callback must honor its deadline and must not close either borrowed handle; the supervisor cannot forcibly interrupt it. This building block is not wired to a profiler or CUDA worker and does not prove process identity, session ownership or native GPU cleanup.

A non-authorizing binding building block generates a fresh session name, writes a create-new reservation, supervises an owner with retained-Job verification, and permits reconciliation only after successful cleanup and a matching owner acknowledgement. It rejects stale reservations, bad acknowledgements and cleanup errors in CPU-only tests. The acknowledgement is an assertion by the supplied trusted command, not independent proof that Nsight created or stopped that session; the caller must supply a new protected directory and trusted fixed command.

A fixed CPU-only lifecycle now uses that binding with real Nsight start, launch, deferred stop, finalization and SQLite export. In one completed protected test, the held worker PID was 50976; its stop and finalization referenced the same named session and deferred collection, Job cleanup was observed, the report contained two worker-PID thread records, and the final session list was empty. These thread records are not a CUDA kernel trace or a guarantee against PID reuse. The process-level and setup checks are best effort; an empty session list is only a snapshot, not exclusive ownership. Nsight may record GPU identity metadata even in this CPU-only test. The report and logs remain local under `Results\nsight-bound-cpu-20270102-1626`.

The CUDA live-launch design is **not ready**: the CPU lifecycle does not establish exclusive session ownership against concurrent profiler users, is not wired to a CUDA worker, and cannot guarantee cleanup of external or escaped processes. NVIDIA's [Nsight Systems user guide](https://docs.nvidia.com/nsight-systems/UserGuide/) explicitly permits multiple concurrent sessions; the installed CLI's named stop accepts a session name or ID. An empty listing is a point-in-time observation, and a lock honored only by this tooling cannot prevent an independent profiler from starting or altering a session. The listing under the invocation's `NSYS_TMPDIR` is not independently verified as covering every other profiler's environment. Failed or unproved teardown blocks automatic reconciliation; a live session might remain and require investigation. Resolve and independently review actual CUDA launch constraints and session ownership before the single control. No additional CUDA control ran, the permanent locks are unchanged, and the reported GPU blockage's cause remains unknown. Protected CPU and earlier GPU evidence remains local and must not be uploaded.

A possible alternative for future review is non-interactive `nsys profile` with a target-controlled capture range: the installed CLI documents that capture-range end can stop collection while the target continues, and that CUDA trace buffers are flushed when collection ends. This could avoid issuing an external named-session stop, but has not been integrated or tested here. It does not itself prevent concurrent profiling, prove a flush completed, preserve the held worker until report completion, or establish Job and native GPU cleanup. Any design still needs bounded failure handling, independent review and a CPU-only lifecycle test before considering a live control.

### Nsight Systems fixed-kernel control (2027-01-02)

Nsight Systems 2026.6.1 was installed from NVIDIA's signed installer. One explicitly approved, supervised RTX 4060 control used the existing fixed 32-thread kernel, no warm-up and no retry. A preliminary profiler invocation rejected its output argument before the worker started; correcting that syntax led to the one actual attempt. The protected supervisor recorded one release, the 32 expected readback values (`7, 10, ... 100`), identity checks, completion hold and job cleanup; the worker PID was absent afterward. Source locks were restored before the run, the normal Release worker was rebuilt locked (zero warnings/errors), and four executable-lock tests passed afterward. The temporary unlocked worker and launcher were removed.

Nsight's process-tree CUDA trace captured one `Kernel_Write` with grid 1 and block 32, duration 1,408 ns, correlated by ID 57 with a successful `cuLaunchKernel` from the supervised worker. It also captured host-to-device and device-to-host copies. This positive correlation shows that this suspended, job-owned child could be traced in this attempt; it is not an N-19 solver measurement or a performance comparison. Nsight reported zero lost events in its capture summary **but also warned that CUDA tracing did not finish cleanly and data may be incomplete**, consistent with forced worker termination being a possible cause, not a proven explanation. The absence of further records does not establish completeness. The run did not measure desktop responsiveness, competing work, PDH utilization intervals or the blockage's cause; supervisor-observed job cleanup does not prove native GPU cleanup. No additional GPU run is authorized by this result.

The local protected evidence, including the report and its SQLite export, is retained at `Results\nsight-single-control-20270102` (run `9f4c0c64-13bf-4d0f-8166-f9657ac6bd78`); it must not be uploaded. Next, review a method for ending collection or flushing before worker termination without weakening ownership, deadline or cleanup guarantees, then separately review any future solver or desktop-correlation experiment. Profiling overhead and trace-clock correlation remain unvalidated.

Both earlier launches synchronized and returned all 32 expected values (`7, 10, ... 100`). The first diagnostic failed inconclusive when the shared 15-second deadline expired before the required post-completion sample and acknowledgement. The worker recorded `System.OperationCanceledException` and cleanup completion was not evidenced. After the user requested one retry following Windows updates, process/protocol budgets were raised to 45/40 seconds; the second attempt completed the post-completion sample, acknowledgement, worker hold and supervisor-observed job cleanup in about 9 seconds. Since both the update window and timeout budgets changed, their separate effects cannot be isolated; the first run's logs directly identify deadline expiration. Locks were restored and the Release diagnostic rebuilt locked after both attempts. Both outcomes remained `INCONCLUSIVE` and `NOT_AUTHORIZED` because sample intervals, causal attribution, general counter coverage and idleness were unverified.

A third separately user-authorized run used the same fixed one-kernel diagnostic, with no warm-up or retry. It returned all 32 expected values and completed acknowledgement and supervisor-observed job cleanup. Nine counter samples each contained 416 selected-adapter instances and 13 owner-PID instances; all formatted/raw statuses were 0. One 3D sample was positive at 0.156894%. Its raw `FirstValue`/`SecondValue`/`MultiCount` were `425548` / `134425010947604545` / `1`, with local FILETIME `134425046947604545`. Interpreted as local wall time, that timestamp was about 5 ms before the corresponding collector log time in eight of nine samples; one was about 88 ms earlier. The positive sample was logged about 0.5 s after synchronization completed, so neither the timestamp nor raw values establish the utilization interval or overlap with the kernel. Result remains `INCONCLUSIVE` and `NOT_AUTHORIZED`; no solver workload ran. Both permanent locks were restored immediately and the Release executable rebuilt locked. Retain all three protected, local-only evidence directories; any further live attempt requires fresh approval.

### Supervised production-solver run (one attempt, 2026-12-23)

One user-approved protected run used the production `BitmaskSolver` for N=19 / All / Hide / CountOnly. It returned the canonical `4,968,057,848` in 11.83 seconds including initialization; its 1,158,842 GPU tasks ran in 36 synchronized batches of 32,768 over a 5.545-second host dispatch window. Selected CUDA and independent adapter identities matched before accelerator setup, after the production warm-up launch/synchronization, and after the batch window. Evidence is retained at `Results\supervised-solver-n19-20261223-132327` (run `e4df3a0f-7ea6-4cca-b9cc-de931951b160`); the supervisor recorded job cleanup.

All 18 counter samples had valid formatted/raw statuses, 416 selected-adapter instances and 13 owner-PID instances. Ten 3D formatted collection samples (57.38–100%) had collector timestamps within the host dispatch window; another 44.19% sample was timestamped after it. This confirms positive owner-counter readings during the host-side run, but PDH utilization intervals remain unverified, so these timestamps do not prove GPU-measurement overlap with dispatched work or causal attribution. The raw FILETIME is a local collection timestamp, not an interval. Outcome remains `INCONCLUSIVE` and `NOT_AUTHORIZED`.

The worker and Python coordinator are again unconditionally locked. No retry occurred. After the run, the Release executable was rebuilt with locks restored (0 warnings/errors); focused protocol, lock, GPU-counter and solver-routing tests passed. The one-thread warm-up/setup occurred before baseline collection; no further warm-up or live run is planned without a separately reviewed scope.

### Supervised desktop-observation run (one attempt, 2026-12-23)

One separately approved N=19 All/Hide/CountOnly run returned `4,968,057,848` in 12.666 seconds including initialization, using 1,158,842 GPU tasks in 36 batches and a 5.576-second host dispatch window (14:44:50.290–14:44:55.866 local time). The completion frame matched the persisted outcome; collection acknowledgement, completion hold, owner binding and supervisor-observed job cleanup followed. The worker PID was absent at a later check. The initial collection span was 0.534 seconds and the final cumulative span was 10.827 seconds across 18 samples: this run exercised the fixed over-10-second validation live. The user reported no desktop lag or freezing. This subjective observation does not establish a latency bound or rule out future stalls; no objective desktop measurement or system-wide trace was collected. The run does not establish PDH measurement intervals, causal GPU attribution, watchdog safety or native GPU cleanup; its outcome remains `INCONCLUSIVE` and `NOT_AUTHORIZED`. No retry occurred. Evidence remains local at `Results\desktop-responsive-n19-20261223-1444` (run `de8cdf43-cfd8-4f64-972d-db5170636eda`). Locks were restored, the Release executable rebuilt locked with no warnings/errors, and 34 focused Python lock/coordinator tests passed. Further live work requires separately reviewed scope and approval.

### Post-fix supervised solver check (one attempt, 2026-12-23)

One separately approved N=19 All/Hide/CountOnly run returned `4,968,057,848` in 12.398 seconds including initialization, using 1,158,842 GPU tasks in 36 batches and a 5.591-second host dispatch window. The supervisor received a completion matching the persisted outcome, sent collection acknowledgement, received the completion hold and recorded job cleanup. The initial collection span was 0.551 seconds and the cumulative final span was 9.744 seconds over 19 samples. Because the final span was below the former 10-second limit, this live check did **not** exercise the interval change beyond that limit; at that point the over-10-second case had only synthetic coverage. The production warm-up occurred before baseline. This observation does not establish PDH measurement intervals, causal GPU attribution, watchdog safety or native GPU cleanup; its outcome remains `INCONCLUSIVE` and `NOT_AUTHORIZED`. No retry occurred. Evidence is local at `Results\solver-interval-check-20261223-1436` (run `92ed3329-bf01-485a-82fc-be9a408041db`). Locks were restored, the Release executable rebuilt locked with no warnings/errors, and 34 focused lock/coordinator Python tests passed. Further live work requires a separately reviewed scope and approval.

### Supervised solver with GPU/desktop ETW trace (one attempt, 2026-12-23)

A separately approved N=19 All/Hide/CountOnly attempt used WPR `GPU.Light` and `DesktopComposition.Light` in file mode. The worker returned the canonical `4,968,057,848` in 13.56 seconds, with 1,158,842 GPU tasks in 36 batches and a 5.564-second host dispatch window. The supervisor received and validated the completion frame, but its final collection snapshot covered 11.46 seconds and exceeded the existing 10-second maximum. It rejected the collection before acknowledgement; the worker recorded an end-of-stream error. The supervisor journal does not contain its success-path job-cleanup confirmation; the worker PID was absent at a later check. No retry occurred.

Offline `xperf -a tracestats -timespan actual` reported zero lost buffers and events for the analyzed ETL, which it identifies as relogged; this is not an independent loss measurement of the original recording. The ETL also contains 1,244 lost-event records attributed to another logger and 2,250 unresolved-provider events, so this is not proof of complete coverage. During the host dispatch window, 36 DxgKrnl queue-start events belonged to the recorded worker PID, and DWM/DirectComposition events occurred in the same window. The numerical match to the batch count does not link events to batches or CUDA kernels; desktop event presence does not establish responsiveness or causation. PDH utilization intervals and the strict attribution gate remain unverified. Evidence, including the approximately 259 MiB system-wide ETL, is retained locally under `Results\solver-etw-20261223-1347` (run `8556c164-42a2-4a16-8987-30bf27783921`); it can contain unrelated process and system activity and must not be uploaded. Locks were restored, the Release executable rebuilt locked with no warnings or errors, and 4 executable-lock and 19 coordinator tests passed. Future live work requires separately reviewed scope and approval.

The subsequent offline fix separates the initial 0.5–10-second baseline from the cumulative final snapshot. Python and C# retain identity, freshness and advancing-sample checks and bound the final span by the existing coordination timeout: 40 seconds for the fixed CUDA worker and 110 seconds for the solver. Synthetic tests include an 11-second cross-language pipe/job exchange and session-boundary rejections; no GPU query or workload is used by these tests. The change cannot repair the earlier failed handshake or establish PDH utilization intervals, native GPU cleanup, responsiveness or authorization for another run.

#### Offline queue and desktop-event follow-up

A read-only examination joined the worker's 36 consecutive DxgKrnl queue starts to stops by hardware queue, submit sequence and packet pointer. The hardware queue linked through its context and device to the NVIDIA adapter LUID recorded by the worker. Stops were attributed to PID 0, not the worker. The 36 packet lifetimes ranged from 7.292 to 260.477 ms (lower median 171.434 ms); 31 of 35 subsequent starts preceded the prior stop, by at most 0.064 ms. Matched stop fields reported neither preemption nor timeout, which does not exclude other preemption or timeouts. Queue-packet lifetime is not a measured CUDA kernel duration, and the 36-packet/batch count match is not a batch-to-packet mapping.

The longest packet, at trace-relative 12,436.289–12,696.765 ms, overlapped a 77.444 ms gap between two DxgKrnl `PresentMultiPlaneOverlay` events attributed to DWM on display source 1; both boundary events reported `ReturnStatus=0`. For consecutive events wholly within each window, the lower-median / lower-index 95th-percentile / maximum interarrival times were 16.681 / 32.241 / 200.501 ms before dispatch (3,000–8,000 ms), 16.680 / 50.240 / 77.444 ms during dispatch (8,578.326–14,142.550 ms), and 16.684 / 33.238 / 66.912 ms after dispatch (14,500–18,000 ms). These uncontrolled windows include other activity; event gaps are not displayed-frame stalls or input latency, and the larger pre-dispatch maximum cautions against attributing gaps to the solver.

For reproduction, select DxgKrnl `QueuePacket/Start` events for the worker within the dispatch window and match `QueuePacket/Stop` across all PIDs by `hContext`, `SubmitSequence` and `pQueuePacket`, requiring a unique later stop. Follow `HwQueue/Start`, `Context/Start`, `Device/Start` and `DpiReportAdapter` to associate the queue with its adapter. For present-event gaps select DxgKrnl `PresentMultiPlaneOverlay` events attributed to DWM with `VidPnSourceId=1`; the three windows contained 258, 231 and 184 events respectively. Sort the consecutive gaps in each window and use index `floor((n - 1) * p)` for percentiles `p=0.5` and `p=0.95`, without interpolation. Do not publish decoded system-wide process data.

In this example, a DWM thread was scheduled approximately 0.003 ms after its recorded ready event during the present-event gap; that observation does not explain the preceding wait or the whole gap. The worker's UTC and Stopwatch dispatch durations agreed within approximately 0.003 ms, but independent cross-clock synchronization and an error bound were not established. The trace's previously noted loss and unresolved-provider limitations still apply. The original supervisor result remains inconclusive, and these observations do not prove GPU contention, CUDA kernel attribution, desktop responsiveness or safety. No new trace or GPU work was run.

A read-only CPU-child control on 2026-12-22 at 23:49 local returned 403 selected-adapter counter instances in each of three samples, with no returned-path churn and no instances for the owned CPU child. No GPU workload was launched. This is not a test of CUDA visibility, dynamic discovery or GPU idleness; the collector's fixed-path expansion and sample intervals remain unverified. Command: `python NQueen.GpuSpike\adapter-telemetry\collect_cpu.py`.

A subsequent metadata-only `python NQueen.GpuSpike\adapter-telemetry\probe_cuda_identity.py` check returned matching CUDA and NVIDIA/DXGI UUID and LUID with node mask 1. It initialized the CUDA driver but launched no kernel. This does not bind the ILGPU selection, validate GPU engine attribution, establish idleness or authorize a workload.

A Windows job wrapper now runs the existing collector with its own inert CPU child: `python -B NQueen.GpuSpike\one-launch-control\supervise_collector_cpu_job.py`. It checks the fixed collector's exit and revalidates the reported sample structure, with a 30-second requested deadline and 64 KiB output cap. On 2026-12-23 at 01:41 local, three samples each returned 416 selected-adapter instances, no returned-path churn and no owned CPU-child instances. The wrapper relies on the collector's own handle and liveness checks; it does not independently bind that child or observe the locked CUDA executable. Process setup and cleanup are not hard-bounded. This control does not validate CUDA visibility, dynamic discovery or idleness, and authorizes no GPU work. Synthetic wrapper tests run in CI without a live counter query.

A separate CPU-only control, `python -B NQueen.GpuSpike\one-launch-control\owned_telemetry_cpu.py`, uses a supervisor-owned inert process and checks its retained handle, PID, creation time and liveness before and after the read-only collector. The collector runs in its own supervised job. Local Windows integration and synthetic failure tests passed; run `python -B NQueen.GpuSpike\one-launch-control\test_owned_telemetry_cpu.py` on a machine with the required counters. CI runs only the synthetic checks. The observation callback and native process creation and cleanup are not hard-bounded, and no CUDA visibility, competing-work attribution or idleness is established.

A separate fixed wrapper, `python -B NQueen.GpuSpike\one-launch-control\owned_locked_diagnostic_telemetry.py`, observes the actual locked diagnostic after it rejects execution. Its opt-in environment flag holds the rejected process for at most 15 seconds and signals readiness; the wrapper checks its retained handle, image path, PID, creation time and liveness around the read-only collector, then terminates its job. A local read-only collection succeeded without GPU work; the executable and cleanup are also tested with a mocked collector in CI. Build the Release diagnostic first and run `python -B NQueen.GpuSpike\one-launch-control\test_owned_locked_diagnostic_telemetry.py` for these tests. The event and image path do not establish binary or dependency provenance. Missing owner counters are no observation, not zero; this does not establish CUDA activity, device binding, attribution, idleness or authorization. The lock remains unconditional, and native calls, callbacks and cleanup are not hard-bounded.

The integrated **locked observational control**, `python -B NQueen.GpuSpike\one-launch-control\integrated_locked_control.py`, connects a real read-only NVIDIA/DXGI adapter provider, that locked-process wrapper, counter validation and create-new evidence at the fixed repository path `Results\integrated-locked-control.json`. It accepts no arguments. It reserves evidence before launching any child, records UTC/monotonic phase boundaries, brackets telemetry with adapter metadata, and compares UUID/LUID/PCI/physical-filter identities with the collector. The metadata script accepts no arguments, requires exactly one NVIDIA device and an unambiguous DXGI match, and uses the fixed system-directory `nvidia-smi.exe` with a fixed metadata query; missing tools, ambiguity, invalid output, timeouts and identity changes fail explicitly without retry. PowerShell 7 is resolved locally; executable and dependency provenance remain unsealed. The 40-second overall check and individual supervised-child limits are best effort, not hard deadlines. Existing evidence blocks all observation: retain it before another attempt. Each evidence snapshot is flushed with `fsync`; a crash or failed rewrite can leave an incomplete/torn file, never success or authorization. Failures retain available earlier observations and the failed phase/error; simultaneous evidence failure is surfaced, not swallowed. A complete record means only the **locked observation** completed, never CUDA visibility or authorization. The unconditional executable, private-path and backend locks are unchanged; this coordinator has no CUDA launch path.

CPU-only integration tests: `python -B -m unittest discover -s NQueen.GpuSpike\one-launch-control -p test_integrated_locked_control.py -v`. Metadata/counter subprocess responses are synthetic; the Windows end-to-end test runs the real locked executable under the existing job supervisor, checks readiness/retained-handle identity and verifies termination, then validates persisted evidence. These tests do not run the live metadata/counter query or initialize CUDA. Remaining blockers are same-process selected-CUDA binding, binary provenance, verified dynamic counter discovery/rate baselines, CUDA coverage, competing-work attribution, bounded native execution/cleanup and separately reviewed explicit risk acceptance. This integrated observational evidence cannot replace the locked host's launch/readback evidence or unlock a pilot.

The separate C# `one-launch-control\DiagnosticCoordination.cs` now supplies the **worker–collector protocol**, connected directly to `OneLaunchOrchestrator` and required by the unreachable `CudaOneLaunchHost.RunCore` path. Both peers communicate over a bounded duplex stream (CPU tests use actual local named pipes): `identity-ready` → `baseline-ready` → `prepared` → `release-once` → `completed` → `collection-complete`. Messages bind a nonempty run ID, directional sequence number, worker PID/creation identity and adapter/selected-device identities. Unexpected/replayed/out-of-order frames, duplicate fields, oversized payloads, identity changes, invalid/stale baselines, cancellation, timeout, disconnection, evidence errors and cleanup failures stop the protocol without retry. A baseline requires at least two valid samples over a positive bounded interval; it is a claim by the supplied collector implementation, **not validation of native GPU coverage**. Final collection must extend that baseline. Backend disposal must finish before worker completion, and collector disposal must finish before acknowledgement. Each worker/session accepts only one release.

Worker and collector create-new JSONL journals flush each record to disk before sends and at safe host phase boundaries, sharing the run ID with the existing outcome snapshot. Incomplete/torn records remain inconclusive. To preserve unconditional synchronization after a returned launch, no fallible protocol/journal operation or cancellation check is inserted between launch return and synchronization; those two intermediate phase events remain in the final host snapshot, not the live journal. Protocol waits have cancellation/deadlines, and failures close the peer stream and attempt collector cancellation/disposal. Blocking native calls, synchronous portions of collector callbacks, filesystem flush and cleanup remain best effort; timed-out callback tasks may still be running. No hard GPU interruption or process-tree cleanup guarantee is added.

CPU fake tests exercise both endpoints over actual named pipes, the existing host/evidence runner, single release, ordering, timeout, wrong identity/run, premature release, oversized frames, cancellation during a fake launch (synchronization still occurs), bad readback, both cleanup failures and unavailable evidence. Run `dotnet test NQueen.UnitTests\NQueen.UnitTests.csproj -c Release --filter "FullyQualifiedName~DiagnosticCoordinationTests|FullyQualifiedName~OneLaunchOrchestratorTests|FullyQualifiedName~CudaOneLaunchHostTests"`. All three CUDA locks remain unconditional; the executable's new pipe attachment reaches only lock rejection, not this live coordination sequence. There is no enable switch. **This is not a runnable live CUDA control.**

`one-launch-control\native_streaming_collector.py` now implements persistent native PDH collection using the fixed English GPU Engine wildcard. It primes one query, samples every 0.5 seconds on one thread, caps native allocation/item/name sizes and sample/evidence counts, and preserves owner statuses/values and host UTC/monotonic query boundaries. Two consecutive valid snapshots of the same owned instances are required before baseline-ready. Missing owner/adapter records, invalid values/statuses, owner churn, query errors or lost ownership stop without release/retry; absence is never zero. Collection continues through worker execution and requires a sample whose query starts after completion receipt, then closes the query before acknowledgement. Only the owner's instance names are persisted; unrelated selected-adapter instances contribute a count only. This is a conservative continuity gate, **not verified PDH rate measurement boundaries, dynamic discovery or CUDA coverage**. Native calls cannot be interrupted; failure to stop within the one-second cleanup join is explicit and may leave a daemon query thread until its native call returns.

`one-launch-control\owned_pipe_bootstrap.py` connects that streaming implementation to the existing C# wire protocol and Windows job supervisor. It launches only the fixed Release `NQueen.CpuDiagnostic.exe`, with no arguments, and opts into `CpuProtocolBootstrap.cs` using a child configuration containing a fresh run/pipe ID and evidence directory. That CPU-only branch uses synthetic adapter/selected-device identities and an arithmetic backend in the **existing `OneLaunchOrchestrator`**, not a CUDA or ILGPU accelerator. The Python parent retains the job-owned process handle, checks `GetNamedPipeClientProcessId` against it plus PID/creation-time/liveness before messaging, throughout sampling, immediately before release and at completion/acknowledgement. The child checks the pipe server PID against its retained supervisor process. The local first-instance nonblocking byte pipe rejects remote clients; an unexpected peer fails closed without reconnecting. Default Windows pipe ACLs, executable/dependency provenance and inherited environment configuration are not sealed. `run_cpu(existing_evidence_directory, source_factory)` requires an explicit source factory; tests inject synthetic samples through the real streaming implementation, and do not call the native PDH DLL. It is not a live-control entry point. Before creating any pipe or child, the parent reserves and disk-flushes the supervisor journal plus run-bound `worker.jsonl` and `outcome.json` markers; existing child evidence or reservation-flush failure blocks startup without overwriting it. The child exclusively claims only matching run/destination markers. Phase/sample/message evidence is disk-flushed and the existing outcome is correlated by run ID; supervisor evidence records job termination only after the actual job runner returns. The CPU worker journals hold-send intent, hold entry and hold failures; simultaneous hold/evidence failures retain both errors. A separate CPU hold message lets the parent observe the still-live worker before terminating its job. A worker outcome alone is not supervision/cleanup success.

Build the CPU executable with `dotnet build NQueen.CpuDiagnostic\NQueen.CpuDiagnostic.csproj -c Release`, then run `python -B NQueen.GpuSpike\one-launch-control\test_native_streaming_collector.py` and `python -B NQueen.GpuSpike\one-launch-control\test_owned_pipe_bootstrap.py`. Tests use fake PDH APIs (including ABI buffers, allocation/pointer caps, reallocation, setup/read/close errors), synthetic streaming data and actual CPU processes/pipes/jobs. On Windows, the native-reader test also overrides its counter path only in a test subclass to read two real `Processor(*)\% Processor Time` arrays after priming, checks a valid finite `_Total` and closes the query. This validates only that CPU-counter control, not GPU wildcard discovery, GPU rate intervals, device attribution or CUDA coverage; native PDH calls are not hard-bounded. Other tests cover peer rejection, retained-owner changes, missing/invalid/churning samples, stalls/timeouts, durable-evidence failure and no-release/no-retry behavior. No native GPU-counter query, CUDA initialization or GPU launch is performed by these tests.

`one-launch-control\owned_cuda_bootstrap.py` separately connects the fixed Release CUDA diagnostic to the job supervisor and local pipe, but only to observe rejection at the unchanged unconditional host lock. It reserves run-bound evidence before startup, verifies the retained process identity and pipe peer, requires the specific lock-rejection frame and untouched outcome reservation, and records job cleanup. Protocol configuration is passed in an explicit Unicode child environment without mutating the supervisor's environment. Other inherited values are copied and remain unsanitized and unsealed. The worker verifies its pipe server against the configured live supervisor; it does not prove OS parentage. Build `NQueen.CudaDiagnostic\NQueen.CudaDiagnostic.csproj` in Release and run `python -B NQueen.GpuSpike\one-launch-control\test_owned_cuda_bootstrap.py`. The actual process/pipe/job test performs no adapter or native counter query, CUDA initialization or kernel launch. The adapter provider is wired behind the lock and tested only with harmless scripts; its real metadata query and cleanup remain unverified. Default pipe ACLs, executable/dependency provenance, inherited environment and hard deadlines remain unresolved.

The module also wires an **independently and unconditionally locked** streaming coordinator to the same fixed CUDA worker and job supervisor. It compares the worker identity with the retained owner and independently supplied adapter observations before collecting a baseline and before release, validates final readback and continuing samples, and requires a correlated live-worker completion hold before job termination. `python -B NQueen.GpuSpike\one-launch-control\test_cuda_streaming_coordination.py` replaces the streaming lock only in isolated fake-pipe tests with synthetic adapters and counters. A separate real locked-worker test temporarily replaces that lock but retains all CUDA locks; it verifies rejection, process termination and no adapter or native PDH query. Neither test runs actual CUDA or validates the live collector sequence, completion hold or GPU cleanup. No release or GPU work is authorized.

A separate Windows no-GPU integration test builds `one-launch-control\CudaProtocolTestWorker\CudaProtocolTestWorker.csproj` in Release and runs `python -B NQueen.GpuSpike\one-launch-control\test_cuda_streaming_end_to_end.py`. It exercises the actual Python coordinator and C# bootstrap over a named pipe and supervised job, using a synthetic backend, adapter and counters. It checks completion hold, correlated evidence, process termination and identity mismatch before release. The streaming lock is patched only inside the test process; production locks are unchanged. This does not validate native counters, CUDA execution or GPU cleanup.

**Offline inventory:** after building the Release CUDA diagnostic, `python -B NQueen.GpuSpike\one-launch-control\cuda_provenance.py capture <new-inventory-file>` records SHA-256 and sizes for selected Python/adapter scripts, the protected-directory helper and top-level Release `.exe`, `.dll` and `.json` files. `compare <inventory-file>` detects changes to that selected set against the saved record. Inventories made before the helper was added will not match; retain them as historical evidence and capture a new inventory if needed. Capture creates a new file exclusively and flushes it; it does not overwrite existing evidence. Run `python -B NQueen.GpuSpike\one-launch-control\test_cuda_provenance.py` for synthetic-file tests. This is separate from the supervisor, starts no process and performs no GPU query. It does **not** authenticate the record or binaries, include external .NET/Python runtimes, system DLLs, PowerShell, environment or nested dependencies, control evidence ACLs, provide an atomic snapshot, or prevent changes between comparison and execution. Both outcomes remain `INCONCLUSIVE` and `NOT_AUTHORIZED`; a match is not launch approval.

**Evidence directory preflight:** on Windows, `pwsh -NoProfile -File NQueen.GpuSpike\one-launch-control\New-DiagnosticEvidenceDirectory.ps1 -Path <absolute-new-directory>` creates a new directory beneath an existing parent with a protected, inheritable full-control ACL for the current user and SYSTEM, then checks the owner and ACL. It refuses to modify an existing directory. `owned_cuda_bootstrap.run_protected(absolute_new_directory)` runs this helper under the existing job supervisor with a 30-second best-effort deadline and output cap, checks its reported directory identity, and only then invokes the locked-rejection worker. `run_protected_streaming(absolute_new_directory)` uses the same preflight before streaming startup, but its unconditional streaming lock rejects before even creating a directory; the CUDA locks also remain unchanged. Tests substitute only the streaming lock to exercise preflight and locked-worker rejection, not live CUDA. Failures prevent the worker and pipe from starting; a failed or timed-out preflight may leave a directory behind, which must not be used as evidence. The existing `run(existing_directory)` and `run_streaming(existing_directory)` remain available without this preflight; it is **not universally enforced**. `python -B NQueen.GpuSpike\one-launch-control\test_evidence_directory.py` tests the integrated paths and inherited file permissions without GPU queries. PowerShell is resolved by name and its environment is inherited; the helper and result are not authenticated. This does not protect against privileged users, other processes under the same account, parent delete/rename permissions, reparse-point/path races, remote filesystem behavior or later ACL changes, and does not define retention or backup policy. Choose a trusted local parent and separately review access and retention before any live attempt; no result authorizes GPU work.

**Provenance and cleanup review:** the supervisor names a fixed Release executable but does not seal or check its binary, runtime, dependencies or inherited environment. The adapter script comes from the working tree and PowerShell is resolved by name; the selected-device CUDA imports use the system-directory search restriction. The supervisor assigns the suspended worker to a kill-on-close Windows job, checks liveness before job termination and waits for process exit; these are not guarantees of prompt native or GPU cleanup. On failure, the worker's adapter observer attempts to kill its subprocess and reports an unconfirmed exit alongside the original error. The wait checks only that process, not all descendants, and termination is still best effort. Evidence paths and pipe ACLs are not sealed. These gaps require a separate preflight and review before any live attempt.

**Diagnostic validation:** after both live attempts and the timeout adjustment, both locks were restored, the locked Release diagnostic rebuilt, and **34/34** protected-directory, locked-worker and synthetic streaming tests passed. Earlier, 18 Python native-reader and synthetic coordination tests passed, including the real CPU-counter control; 19 inventory and protected-directory tests passed and an actual Release snapshot included the helper. These are not a full-suite total or updated coverage measurement.

**Remaining live blockers:** the first attempt timed out, while the second completed the native streaming protocol and job cleanup using the 45-second worker and 40-second protocol limits. One successful completion does not validate hard deadlines or GPU cleanup. The native provider is not a C# `IDiagnosticCollector` adapter; it speaks the bounded wire protocol through the Python supervisor. The native provider is not a C# `IDiagnosticCollector` adapter; it speaks the bounded wire protocol through the Python supervisor. One-time same-process selected-device/adapter matching and owner-instance discovery were observed, but measurement intervals, repeatability, kernel/sample overlap, reliable attribution and provenance remain unverified. Startup validates adapter/selected-device identity, completes backend preparation, then re-reads both the actual selected identity and adapter and verifies them against the pre-setup identities before sending `identity-ready`, requesting a baseline or consuming a release. Refresh read errors, cancellation between reads, or either changed identity stop before readiness/baseline/release/launch while still disposing the backend. Outcome evidence retains the available `selectedPrepared` and `adapterPrepared` observations, including mismatches; these are distinct from final post-readback identities. Preparation may itself cause GPU activity through context/accelerator creation, compilation or transfers; a pre-dispatch baseline is not a pre-initialization baseline and release does not gate all possible GPU activity. Preparation failure/cancellation stops before the baseline request; initial identity mismatch stops before preparation. Missing owner counters after setup still fail inconclusive without release, retry or fabricated zero utilization. Pipe checks are discrete, not hard atomic authorization with dispatch. Process creation, native PDH calls, filesystem flush and cleanup remain best effort, and a timeout cannot guarantee GPU interruption. Explicit live review/approval remains required; no outcome authorizes GPU work.

**Interpretation and criteria for any further live test:** neither live run above establishes the required positive correlation because the PDH measurement interval is unknown. The earlier aggregate probe discards per-process identity and captures only two samples, so it cannot demonstrate which engine records an owned CUDA workload. Microsoft says [Task Manager's WDDM scheduler data covers CUDA](https://devblogs.microsoft.com/directx/gpus-in-the-task-manager/), but that is not proof of the behavior of our specific counter query or engine label. [PDH formatted values may require two samples](https://learn.microsoft.com/en-us/windows/win32/perfctrs/collecting-performance-data); a short-lived instance may therefore be missed or lack a valid baseline. Microsoft documents [wildcard counter arrays](https://learn.microsoft.com/en-us/windows/win32/api/pdh/nf-pdh-pdhgetformattedcounterarraya), but dynamic instance discovery and timing must be tested rather than assumed. NVIDIA describes [device utilization as an aggregate over a product-dependent sample interval](https://docs.nvidia.com/deploy/nvml-api/620/api/structnvmlUtilization__t.html); a positive value is not proof of which process caused it.

1. **Before any further GPU test**, retain the full successful handshake and cleanup evidence and investigate how to validate the counter's actual measurement interval. The current collector records UTC and monotonic query-call boundaries, per-instance status/value, selected adapter and owner PID bound through a retained process handle and creation time. The live sample interval is still unverified; do not infer overlap from these host-side query brackets. Test start/exit, churn, invalid data and timeout behavior synthetically; do not persist unrelated process names or IDs, and never convert missing values to zero.
2. **Only after a separate reviewed plan and explicit current user approval**, consider one small, finite, independently identified CUDA control on the selected RTX 4060. Fix the exact binary, workload, expected output and a maximum number of launches beforehand; do not unlock the pair-domain pilot or repeat/escalate automatically. Confirm current user risk acceptance and save work. Capture process identity, device mapping, run and kernel/dispatch boundaries, results and any errors alongside collector samples. Record a pre-work baseline after setup and post-work observations; distinguish the headless process's initialization and transfers from actual dispatch. A GUI process's rendering can confound a 3D-engine reading. If the run is too short to overlap two usable samples, report **inconclusive** rather than increasing load without a new review. A wall-clock stop or cancellation cannot guarantee interruption of compilation, synchronization or an in-flight launch, prevent a display-driver timeout, or bound desktop responsiveness.
3. **Positive observation criterion:** verified correct control output and actual CUDA dispatch on the intended device, plus a valid positive engine sample for the handle-bound process and matching adapter whose measurement interval demonstrably overlaps that dispatch. Report this as a correlation and include the observed engine label and interval, not a universal mapping or proof that the kernel itself caused the reading: transfers or other same-process activity may overlap. Missing identity, invalid/late samples, device mismatch, unverified dispatch or no positive sample means **inconclusive**, not proof that CUDA is invisible or the GPU is idle. Stop on any error, unexpected device, lost observation, user cancellation or anomalous behavior; preserve failure evidence without silent retry.
4. A single positive test validates only that observed workload and interval. It does **not** establish continuous coverage, identify all competing processes, prove idleness, validate arbitrary CUDA workloads, or satisfy the existing strict attribution gate. Those require separate coverage, loss, freshness and race analysis; any weaker gate requires an explicit risk-policy decision. Both pilot locks remain unchanged.

At the time this design was written, no CUDA control or telemetry trace had been run. The later single live control and its inconclusive outcome are recorded above; no solver workload or pair-domain pilot was run.

### Proposed one-launch diagnostic (2026-12-22; not implemented or authorized)

The unconnected host snapshot also records separate readback-validation and final-identity-validation start and completion boundaries. CPU-only fake-backend tests cover success and validation failures. A started boundary without completion does not identify the cause; completed checks do not prove overall success, safe cleanup or GPU execution. The snapshot remains inconclusive and cannot authorize a launch.

A single-use runner reserves a create-new evidence file before constructing its backend, then records phase boundaries and either returned values or the exception type. The private CUDA prototype now references this runner behind its unconditional lock; the executable cannot reach it, and the lock is tested to prevent evidence-file creation and adapter observation. It retains the observed readback length and up to 32 values even when validation fails; longer arrays are truncated. Available before/after device identity observations are recorded separately, including mismatches; missing observations remain null. It propagates the original failure; if recording also fails it reports both errors. The runner has only been tested with fake backends. Error messages and process identity are not recorded; a crash, hang or failed write can leave an empty or partial file. This is not a supervisor, an authorization, a complete evidence record, or proof of GPU execution. File access control, path provenance, crash recovery and retention are unverified.

The Windows process-supervision prototype, `one-launch-control\cpu_process_supervisor.py`, starts a supplied command suspended, assigns it to a kill-on-close job before resuming, caps combined stdout/stderr and attempts deadline-based cleanup. The separate `supervise_cpu_job.py` connects it to the fixed CPU diagnostic with no arguments, a 20-second deadline and a 16 KiB combined-output cap; it verifies exit, stderr and the exact CPU-only result without retry. After building the Release CPU diagnostic, run `python -B NQueen.GpuSpike\one-launch-control\supervise_cpu_job.py`; tests are `python -B NQueen.GpuSpike\one-launch-control\test_supervise_cpu_job.py` and `python -B NQueen.GpuSpike\one-launch-control\test_cpu_process_supervisor.py`. CPU-only tests cover the real CPU worker and inert subprocesses, including output overflow, timeouts and descendant cleanup. The underlying primitive is generic: arbitrary caller-supplied commands could launch GPU work, and it neither verifies worker behavior nor authorizes a launch. The fixed wrapper does not seal the dotnet executable or worker dependencies. Process creation and cleanup can still stall; job containment, descendant termination and deadlines are not hard guarantees. Provenance, live identity, telemetry, retention and actual CUDA behavior are not established.

The user requested preparation of a bounded test under a weaker observational policy. Independent review identified that deliberately creating GPU activity would depart from the natural-churn stop condition above. This proposal does **not** change that condition or either pair-domain pilot lock. The rationale for considering a separate test is to investigate one owned CUDA execution, not to infer competing-work absence from a snapshot. Explicit current acceptance of that departure and the display-reset, interruption and unsaved-data-loss risks is required after implementation and review, before any CUDA control is run.

- **Fixed scope:** a separate, headless ILGPU executable would select and verify the single intended RTX 4060, copy 32 host-initialized `0xDEADBEEF` sentinel values into a device buffer, compile a kernel, then issue at most one application kernel launch: one 32-thread group writes `3 * lane + 7` at each lane's index. After synchronization, verify every value against that formula (7 through 100); the sentinel cannot be a valid output. No warm-up launch, retry, automatic escalation, pilot unlock, system-wide ETW trace, driver or watchdog change. The warm-up is excluded to keep the application launch count at one. Context setup, allocation, transfers, compilation and driver-generated operations are distinct from the one application launch and may themselves affect the GPU.
- **Identity and ownership:** before launch, independently bind the CUDA device's UUID and LUID to fresh NVIDIA/DXGI observations and verify that the actual ILGPU-selected device is the same; refuse ambiguous selection or changed identity. The previous metadata-only match does not bind a later ILGPU selection, nor does the CUDA node mask prove the GPU Engine physical index. The supervisor must hold the owned process handle and creation time, verify liveness and use create-new evidence paths. Record only owned-process identity and necessary device/diagnostic data; do not persist unrelated process names, PIDs or command lines. Review retention and user access before a run.
- **Observations and outcomes:** record setup, launch attempt, synchronization and readback host timestamps separately, plus errors and the actual output. Host brackets are not exact device execution intervals. Existing PDH discovery and rate baselines are unvalidated, so any samples are exploratory: a missing, invalid or late sample is **inconclusive**, not proof of invisibility or zero utilization. A positive sample is not kernel correlation unless its actual measurement interval, verified device mapping and independent dispatch timing are established; transfers or other same-process work may overlap. Even a verified correlation would not establish continuous coverage, identify all competitors, prove idleness or satisfy the pilot gate.
- **Stop rules:** unexpected device, owner exit or reuse, failed identity check, CUDA or telemetry error, output mismatch, cancellation, timeout or anomaly stops the control and prevents retry or escalation. A supervisor deadline can bound its own wait but cannot guarantee process creation, termination, CUDA compilation, synchronization or an in-flight kernel completes on time, nor prevent a Windows display-driver reset. Save work beforehand. Preserve minimal failure evidence; do not terminate unrelated processes.
- **CPU-only process control:** the separate `NQueen.CpuDiagnostic` executable runs `CpuOneLaunchHost.cs` and `OneLaunchKernel.cs` only on ILGPU's CPU accelerator. It accepts no arguments and returns a fixed CPU-only, inconclusive, not-authorized result with 32 verified values. Build with `dotnet build NQueen.CpuDiagnostic\NQueen.CpuDiagnostic.csproj -c Release`, then run `python NQueen.GpuSpike\one-launch-control\supervise_cpu.py`; run its tests with `python NQueen.GpuSpike\one-launch-control\test_supervise_cpu.py`. The supervisor takes no arguments, starts the fixed Release worker once, validates its exit, stderr and exact JSON output, and uses a 20-second subprocess timeout without retry. Tests exercise the actual CPU worker and simulated worker errors. A test substitutes an inert Python child and a five-second timeout, confirms the child started, and checks its process handle after timeout and no retry; it does not time out the actual worker or test descendants. Each worker host is single-use; separate processes are not globally limited.
- **Locked CUDA host prototype:** `one-launch-control\CudaOneLaunchHost.cs` has an unconnected real backend; its entry point, private path and backend constructor unconditionally reject execution before CUDA setup. A shared single-use orchestrator is exercised only with a fake backend: tests cover ordering, identity mismatch, cancellation at operation boundaries, failures, readback mismatch, disposal and reuse. It records in-memory UTC and monotonic host call boundaries for preparation, launch, synchronization and readback, with the timestamp frequency; a failed call has a start without completion. Readback completion does not mean validation succeeded. A separate unconnected writer saves a supplied host's phase snapshot to a create-new JSON file and requests a disk flush; fake-backend tests cover success, partial phases, existing files and missing directories. The snapshot is always inconclusive and not authorizing; it excludes errors, output, identity and ownership, and is not emitted by the locked host. A failed write can leave a partial file; access control, path provenance, crash recovery and retention are unverified. These host records do not measure GPU execution. Cancellation cannot interrupt either launch or synchronization, and synchronization is still attempted when cancellation arrives during launch. Run `dotnet test NQueen.UnitTests\NQueen.UnitTests.csproj -c Release --filter "FullyQualifiedName~OneLaunchOrchestratorTests|FullyQualifiedName~CudaOneLaunchHostTests"`. Real cleanup and ILGPU/CUDA behavior are not tested. The separate `NQueen.CudaDiagnostic` executable calls the locked host, rejects arguments and exits without launching CUDA; its lock is tested directly and under the Windows job prototype. Build it with `dotnet build NQueen.CudaDiagnostic\NQueen.CudaDiagnostic.csproj -c Release` and run `python -B NQueen.CudaDiagnostic\test_cuda_diagnostic.py`. The fixed read-only adapter provider is now connected to the integrated locked observational control above, but is deliberately not connected to this locked CUDA backend. The sketch has no process-wide launch limit, complete evidence persistence, telemetry, provenance or CUDA supervision and must not be enabled. Independent review identified these gaps and unbounded CUDA operations; further implementation and review are required. No CUDA code was run to validate it.
- **Still required:** the CPU supervisor is **not** the proposed CUDA supervisor: `dotnet` and binary/dependency provenance are not sealed; it uses pipes with unbounded output and does not provide a Windows job, process-tree ownership, crash cleanup, telemetry, identity checks or evidence persistence. Process creation and termination are not hard-bounded; the timeout does not guarantee GPU interruption or prevent a display reset. The selected-device reader and identity comparison remain unconnected to this CPU worker. A separate pure-Python synthetic state model checks ordering, supplied identity fields, sentinel and output values, cancellation and timeout transitions; run its tests with `python NQueen.GpuSpike\one-launch-control\test_one_launch_control.py`. These controls do not establish CUDA compilation, real identity binding, dispatch, device safety or telemetry coverage. Before a live test, complete and CPU-test the remaining CUDA control and fail-stop paths; independently review its code, binary/dependency provenance and cleanup behavior. Specify exact commands, hashes, expected output and observation/retention procedure, obtain fresh risk acceptance for this specific test, and confirm the user's work is saved. The existing collector cannot yet establish GPU dynamic discovery, measurement intervals or competing-work coverage. A test cannot turn those gaps into a passing pilot gate.

## Owned CUDA timing source assessment (2026-12-22; documentation only)

NVIDIA's [CUPTI Activity API](https://docs.nvidia.com/cupti/13.5.0/main/main.html#cupti-activity-api) documents asynchronous CUDA API and GPU activity records. An [API record](https://docs.nvidia.com/cupti/13.5.0/api/structCUpti__ActivityAPI.html) includes a process ID and correlation ID; a [kernel record](https://docs.nvidia.com/cupti/13.5.0/api/structCUpti__ActivityKernel10.html) includes start/end timestamps, device and context identifiers, and a matching correlation ID. API tracing must be enabled to generate correlation IDs. Missing timestamps, dropped or incomplete records, unidentified device mapping, and cross-clock uncertainty must make a proposed correlation inconclusive. NVIDIA notes that activity records may arrive out of order or be delayed and that buffer management is needed to avoid loss. These are documented capabilities, not verified support for the installed driver, ILGPU, or this application's workload.

This could help establish **an owned control's** dispatch timing; it does not validate the PDH instance discovery or interval, detect every competing process, prove idleness, or satisfy the existing pilot gate. A future design must bind process lifetime and device identity, establish clock relationships before comparing sources, check trace loss and completeness, and independently validate the counter collector. The initial check did not load or install CUPTI: `CUDA_PATH` was unset and neither `nsys` nor `nvcc` was found on PATH; those checks did not prove that components were absent elsewhere. [GPUView documentation](https://learn.microsoft.com/en-us/windows-hardware/drivers/display/using-gpuview) describes system-wide ETW traces that can include CPU, GPU and driver events and require administrative collection; their privacy, loss and attribution properties require separate review. No trace or workload was run. Both pilot locks remain unchanged; any future live control requires a separately reviewed plan and explicit current approval.

A subsequent read-only file inventory found 12 `cupti64_*.dll` files under the installed Nsight Compute 2026.4.1 `host\target-windows-x64` directory. Windows reported valid NVIDIA signatures for `cupti64_129.dll` and `cupti64_135.dll`, with file versions 2025.2.1.0 and 2026.4.0.0 respectively. These are file metadata, not proof of API version, supported standalone redistribution, driver compatibility, or compatibility with ILGPU and the application. No DLL was loaded and no GPU context was created. Before any tracing integration, review NVIDIA's version/driver compatibility and distribution terms, choose a supported source, and validate initialization, device identity, timestamps and loss handling separately; do not infer pilot readiness from the files' presence.

A later read-only `nvidia-smi` query reported driver 610.88. NVIDIA's [CUPTI compatibility guidance](https://docs.nvidia.com/cupti/13.5.0/main/main.html#cupti-compatibility-and-requirements) points to the [CUDA release notes](https://docs.nvidia.com/cuda/cuda-toolkit-release-notes/index.html#cuda-driver), which associate CUDA 13.5 with R620 and CUDA 13.3 with R610. The notes also allow existing CUDA 13.x applications on R580 or later under minor-version compatibility, while CUDA 13.5 new features require R620 or later. These statements do not establish which features of the bundled DLLs work with 610.88, their API versions, or ILGPU compatibility. Do not update drivers solely on this evidence. CUPTI initialization, distribution terms and a supported configuration remain unverified; no CUPTI function, trace or GPU workload ran.

## CUDA-to-DXGI identity control (2026-12-22)

With user approval, `python NQueen.GpuSpike\adapter-telemetry\probe_cuda_identity.py` initialized the CUDA driver and queried its single device's UUID, LUID and node mask using [CUDA device-management APIs](https://docs.nvidia.com/cuda/archive/12.9.1/cuda-driver-api/group__CUDA__DEVICE.html). The CUDA UUID matched the single NVIDIA device reported by `nvidia-smi`, and its LUID matched the uniquely name/vendor/device-matched DXGI adapter on this host; the node mask was 1. Adapter identity agreed before and after the query. No CUDA context, kernel launch or GPU trace was requested. The probe now rejects malformed or nil UUIDs, malformed or zero LUIDs, invalid node masks and invalid physical-index filter types; CPU-only synthetic tests exercise those checks, byte ordering, mismatches and ambiguous device counts, but do not simulate driver behavior. This validation change has not been rerun against the driver. The diagnostic rejects multiple NVIDIA or CUDA devices and should not be used as an authorization gate.

This observation connects the queried CUDA device to the DXGI adapter at that time, not necessarily the device selected by ILGPU in a separate run. The GPU Engine physical index remains an unverified filter: the node mask alone is not proof of its meaning. No CUDA activity, counter interval or competing-process coverage was measured; neither idleness nor pilot safety follows. Both pilot locks and the requirement for a separately reviewed plan and explicit approval for a live CUDA control remain unchanged.

### Offline ILGPU identity-binding investigation (2026-12-22)

The project references ILGPU 1.5.3. In the corresponding published [CudaDevice source](https://github.com/m4rs-mt/ILGPU/blob/v1.5.3/Src/ILGPU/Runtime/Cuda/CudaDevice.cs), enumeration passes each successful `GetDevice` result into a `CudaDevice`; the [CUDA API wrapper](https://github.com/m4rs-mt/ILGPU/blob/v1.5.3/Src/ILGPU/Runtime/Cuda/CudaAPI.cs) calls `cuDeviceGet`. The [CudaAccelerator source](https://github.com/m4rs-mt/ILGPU/blob/v1.5.3/Src/ILGPU/Runtime/Cuda/CudaAccelerator.cs) uses that device's `DeviceId` to create the CUDA context and exposes it through `Device.DeviceId`. This suggests a future control could query UUID and LUID from the selected CUDA device handle in the same process, before creating the accelerator, and compare them with fresh NVIDIA/DXGI evidence. Compare the accelerator's device handle again before launch; fail on a mismatch, error or ambiguous identity. Accelerator creation itself creates a CUDA context and is not a metadata-only operation.

ILGPU's enumeration skips failed `GetDevice` calls and catches enumeration exceptions, so an apparently single registered device does not prove complete enumeration. The [CUDA environment documentation](https://docs.nvidia.com/cuda/cuda-programming-guide/05-appendices/environment-variables.html#device-enumeration-and-properties) says visibility and enumeration order can change; do not identify a device by ordinal or assume separate processes share the same enumeration. Source inspection did not load ILGPU, initialize CUDA, create a context, or validate the selected device, GPU activity or competing-work coverage.

An unconnected `one-launch-control\SelectedCudaIdentity.cs` provides a possible same-process reader for a selected `CudaDevice`: it checks the CUDA device count and handle, then obtains UUID, LUID and node mask with checked API statuses. It relies on CUDA already being initialized and does not create an accelerator. The count covers only CUDA-visible devices, not necessarily every physical GPU. The separate `AdapterIdentityComparison.cs` parses the existing adapter-probe JSON shape and compares supplied before/after adapter and selected-device values. Fake-API and synthetic tests check conversion, mismatches and invalid fields: `dotnet test NQueen.UnitTests\NQueen.UnitTests.csproj --filter "FullyQualifiedName~SelectedCudaIdentityTests|FullyQualifiedName~AdapterIdentityComparisonTests"`.

Neither component collects or verifies the freshness, order, provenance or continuity of actual observations; equal snapshots cannot exclude an intervening change. The native bindings, actual ILGPU device path and independent adapter matching have **not** been run or independently reviewed. There is no CLI, collection or launch integration, and these components are not a safety or authorization gate. They cannot establish GPU Engine physical-index mapping, competing-work coverage or device idleness. Verify native interop, actual package and dependencies, observation ownership and freshness, identity continuity and independent matching before use. Both pilot locks and the live-control approval requirements remain unchanged.

## CPU-only selected-process diagnostic (2026-12-21)

A separate diagnostic launches only a sleeping Python child, holds its process handle, checks creation time and liveness, and queries GPU Engine counters without dispatching GPU work. It selects the single unambiguous NVIDIA/DXGI match and filters physical index 0. Only the child's complete counter identities, status and values can appear in its JSON output; identities of other processes are used transiently to count instance churn and are not written. Run from the repository root with `python NQueen.GpuSpike\adapter-telemetry\collect_cpu.py`; run its synthetic checks with `python NQueen.GpuSpike\adapter-telemetry\test_collect_cpu.py`. The PowerShell file is an internal backend; use the Python wrapper, not arbitrary PIDs.

Synthetic controls cover child exit, query timeout, identity mismatches, bad values, timing errors and instance churn. The diagnostic rejects owner-instance additions or removals exceeding the corresponding selected-adapter totals; this consistency check covers returned paths only and does not establish discovery completeness. The diagnostic rejects samples whose UTC offset from query start differs by more than one second from the monotonic arrival offset; this conservative tolerance does not prove sample freshness or detect every clock change. Two read-only observations each returned 416 matching adapter instances in each of three samples, with no returned-path additions or removals and no sleeping-child instance. The first did not filter physical indices; the second filtered physical index 0. These unchanged returned paths do **not** show that no underlying churn occurred: `Get-Counter` can miss new instances, as the CPU-only control below demonstrates. Missing child instances mean no observation, not zero utilization. No CUDA context or GPU workload was launched.

This is not yet the complete collector required by the design: query UTC/monotonic boundaries and sample timestamps/arrival ticks do not establish the actual per-instance measurement intervals, and the 0 physical index is a filter, not an independently proven CUDA device mapping. The diagnostic reports changes only among returned paths; it cannot reliably discover a newly appearing instance or validate its baseline. Process startup, subprocess cleanup and counter APIs are not hard real-time bounded. Stop here until dynamic discovery and measurement-interval semantics can be independently validated; do not use this diagnostic to assess idleness or authorize work. The strict gate and both pilot locks remain unchanged; a future CUDA test still requires a separately reviewed plan and explicit current approval.

## CPU-only wildcard discovery control (2026-12-21)

[PowerShell 7.7.1 source](https://github.com/PowerShell/PowerShell/blob/v7.7.1/src/Microsoft.PowerShell.Commands.Diagnostics/GetCounterCommand.cs) expands wildcard paths, adds those paths to the query, and only then enters its sampling loop. A controlled five-sample `\Process(*)\ID Process` query started a sleeping CPU child after the first sample; an independent fresh query saw the child, while the existing query did not see it in either subsequent live-child sample. The child was stopped after sample three; no unrelated process identity was written. Reproduce with `pwsh -NoProfile -File NQueen.GpuSpike\adapter-telemetry\ProbeProcessChurn.ps1`. The first attempt failed before starting the child because Python resolved to multiple paths; selecting the first application fixed the probe.

This establishes the observed behavior for this CPU counter and supports the source-level limitation for this `Get-Counter` implementation; it is not a GPU-provider test or proof of CUDA coverage. `Get-Counter` can miss instances created after wildcard expansion, and returned-path churn counts cannot establish completeness. A future alternative must explicitly validate dynamic enumeration and two-sample baselines, preserve process privacy, and remain locked pending separate safety review. No GPU work or settings changes were performed.

## CPU-only PDH wildcard-array control (2026-12-21)

A separate Windows control adds the wildcard `\Process(*)\ID Process` directly through `PdhAddEnglishCounterW` and reads the array using `PdhGetRawCounterArrayW` rather than expanding it into fixed paths. In three CPU-only executions, an owned sleeping child created after the initial collection appeared in the next raw array and was absent after termination. The original observation contained 317, 319 and 317 total entries; other process IDs and instance names were not written. The helper limits buffer size and retries, checks PDH and per-item statuses, closes the query, and reports only aggregate counts and whether the owned child was found. Missing, invalid or ambiguous observations are not a successful control. Reproduce with `python NQueen.GpuSpike\adapter-telemetry\test_pdh_process_array.py`; this integration test performs two separate controls and requires Windows, PowerShell 7 and Python.

Microsoft documents [raw wildcard arrays](https://learn.microsoft.com/en-us/windows/win32/api/pdh/nf-pdh-pdhgetrawcounterarrayw), [adding English counters](https://learn.microsoft.com/en-us/windows/win32/api/pdh/nf-pdh-pdhaddenglishcounterw), and [instance-name reuse risks for the Process counterset](https://learn.microsoft.com/en-us/windows/win32/perfctrs/collecting-performance-data). This control demonstrates only an observed CPU raw-count behavior, not complete discovery, identity continuity, rate calculation, GPU Engine provider behavior, measurement intervals or CUDA attribution. The 317/319/317 counts include unrelated natural changes and do not by themselves prove the child's appearance. No GPU context or workload ran. A GPU collector and the locked pilot remain separate and unvalidated.

## CPU rate baseline and post-wake check (2026-12-21)

After an accidental sleep or hibernation, a fresh read-only DXGI/NVIDIA match and two GPU Engine samples again showed 416 matching instances per sample, with no invalid statuses. This is a point-in-time telemetry check, not a hardware-health diagnosis, proof that sleep caused an earlier issue, or proof of CUDA coverage. No reboot, settings change or GPU workload was needed for this check.

A separate fixed `\Processor(_Total)\% Processor Time` query captured host UTC/monotonic call brackets, raw values and local raw timestamps on three collections approximately 1.1 seconds apart. In the first execution the initial formatting returned `PDH_INVALID_DATA` (`0xC0000BC6`), while the next two returned valid values. A second execution passed the same control and verified ordered raw timestamps, host brackets and finite formatted CPU values. Run `python NQueen.GpuSpike\adapter-telemetry\test_pdh_cpu_rate.py` on Windows with PowerShell 7 and Python; it expects these observed statuses and fails explicitly if the provider behaves differently.

A post-reboot CPU-only follow-up (2026-12-22) used [PdhCollectQueryDataWithTime](https://learn.microsoft.com/en-us/windows/win32/api/pdh/nf-pdh-pdhcollectquerydatawithtime), whose documented timestamp concerns the **first counter**, not each wildcard instance. The control passed and reported positive, increasing query timestamps. In a separate three-sample observation, interpreting those FILETIME values as UTC put them approximately one hour ahead of host UTC, matching the machine's then-current local offset. Subtracting that offset placed the query timestamps 0.30–0.68 ms before the host's pre-call UTC reading; raw timestamps were 0.16–0.76 ms before the query timestamps when both were interpreted in the same representation. This is a single fixed CPU counter observation, not a general timezone rule, guaranteed bound, or evidence that the counters were sampled inside the host call bracket. The test checks ordering, not assumed conversion or bracket overlap.

Microsoft notes that [many rate counters require two samples](https://learn.microsoft.com/en-us/windows/win32/perfctrs/collecting-performance-data) and that [PDH raw-counter timestamps are local time](https://learn.microsoft.com/en-us/windows/win32/api/pdh/ns-pdh-pdh_raw_counter), not UTC. Host call brackets are not proven per-instance measurement intervals; timezone changes, daylight-saving transitions, sleep/resume and clock adjustments require separate handling. A fixed CPU counter is not a GPU wildcard, and this experiment does not validate GPU late-instance baselines, device mapping, GPU timing, idleness or CUDA attribution. Both pilot locks remain unchanged.

## CPU late-instance rate control (2026-12-21)

A separate Windows control creates a `\Process V2(*)\% Processor Time` PDH query before starting an owned sleeping CPU child, then inspects its formatted wildcard-array entries and checks the child is still alive. In the first execution its first returned entry had `PDH_CSTATUS_INVALID_DATA` (`0xC0000BBA`), its second was valid, and it was absent after exit. A second execution passed the control without assuming a particular first status. The helper uses the observed `:PID` Process V2 naming convention to select the child, fails on duplicates, bounds buffer allocation and does not output other process names or IDs. Reproduce with `python NQueen.GpuSpike\adapter-telemetry\test_pdh_late_cpu_rate.py` on Windows with PowerShell 7 and Python.

The first-seen entry must not be assumed to have a valid baseline even if its status is successful. This CPU-only observation does not establish GPU provider behavior, process identity continuity across all races, GPU measurement intervals, CUDA attribution or completeness; no GPU context or workload ran. Retain the strict locks and the separate GPU safety review and approval requirement.

## Fresh selected-adapter path observations (2026-12-21)

Eight separate read-only `Get-Counter` queries each freshly expanded GPU Engine paths. The selected NVIDIA/DXGI adapter and physical-index-0 filter were unchanged before and after the observation; each query returned the same 416 matching paths, with no invalid statuses and no additions or removals between returned sets. Each set's full identities were held only in memory to compare snapshots; only aggregate counts were output. Reproduce with `pwsh -NoProfile -File NQueen.GpuSpike\adapter-telemetry\ProbeFreshGpuPaths.ps1`. The adapter-identity helper is shared with the CPU-child diagnostic.

No natural returned-path changes were observed, so this cannot validate dynamic discovery of the GPU provider or the native PDH array. Instances could appear and disappear between snapshots, and unchanged snapshots do not establish continuous coverage, idleness or CUDA attribution. No GPU workload was launched to create churn. Stop this validation path here; the pilot remains locked and any CUDA control needs a separate reviewed plan and explicit current approval.

## Selected-adapter telemetry probe (2026-12-21)

A read-only Windows DXGI enumeration identified the RTX 4060 by name and PCI vendor/device `10DE:2882`; this matched the single NVIDIA device reported by `nvidia-smi` and the Windows device identity. Its DXGI adapter LUID matched the LUID text observed in GPU Engine performance-counter instances. Intel UHD 770 and Microsoft Basic Render had different LUIDs. LUIDs are local identifiers and must be rediscovered, not treated as durable UUIDs. The name/vendor/device match is unambiguous on this machine, not a general unique-device mapping or a CUDA/ILGPU-to-UUID proof. DXGI documents the [adapter LUID and PCI fields](https://learn.microsoft.com/en-us/windows/win32/api/dxgi/ns-dxgi-dxgi_adapter_desc1) and [adapter enumeration](https://learn.microsoft.com/en-us/windows/win32/api/dxgi/nf-dxgi-idxgifactory1-enumadapters1); this experiment relies on the observed performance-counter instance naming, not a documented guarantee of its format.

In two one-second-apart samples the matching adapter had 416 counter instances in each, all reporting status zero. Observed engine labels were `3d`, `copy`, `legacyoverlay`, `ofa_0`, `security`, `videodecode`, `videoencode` and `vr`; no Compute/CUDA-labelled engine appeared. Three instances had positive readings in each sample. These were instantaneous observations, not proof of competing compute or its absence. Microsoft explains that [Task Manager gets GPU data from the WDDM scheduler, including for CUDA](https://devblogs.microsoft.com/directx/gpus-in-the-task-manager/), but that general statement does not validate these exact counters or identify which reported engine a CUDA workload uses.

Reproduce the read-only diagnostic in PowerShell 7 from the repository root with `& .\NQueen.GpuSpike\adapter-telemetry\Probe.ps1`. It enumerates DXGI adapters, queries NVIDIA identity and summarizes two GPU Engine samples without recording process names or IDs; it rejects multiple NVIDIA devices or ambiguous DXGI matches. It does not initialize CUDA or dispatch work. The initial PowerShell 5.1 attempt failed to compile the diagnostic; the PowerShell 7 probe succeeded twice. No GPU workload was launched. Actual selected-device CUDA coverage, freshness, loss handling, competing-process attribution and the mapping to the pilot accelerator remain unverified. The strict gate and both pilot locks are unchanged; no idle, safety or performance claim follows.

## Pilot bounded health experiment (2026-12-21)

In a separate locked controller copy, the real health callback runs in a Python worker assigned to a Windows job before the worker receives its request. Its wait uses the remaining total/silence budget; on timeout the job is terminated, including normally inherited subprocesses. Stage preflight uses a separate 30-second worker timeout. Failure to create or assign the job fails closed. The preserved original health evaluator still rejects unverified device attribution, and the original sealed controller and C# GPU entry are unchanged.

Ten CPU-only tests passed against an independently patched copy: successful and failed synthetic health, malformed and invalid results, invalid budgets, stalled warm-up and batch checks with no later authorization, a 65-authorization synthetic protocol, worker timeout, worker serialization with a synthetic health module, GPU lock, and termination of a synthetic owned descendant. Seven prior deadline tests also passed. No live telemetry, CUDA context or GPU workload was exercised. The original controller and `synthetic_child.py` required to reproduce this experiment remain in ignored local artifacts; the tracked patch and helper/test files are under `pilot-bounded-health`.

To reproduce, copy the original `pair-domain-synthetic-integrity-20261221\controller.py` and `synthetic_child.py` to a new ignored directory, then copy the four `pilot-bounded-health` Python files there. In PowerShell 7, with `$d` set to that repository-relative directory, apply the two committed patch blobs directly:

```powershell
git show HEAD:NQueen.GpuSpike/pilot-deadline/controller.patch | git apply --directory="$d"
git show HEAD:NQueen.GpuSpike/pilot-bounded-health/controller.patch | git apply --directory="$d"
python "$d\test_bounded_health.py"
```

Using the Git blobs avoids Windows checkout line-ending conversion corrupting patch context. The tests use synthetic workers only. Do not overwrite sealed evidence. The controller baseline and its original SHA-256 are listed in the following section.

These timeouts are not hard real-time guarantees: process creation, job setup, termination/cleanup and pipes can block, and scheduling can intervene. Only the exact `real_health` path receives the worker budget; arbitrary injected callbacks remain synchronous. Job-assignment failure, nested-job policies, abnormal termination and actual telemetry subprocess coverage require further live review, as do executable trust and re-sealing of the new files. The modified copy is not authorized for GPU use. Fresh risk acceptance, strict attribution, actual device identity, I/O, cancellation and watchdog safety remain unresolved; none of these tests demonstrate GPU idleness or speedup.

## Pilot authorization deadline correction (2026-12-21)

A CPU-only review found that a slow health callback could finish after the controller's total or silence deadline and still send the child a launch authorization. An isolated copy now checks monotonic deadlines before processing queued events and immediately before sending a reply, and advances protocol state only after the send returns. The original sealed experiment was not changed. The tracked `pilot-deadline/controller.patch` applies to a fresh copy of `BenchmarkDotNet.Artifacts\pair-domain-synthetic-integrity-20261221\controller.py` (SHA-256 `f7fdcfea1c7920f9564d62b6251352a5729ce4b931350a2c3643d440d82de28f`); the modified local copy and test evidence are in ignored `BenchmarkDotNet.Artifacts\pair-domain-deadline-20261221`.

Seven CPU-only deadline tests passed: the complete 65-authorization synthetic protocol, total expiry during warm-up and batch health checks, silence expiry, health failure, send failure and the controller lock. Against the original controller, the three expiry tests failed because authorization had already been sent; the send-failure test used a new callback interface absent from the original. The corrected copy also passed 49 existing synthetic protocol checks, the owned-child liveness check and the owned-child competition check. The persisted patch was independently applied to a fresh copy and passed the seven deadline tests. Run them with `$env:PILOT_CONTROLLER_DIR='<fresh patched directory>'; python NQueen.GpuSpike\pilot-deadline\test_deadlines.py`; that directory must also contain the original CPU-only `synthetic_child.py`.

This is not a hard real-time deadline: a synchronous health callback or pipe operation can block, and scheduling can intervene between a check and a write. The original GPU controller and C# entry remain locked; the patched copy is not sealed for a GPU run. A new review and manifests, real device identity and input/output validation, fresh user risk acceptance and resolution of the strict attribution prerequisite are still required. The existing live health function assumes user idleness rather than obtaining a current report; timestamps are not checked for freshness. No GPU context or workload was launched, and no production code changed.

## N=10 identity and readback preparation (2026-12-23)

The additional `pilot-n10/identity-evidence.patch` uses the existing `SelectedCudaIdentityReader` on the selected ILGPU CUDA device, checks the expected UUID plus nonzero LUID/node mask, and persists the selected identity and four raw device readbacks (`device-metadata.bin`, `device-states.bin`, `device-boards.bin`, `device-map.bin`) using create-new files. A follow-up `pilot-n10/adapter-identity.patch` calls the existing PowerShell NVIDIA/DXGI observer before CUDA context setup, after accelerator setup, before the first launch, and after the final synchronized readback. At each boundary it compares fresh UUID/LUID observations with CUDA's selected identity and rejects any change; adapter snapshots include UTC and monotonic collection timestamps and are create-new. These timestamps are recorded after the helper returns; they do not bound the underlying metadata reads or define a GPU-utilization interval. The helper and its files are linked into the isolated pilot output. Its executable resolution, PowerShell environment and files are not sealed, so this is not trusted provenance or authorization. Observation process timeouts are best-effort, not hard real-time guarantees.

`python -B NQueen.GpuSpike\pilot-n10\verify_readback.py <stage-directory> --variant baseline` (or `candidate`) independently compares the interleaved `inputs.bin` to the separate little-endian arrays and verifies input indices, prefix masks, map equality and window permutations. It rejects missing, truncated or inconsistent evidence. It does not validate result counts, candidate score order, symmetry metadata, provenance, device identity, kernel writes or GPU execution; matching fabricated files also pass. CI exercises six CPU-only tests. A seventh optional local test, enabled by `PILOT_SYNTHETIC_STAGES` pointing to the retained `synthetic-stages` directory, checks four prior CPU-synthetic stages; those arrays are reconstructed from synthetic input, not actual GPU readbacks. All seven passed locally. This verifier is not a launch gate and does not authorize GPU work.

CPU-only tests check matching and mismatched CUDA/adapter UUID and LUID, changed adapter observations, invalid identities, create-new snapshot behavior and readback mismatches. The isolated pilot still remains locked; no GPU query, context or workload ran, and the independent NVIDIA/DXGI helper has not been executed as part of this work. Its outputs remain observations from unsealed local tools, not signed provenance. The adapter snapshots check identity only at the listed boundaries, not continuously during kernel execution or atomically with dispatch. New helpers and linked dependencies need a reviewed manifest and provenance; the strict telemetry attribution gate and both launch locks remain unchanged. No pilot is authorized by these patches.

To reproduce, apply `program.patch`, then `identity-evidence.patch`, then `adapter-identity.patch` before building the isolated copy. Run `dotnet run --project NQueen.GpuSpike\pilot-n10\offline-tests\OfflineTests.csproj -c Release` for CPU-only checks; its ILGPU reference comes from the same retained baseline used by the pilot. The independent helper uses the copied `ObserveAdapter.ps1`, `GetAdapterIdentity.ps1` and `ReadOnlyDxgiAdapters.cs.txt` files beside the pilot output.

## N=10-only locked pilot preparation (2026-12-23)

`pilot-n10/controller.patch` restricts the isolated experimental controller to the four N=10 All/Unique baseline/candidate stages and rejects other boards, including non-integer targets. `pilot-n10/program.patch` independently restricts the dormant GPU method to N=10. Both original launch locks remain unconditional; the real health evaluator still rejects unverified attribution. The patches apply to a fresh copy of the ignored sealed experiment, after the existing deadline and bounded-health patches; they do not modify that evidence or production behavior. The changes require new manifests and an independent live-implementation review before any future use.

In a fresh locked copy, Release built with zero warnings/errors and 23 Python tests passed: 6 N=10 scope/lock tests (including all four real .NET CPU-synthetic stages), 7 deadline tests and 10 bounded-health tests. Each synthetic stage completed 64 batches and 65 authorizations, matched host/synthetic-device input and map captures, and returned 724 All or 92 Unique; baseline/candidate outputs matched. These are CPU simulations, not GPU readbacks or an independent per-task oracle. The Visual Studio build tool could not build the isolated project because it is not in the solution; the command-line build succeeded. No GPU query, context or workload ran.

For reproduction, create a **new** ignored directory `$d` under `BenchmarkDotNet.Artifacts`, alongside `gpu-imbalance-20261221`, and copy `controller.py`, `Program.cs`, `Pilot.csproj`, `synthetic_child.py`, `health.py` and `integrity.py` from `pair-domain-synthetic-integrity-20261221`, plus the four Python files from `pilot-bounded-health`. The baseline controller SHA-256 is `f7fdcfea1c7920f9564d62b6251352a5729ce4b931350a2c3643d440d82de28f`; `Program.cs` SHA-256 is `9eed4b270c7237e8ac70e1cb157c2d9aeadb2d3751038342d8b353579272f95c`. From PowerShell 7 at the repository root, apply the committed Git blobs (not Windows checkout patch files):

```powershell
git show HEAD:NQueen.GpuSpike/pilot-deadline/controller.patch | git apply --directory="$d"
git show HEAD:NQueen.GpuSpike/pilot-bounded-health/controller.patch | git apply --directory="$d"
git show HEAD:NQueen.GpuSpike/pilot-n10/controller.patch | git apply --directory="$d"
git show HEAD:NQueen.GpuSpike/pilot-n10/program.patch | git apply --directory="$d"
dotnet build "$d\Pilot.csproj" -c Release
$env:PILOT_CONTROLLER_DIR=(Resolve-Path $d).Path
python -B NQueen.GpuSpike\pilot-n10\test_n10_scope.py
python -B NQueen.GpuSpike\pilot-deadline\test_deadlines.py
python -B "$d\test_bounded_health.py"
```

These original N=10 scope patches do not establish trusted provenance, selected-device UUID binding, actual GPU input/readback, native cleanup, competing-work attribution or watchdog safety. The later identity/readback patch above adds checks but does not independently bind the adapter or validate actual GPU execution. The 50 ms post-synchronization criterion is not an execution-time bound. Preserve the locks and strict health gate; no live run is authorized without a separately reviewed scope and fresh explicit approval.

## Pilot evidence decision and proposed N=10 gate (2026-12-23)

**Decision: the existing telemetry does not satisfy the strict attribution prerequisite, and this review does not change it.** `native_streaming_collector.py` reads matching formatted and raw arrays for the selected adapter, but persists raw and formatted details only for the owner PID; it records only a count for selected-adapter instances belonging to all processes. The latest retained stream has 18 samples and 13 owner instances in the first sample. Its raw values and local collection timestamps do not establish the per-instance utilization measurement intervals. The earlier ETL associates queue packets with the selected adapter and worker but neither links them to CUDA kernels nor excludes competing work; its loss and clock limitations are documented above. Neither zero nor missing observations establish idleness. The successful production-solver run and the user's report of no observed desktop lag do not resolve these gaps.

The measurement question can be separated from **functional correctness**: proving actual input mapping and result parity does not logically require claiming that a PDH sample measures the kernel. It also does not establish uncontended timing, absence of competing compute, watchdog safety or authorization. The current pilot's strict health gate rejects even apparently favorable counters, and the original GPU entry points remain locked. Dropping that prerequisite would require a separately reviewed risk-policy change and explicit current user acceptance, not a relabeling of inconclusive data. Alternatively, retain it and first establish selected-device coverage, competing-work attribution and validated measurement intervals with a separately reviewed method. This review selects neither authorization path and does not change existing locks.

**Proposed first correctness stage, not permission to run:** after review of the actual live implementation, manifests/dependencies, selected-device identity, worker ownership, evidence protection, error/cancellation paths and a specific risk policy, request fresh explicit user approval. If approved, run only depth-6 N=10, All then Unique, baseline then candidate: four stages, each covering indices `[0,1024)` and `[1024,2045)` in batches of at most 32 tasks (64 batches per stage, final batch 29), plus the stage warm-ups. No N=16/18/19 escalation or performance claim follows automatically.

- Capture the actual launch-boundary ordered inputs, device upload/readback, original-index mappings and outputs; independently validate all 2,045 input records and map/inverse coverage per stage. Compare baseline and candidate per-index outputs against a CPU reference, and require complete canonical totals of 724 All and 92 Unique. Preserve evidence of how the CPU reference was produced; the prior synthetic CPU reference was not an independent per-task oracle.
- Reset output sentinels after warm-up; require no sentinel in the result. A sentinel cannot detect duplicate equal writes: claim exactly-once GPU writes only with an independently validated device write-count diagnostic. Verify maps and input capture came from the actual GPU path, not the existing CPU simulator.
- Require fresh, valid observations and a live owner/device binding under whichever policy is separately approved. Stop on any missing or inconsistent evidence, identity mismatch, error, cancellation, partial stage, incorrect output, unusual desktop behavior or failed cleanup; no silent retry. Preserve local evidence and restore locks and the locked executable afterward. A supervisor-observed process/job cleanup is not proof of native GPU cleanup.
- The previously simulated 50 ms **post-synchronization** threshold is a provisional stop criterion, not a kernel deadline or safety limit. Neither it nor a fixed task count can interrupt an in-flight launch, prevent a watchdog event, or guarantee responsiveness; warm-up and native calls can also block. A live implementation must be reviewed before relying on any such check. Subjective user observation is supplementary, not a latency bound.

The existing observational simulator has no live collector, process launcher or GPU integration; its synthetic acceptance is explicitly non-authorizing. Its process denylist and provisional aggregate-utilization thresholds cannot prove no competing compute. No live pilot, GPU query, trace or change to production behavior was made for this review.

## Observational preflight review (2026-12-21)

A CPU-only simulator explored a weaker-evidence alternative to the blocked attribution gate. It checks caller-supplied device observations, timestamps, user reports, narrow process-census and owner records, stage order, post-warm-up reset, batch limits and result mappings. A positive result explicitly does not authorize GPU work. Its records are synthetic and unauthenticated: the simulator has no live collector, process launcher or GPU integration, and its process filter cannot establish that no competing compute exists. Temperature, utilization, freshness and post-synchronization timing cutoffs in the proposal are provisional stop criteria, not established safety limits.

Seven CPU-only test methods passed, including missing or malformed observations, synthetic ownership, fail-stop stage limits and mapping faults; all 16 planned stage sequences were simulated. Previously captured N=10 CPU-synthetic All and Unique results matched canonical totals 724 and 92 and matched baseline/candidate per-index outputs. Larger-board stage data were fabricated placeholders, not actual calculations. The simulator does not prove actual device input, kernel write coverage or GPU performance. Evidence and the proposed plan remain in ignored `BenchmarkDotNet.Artifacts\pair-domain-observational-preflight-20261221`.

The original GPU entry points remain locked. Replacing the strict attribution prerequisite would be a risk-policy change, not a telemetry fix. A reviewed live implementation and explicit current risk acceptance are needed before any trial. Begin, if separately approved, with bounded N=10 All/Unique correctness checks and actual input/readback validation; preserve stop-on-error behavior. A post-synchronization 50 ms gate cannot interrupt an in-flight launch, prevent a display-driver timeout or guarantee responsiveness. No GPU workload was launched and production remains unchanged.

## Pair-domain identity and GPU preflight (2026-12-21)

Two fresh CPU-only processes regenerated 1,158,842 depth-6 N=19 tasks with identical ordered identity hashes. Each regenerated prefix's board and masks were checked, all prior candidate scores matched, and every batch permutation and inverse passed. At 214 sampled indices, regenerated CPU All and Unique counts matched the retained GPU outputs; 212 sampled count pairs were not unique across the population. The original GPU run did not capture its per-task input states, so these checks cannot prove historical index-to-state alignment. The earlier predictor model remains conditional on that alignment.

CPU-simulated reorder and scatter passed 80 All/Unique checks across N=4–11 and five batch sizes, with zero and partial batches, post-warm-up output reset and exactly-once simulated writes. An independently written exhaustive solver and symmetry-orbit check matched aggregate counts; it did not independently verify each task's symmetry classification. Seven synthetic negative controls passed. These checks do not test GPU kernel writes. Sources, hashes and results are retained in ignored local artifacts.

A staged GPU pilot was planned to capture actual launch inputs and index maps, compare per-task results, and check diagnostic write coverage. Its proposed 32-task launches and 50 ms post-synchronization stop gate are not execution-time bounds: they cannot interrupt a running kernel or guarantee display-driver safety. Initial preflight found the expected RTX 4060 but could not establish display idleness or competing activity, so no GPU work was launched. The user subsequently confirmed the display workload was idle. Ordinary WDDM application contexts are not evidence of competing compute; however, NVIDIA per-process utilization and Windows Compute/CUDA-specific engine coverage were unavailable, so the planned attribution gate remains unresolved.

Subsequent CPU-only preparation built an isolated pilot and tested a locked controller: 49 synthetic controller checks, 14 health checks, 16 simulated stage protocols, scoped process-identity tests and a post-health child-liveness regression passed. The liveness test rejected an exited synthetic child with no launch authorization. Manifest checks were integrated and tested against eight malformed or tampered cases. Four supervised N=10 CPU-only stages copied task inputs and maps through a synthetic device: both baseline and candidate produced 724 All and 92 Unique, with identical per-task outputs. An independent parser checked all 2,045 identities per stage, host/synthetic-device byte parity, mappings and simulated write counts, and rejected 13 injected faults. These simulations do not exercise an actual GPU launch, input readback or kernel write coverage.

A read-only follow-up found GPUView, Windows Performance Recorder and Xperf installed, and a WPR GPU activity profile. Both Intel and NVIDIA adapters are present. No trace was captured, and installed tools do not establish selected-adapter coverage, compute attribution, freshness, loss handling or privacy suitability. A documentation request timed out. Investigate this route separately before treating it as satisfying the pilot gate.

Further inspection found a separate, deliberate limitation in the experimental `health.py`: even if acceptable-looking Compute/CUDA counter samples are present, it unconditionally rejects them because selected-device coverage and attribution have not been implemented. Thus the current gate cannot pass as written; unavailable counters are not the only blocker. A subsequent read-only `Get-Counter` probe found the Windows GPU Engine counter set and 700 instances in each of two samples, but none labelled Compute or CUDA; observed labels included 3D, Copy and video engines. These aggregate instance observations across both adapters do not establish selected-device coverage or absence of compute. The cause of unavailable per-process NVIDIA metrics and absent named Windows counters is not established, and neither indicates a GPU fault. [Microsoft's Task Manager GPU documentation](https://devblogs.microsoft.com/directx/gpus-in-the-task-manager/) describes WDDM scheduler-based GPU reporting, including CUDA, on supported drivers; WDDM mode alone does not establish that Windows cannot report GPU activity. That general capability does not validate this pilot's specific counters or attribution gate. No new trace or GPU workload was run during this diagnosis.

The GPU entry points remain locked. The actual GPU runner and its manifest checks, device identity, live orchestration, input/output and failure paths remain untested. Establish the missing telemetry prerequisite and complete those checks before any GPU trial; do not treat a low aggregate utilization snapshot as proof of no competing compute. No device settings were changed, and no GPU speedup, cancellation bound or watchdog safety was established. Detailed CPU-only evidence is retained in `BenchmarkDotNet.Artifacts\pair-domain-synthetic-integrity-20261221` (ignored locally).

## N=19 pair-domain work predictor (2026-12-21)

A CPU-only feasibility study used the retained N=19 depth-6 task-work data and generator described below; no GPU workload or production change was made. Before computing candidate scores, the experiment fixed a score and gate: for every pair of remaining rows, count pairs of squares that are unattacked by prefix queens and do not attack each other, then sum over row pairs. This static pairwise estimate ignores symmetry pruning and interactions among three or more future queens. Tasks were sorted by score within the original 32,768-task batches. Odd-numbered batches were exploratory and even-numbered batches held out for this candidate; the earlier study had already examined both splits, so this is not a fresh workload.

| N=19 batches | Original lifetime model | Prior score change | Pair score change | Exact-work oracle change | Prior / pair heaviest-tenth recall |
|---|---:|---:|---:|---:|---:|
| Odd, exploratory | 4,749,214,996 | -1.06% | -7.91% | -36.35% | 45.23% / 48.28% |
| Even, held out | 4,620,297,806 | -2.31% | -9.28% | -36.33% | 44.47% / 48.48% |

The lifetime model sums the maximum measured iteration count in each consecutive 32-task group, including the final partial group; lower is better. It assumes equal iteration costs and does not model divergence, scheduling, instruction latency, or transfers. The oracle requires already knowing task work. The candidate passed the predeclared model and host-cost feasibility gate, not a GPU performance or safety gate.

Three fresh CPU-only Release processes produced byte-identical candidate outputs. Median candidate score and per-batch sort time was 128.31 ms, versus 136.96 ms for the prior score in interleaved processes; generation-through-sort took 224.66–228.10 ms for the candidate. These uncontrolled host timings exclude process setup and output I/O and are not matched end-to-end application timings. Both score orders were validated as complete batch permutations; an independent square-by-square calculation checked 214 task scores and 4,096 small-domain pair cases. All and Unique retained iteration arrays matched, and prior scores were regenerated for every task. Prefix generation and work data share production logic, and the original GPU run did not capture prefix states, so exact task-state alignment was not independently established.

No new counts, GPU timings, cancellation or display-driver safety were measured. The modeled improvement merits further investigation but does not demonstrate a speedup. Any GPU trial must first validate task identity and correctness, establish a separate conservative batch plan, and compare matched end-to-end results; task counts or post-synchronization checks alone cannot guarantee watchdog safety. Source, predeclared plan, outputs, validation and detailed timing scope remain in ignored local experiment artifacts.

## N=19 row-domain work predictor (2026-12-21)

A CPU-only feasibility study used the retained depth-6 N=19 per-task iteration data below; no GPU workload or production change was made. Before evaluating the data, a distinct score was chosen: for each remaining row, count squares not attacked by the prefix's existing queens, ignoring future queens and symmetry pruning, then sum `log(1 + count)` across rows. The score is a rough estimate, not a subtree count. Tasks were sorted by score within their existing 32,768-task batches. Odd-numbered batches were designated exploratory and even-numbered batches held out; this is a split within one recorded run, not an independent board size or workload.

| N=19 batches | Change in 32-lane lifetime model | Exact-work oracle | Heaviest-tenth recall |
|---|---:|---:|---:|
| Odd, exploratory | -1.06% | -36.35% | 45.23% |
| Even, held out | -2.31% | -36.33% | 44.47% |

The model sums the maximum measured iteration count in each consecutive 32-task group; lower is better. The exact-work order requires already knowing the answer and is an unavailable oracle. Neither the model nor recall measures GPU runtime, divergence or watchdog safety. The original and oracle totals agree with the prior model. The first analysis used ascending oracle order, which mishandled the padded final group; the corrected descending oracle and initial output were both retained. Predictor ordering stayed ascending throughout.

Three fresh CPU-only Release processes regenerated all 1,158,842 prefixes using the retained baseline assembly and produced byte-identical predictions and permutations. Generation took 96–101 ms, scoring 17.8–20.9 ms, and score copying, index creation and per-batch sorting 116.0–118.9 ms; these are indicative host timings, not matched end-to-end comparisons. Setup, validation, and diagnostic file I/O were outside those measured regions. The analysis verified every batch is a permutation sorted by score; an independent square-by-square calculation checked 135 scores including batch boundaries. The work data and generator still share production logic, and no new solver counts were run. The modest modeled gain and preprocessing cost do not yet justify a GPU candidate; stronger predictors or a different safe partition remain open. Local source, both analyses and binary outputs are retained under ignored experiment artifacts.

## Border and queue feasibility pilot (2026-12-21)

Inspired by the documented combination of border decomposition, orientation and persistent scheduling in the external project referenced below, this pilot extended our own earlier All-only border prototype. It always reversed each canonical border, used depth-3 prefixes, and independently added a per-thread atomic work queue reset for each synchronized batch. The queue launched up to one 64-thread block per reported SM; fixed assignment used the same decomposition and kernel body. This is not a reproduction of the other project: notably, the decomposition, queue configuration, DFS state, reduction and GPU toolchain differ. No external source was copied. Neither variant is integrated into the application.

A CPU-only generation check at N=19 produced 7,432 canonical borders and 84,509 / 719,619 / 4,786,462 reverse prefixes at depths 2 / 3 / 4. The depth-4 count agrees with our earlier experiment; the depth-3 count identifies a distinct, coarser candidate, not a performance result. Its work per prefix and resulting batch duration can be much larger.

On Windows WDDM, RTX 4060 / driver 610.88, ILGPU 1.5.3 and .NET 11 Release, fixed and queue variants returned canonical All counts and identical per-task outputs for N=4, 5, 6, 8, 10, 12 and 16 with 127-task batches. Outputs were prefilled with a sentinel and checked after counting, but the warm-up already wrote task zero, so the sentinel did not independently verify its later batch write. The variants share the same decomposition and are not independent correctness proofs. At N=16, a further 2,048-task-batch check also matched all 158,472 per-task outputs and the canonical 14,772,512 All count. Full batches contain more tasks than the previously observed 24 SM × 64 worker threads, so at least some workers must claim multiple tasks; their actual claim distribution was not measured. One fixed / queue run took 0.449 / 0.468 s, including generation, both kernel loads, warm-up, launches, readback and diagnostic output dumps, excluding CUDA initialization. These are single sequential samples, not evidence for a speedup or a comparison with production.

The next N=18 fixed-assignment run returned 666,090,624 All across 453,299 tasks and 222 batches, but its maximum host-observed batch was **0.503 s**. It exceeded the predeclared 0.10 s escalation gate, evaluated after the complete run; the N=18 queue and N=19 GPU tests were not run. A separate one-second stop check was evaluated after each synchronized batch. Neither threshold covers warm-up or can interrupt an active launch; neither establishes watchdog safety or cancellation bounds. The user-facing application, Unique mode, N=20/21, other devices and concurrency were not tested. Recognizable competing GPU processes were checked, but desktop load, clocks and thermals were uncontrolled. The first controller attempt failed before any GPU workload because it used an incompatible PowerShell runtime; the failed logs were retained and the corrected attempt passed. Sources, scripts, hashes, per-task output and logs remain in ignored local artifacts.

The combined direction remains unproven: a coarser split does not establish a shorter runtime, and the gate prevents larger-board comparison in this configuration. Any follow-up must first design and validate shorter bounded batches without assuming they guarantee display-driver safety, then compare fixed and queued variants with canonical counts, per-task parity and matched end-to-end measurements. Production remains unchanged.

## N=19 per-task work investigation (2026-12-21)

An isolated copy of the integrated RTX 4060 tail-stack kernel counted DFS loop iterations per task; a separate baseline copy changed only host-side output dumping. Both used merged source at `c7bf0d8`, .NET 11 Release, ILGPU 1.5.3, Windows WDDM, RTX 4060 / driver 610.88, depth 6, 100% GPU tasks, 32 threads per group and 32,768 tasks per N=19 batch. Instrumentation adds an increment and an output per task, so it may alter compiled code and execution; iteration counts are not GPU timings or instruction counts. Production was not changed.

All four complete N=19 runs returned canonical All 4,968,057,848 or Unique 621,012,754, with 1,158,842 tasks and 36 batches each. Every instrumented per-task solution count matched its baseline counterpart; All and Unique iteration arrays also matched. Four N=10 controls passed canonical and per-task comparisons with 127-task batches. A separate CPU traversal audited 135 N=19 task iteration counts, including batch boundaries; it reused production task generation and `GetAvailable`, so it is not an independent proof of those routines. Binary identities were checked around runs, and seven synthetic monitor tests passed.

| N=19 population | Median iterations | 90th percentile | 99th percentile | Maximum |
|---|---:|---:|---:|---:|
| All tasks | 161,301 | 293,477 | 408,431 | 777,433 |
| First full batch | 117,111 | 184,339 | 246,663 | 364,391 |
| Full batch 17 | 199,817 | 299,559 | 383,237 | 550,235 |

A **lifetime-only model** groups consecutive tasks into 32 lanes within each batch and divides total iterations by `32 × sum(maximum iterations per group)`, including the padded final group. It yields 63.56% overall, 64.26% for batch 1 and 69.00% for batch 17. This assumes equal cost per iteration and synchronized completion; it does not measure active lanes, branch divergence, scheduling, instruction latency, memory behavior or runtime. It cannot be compared directly with the Nsight active-lane percentage below.

Within each batch, sorting by the already measured exact work reduces this model's sum-of-group-maxima by 36.34% overall; three seeded within-batch shuffles increase it by 19.53–19.63%. The exact-work sort is an unavailable oracle unless that work is first performed, and neither result is a speedup estimate. Existing task ordering already benefits this model relative to random shuffling. Earlier two-row grouping was slower on the GPU, and a three-level predictor missed most heavy tasks at smaller sizes; do not repeat those heuristics merely because the oracle looks promising. An evidence-led next step is to assess a different low-cost predictor on held-out N=19 tasks, including preprocessing cost, before considering matched end-to-end All/Unique GPU tests.

Recognizable competing GPU processes were checked, but desktop load, clocks and thermals were uncontrolled. Observed N=19 host batch maxima were 256–262 ms in these four runs; a two-second stop check occurs only after synchronization, excludes warm-up and does not establish watchdog safety or cancellation bounds. N=20/21, GUI responsiveness and other devices were not measured. Sources, scripts, per-task binary dumps, identities and logs are retained in ignored local artifacts.

## Integrated tail-stack profile (2026-12-21)

Nsight Compute 2026.4.1 profiled the integrated `Kernel_CountTailSharedKernelRtx4060` built from merged source at `20c1a3d`. Windows WDDM, RTX 4060 / driver 610.88, ILGPU 1.5.3, .NET 11 Release, N=19, depth 6, 100% GPU tasks, 32,768 tasks per batch and 32 threads per group. The already-elevated session did not change counter permissions, drivers or watchdog settings. Visual Studio's available profiler interface did not expose CUDA hardware counters, so Nsight was used locally. Recognizable competing GPU workloads were checked before each phase, but desktop activity, clocks and thermals were not controlled.

Separate unprofiled complete runs returned canonical All 4,968,057,848 and Unique 621,012,754, each with 1,158,842 tasks and 36 batches. Four subsequent kernel-replay captures selected the first and 17th full batches separately for each mode, after skipping the warm-up. Each captured launch had 1,024 blocks of 32 threads. The profiled processes were intentionally stopped after capture (`--kill 1`); they did not validate full counts. The loaded GPU DLL SHA-256 was `40C0798C7380C16897F1EAB5282489F0A67648C363C7F861497F2ABC4C72471D`; binary and harness hashes were checked around captures.

| Metric | All batch 1 | All batch 17 | Unique batch 1 | Unique batch 17 |
|---|---:|---:|---:|---:|
| Replay passes | 22 | 24 | 22 | 24 |
| Replay duration, ms | 124.38 | 196.89 | 120.05 | 188.87 |
| Achieved occupancy, % | 31.80 | 33.42 | 31.24 | 33.56 |
| Active threads per warp (of 32) | 10.56 | 10.47 | 10.56 | 10.47 |
| Scheduler cycles with no eligible warp, % | 29.69 | 31.65 | 29.75 | 31.58 |
| Eligible warps per scheduler | 1.53 | 1.44 | 1.54 | 1.44 |
| Stall Wait, instruction-normalized | 1.82 | 2.08 | 1.82 | 2.08 |
| Stall Branch Resolving, instruction-normalized | 0.71 | 0.70 | 0.71 | 0.70 |
| DRAM throughput / peak, % | 0.57 | 0.58 | 0.57 | 0.58 |
| L2 throughput / peak, % | 0.18 | 0.19 | 0.19 | 0.19 |

All four reported 34 registers per thread, 39.58% theoretical occupancy, and a shared-memory residency limit of 19 blocks/SM versus architectural and register limits of 24 and 48. Reported static / dynamic / driver shared memory per block was 2.69 / 1.54 / 1.02 kB, rounded by Nsight. Historical static-stack captures above/below used a different binary and were not interleaved; their lower occupancy does not by itself establish the cause of the earlier measured elapsed-time change. Replay durations are not normal application timings.

The roughly 10.5 active lanes and scheduler gaps motivate measuring per-task work imbalance and divergence within warps before choosing a new task-order or traversal experiment. Low DRAM/L2 throughput in these samples does not suggest prioritizing bulk memory bandwidth. Neither observation proves a root cause or a speedup; earlier task-grouping experiments were unsuccessful and should not simply be repeated. Four selected replayed batches on one device do not establish whole-workload behavior, GUI responsiveness, cancellation bounds, or watchdog safety. The two-second host-observed batch stop check applies only after synchronization, excludes warm-up, and cannot interrupt a running batch. Seven synthetic monitor controls passed; raw binary reports, commands, logs and identities are retained in ignored local artifacts. Production remains unchanged.

## N=21 tail-stack comparison (2026-12-21)

A local candidate extended the existing RTX 4060 tail-stack dispatch from N=20 to N=21; its source otherwise matched production at `145a947`. Production retained its static N=21 stack. Both builds used the same isolated project and harness. Release, RTX 4060 / driver 610.88, ILGPU 1.5.3, .NET 11, depth 6, 100% GPU tasks, 32-thread groups and **8,192 tasks per batch**, rather than the application's 32,768. Two fresh-process sequential pairs per mode ran in production/candidate then candidate/production order, All then Unique within each round. Each of the eight runs returned canonical All 314,666,222,712 or Unique 39,333,324,973, using 2,778,575 tasks and 340 batches.

| Mode | Configuration | Counter samples, s | Mean, s | Worst observed batch, s |
|---|---|---:|---:|---:|
| All | Production | 556.845; 557.133 | 556.989 | 3.149 |
| All | Tail stack | 560.177; 555.531 | 557.854 | 3.122 |
| Unique | Production | 551.462; 549.729 | 550.596 | 3.190 |
| Unique | Tail stack | 554.605; 558.092 | 556.349 | 3.122 |

Candidate means were 0.16% higher for All and 1.04% higher for Unique. This small, uncontrolled comparison shows no gain at the tested batch size; it does not rule out a gain at the application default or on another device. Production remains unchanged at N=21. Common counter timings include generation, allocation, JIT, warm-up, launches, synchronization, transfers, aggregation and uncalibrated reflection/callback/heartbeat instrumentation; process startup and CUDA initialization were excluded. Desktop load, clocks and thermals were uncontrolled. The application was open but appeared idle during setup and was closed before timing; the monitor checked for recognizable competing GPU workload processes, not every possible GPU activity.

Twenty preliminary controls passed: N=10 All/Unique counts, N=21 pre-cancel and first-batch cancel, plus N=21 cancellation signals scheduled 250/750 ms after the first batch for both variants and modes. All cancellation calls threw the matching token exception and returned no partial result. The eight delayed signals produced observed request-to-exception times of 212.753–726.612 ms and two batch callbacks each; these schedules do not establish device-instruction overlap or a latency bound. Source differed only in the experimental N=21 dispatch limit, and the analyzer verified loaded hashes, canonical counts, raw batch counts/maxima, declared trial order and non-overlap. Seven synthetic monitor tests passed. An initial setup script failed on an empty argument before any GPU workload; the corrected setup was retried and both attempts retained.

An observed five-second post-synchronization batch stop threshold did not trigger. It cannot interrupt a running batch, excludes warm-up, and does not establish display-driver watchdog safety. Physical resource-limited hardware, GUI responsiveness and N=21 tail-stack GUI behavior were not tested. Raw sources, binaries, logs, commands and verified records are retained in ignored local artifacts.

Separately, the user reported correct GUI GPU / CountOnly / Hide N=21 results on the unchanged static-stack path: All in 354.2 s / 780 MB and Unique in 355.4 s / 1,570 MB. The memory measurement type and environmental controls were not specified; these single observations are not matched with the isolated counter timings. The user also reported all 936 tests passing after resolving Test Explorer discovery.

## Tail-stack validation and scoped integration (2026-12-21)

The full-width tail-only shared stack is now used for N=4–20 on the exact RTX 4060 CUDA device, for both All and Unique. N=21 retains the original static-stack kernel pending separate validation. Other-device kernels, CPU completion, task ordering, traversal, symmetry rules, 32-thread groups and 32,768-task batches are unchanged. The existing conservative 5,376-byte resource guard is retained; reducing allocation does not broaden device eligibility. Direct tail-kernel launches must request `max(1, N−1−effectiveDepth) × 32` dynamic `uint` entries, including one unused row for the zero-tail case.

A separate validation reused the byte-identical production/candidate GPU binaries from the pilot, with SHA-256 identities checked before/after each run and in the common reflection harness. Release, RTX 4060 / driver 610.88, ILGPU 1.5.3, .NET 11, depth 6, 100% GPU tasks. Three fresh-process sequential pairs per mode and size ran production/candidate, candidate/production, production/candidate, All then Unique within each round; N=19 completed before N=20. No adaptive continuation or concurrent GPU workload was used. All 24 timed counts matched canonical values: N=19 All 4,968,057,848 / Unique 621,012,754; N=20 All 39,029,188,884 / Unique 4,878,666,808. Each N=19 run had 1,158,842 tasks / 36 batches; N=20 had 1,879,998 / 58.

| N | Mode | Configuration | Counter mean ± sample SD, ms | Counter range, ms | Worst observed batch, ms |
|---|---|---|---:|---:|---:|
| 19 | All | Production | 6,059.523 ± 16.893 | 6,043.270–6,076.991 | 266.886 |
| 19 | All | Tail stack | 5,826.819 ± 11.806 | 5,817.173–5,839.985 | 266.640 |
| 19 | Unique | Production | 6,049.030 ± 22.687 | 6,032.297–6,074.852 | 273.525 |
| 19 | Unique | Tail stack | 5,781.712 ± 22.254 | 5,757.052–5,800.300 | 258.626 |
| 20 | All | Production | 44,173.360 ± 103.479 | 44,108.256–44,292.682 | 1,403.749 |
| 20 | All | Tail stack | 42,231.052 ± 219.371 | 42,011.693–42,450.436 | 1,322.339 |
| 20 | Unique | Production | 44,283.117 ± 165.852 | 44,166.922–44,473.051 | 1,386.404 |
| 20 | Unique | Tail stack | 42,122.187 ± 121.356 | 42,030.040–42,259.688 | 1,369.262 |

Candidate means were 3.84% / 4.42% lower for N=19 All / Unique and 4.40% / 4.88% lower for N=20; every matched pair favored it. This repeats the earlier N=19 direction, not a general speed guarantee. Timings include generation, allocation, JIT, warm-up, launches, synchronization, transfers, aggregation and common uncalibrated callback/heartbeat instrumentation; process startup and CUDA initialization are excluded. Clocks, thermals and desktop load were uncontrolled. These small single-machine samples are not GUI measurements or hardware kernel timings.

Forty-eight additional controls passed across both binaries and modes: N=10 simulated shared-memory limits 0/5,375/5,376 bytes; CPU-only, 50% hybrid and GPU-only counts/progress; pre-cancel, first-synchronized-batch cancellation and cancellation after successful return; plus N=19 signals scheduled 30/75/120 ms after the first batch. Cancellation produced the matching token exception and no partial result. Pre-cancel invoked no callbacks; batch-cancel invoked one batch callback and no progress. All delayed trials completed two batch callbacks, with no progress for the canceled batch. Observed signal-to-exception values were 12.922–117.362 / 24.344–130.964 ms for production All / Unique, and 12.757–116.392 / 16.877–121.445 ms for the candidate. These scheduled observations do not prove instruction-level overlap, a latency bound, or GUI responsiveness. Shared-memory limits simulate routing, not physically limited hardware.

After integration, a targeted Release build and all 86 focused tests passed separately in CPU and CUDA configurations (launches, counts, prefix storage and solver routing). Direct launch regressions cover partial groups, shallow, one-row and zero-tail stacks, with N=21 still testing the static kernel. Four separate integrated-binary N=19/20 All/Unique calls also returned canonical counts, and four scheduled cancellation checks returned matching exceptions without partial results. The integrated N=20 checks observed 572.244 / 576.644 ms signal-to-exception for All / Unique at a 75 ms post-first-batch schedule; these are single observations, not comparative results or latency bounds. Changed-file style verification passed. VS test discovery was unavailable, so the installed xUnit runner supplied the test evidence.

The independent analyzer verified canonical counts, loaded hashes, raw batch counts/maxima, declared trial order and non-overlapping GPU process intervals. All seven synthetic monitor checks passed. N=20 observed batches remained below the experiment's two-second stop threshold; that threshold is checked only after synchronization, excludes warm-up and does not prevent or establish safety against a display-driver timeout. At this stage N=21 full candidate enumeration, GUI validation and other physical devices had not been tested; see the later N=21 comparison above. Raw logs, commands, binary/source identities and verified records are retained in ignored local artifacts.

## Tail-only shared-stack pilot (2026-12-21)

An isolated RTX 4060 candidate retained full-width stack entries, board storage, traversal, symmetry rules, task order, 32-thread groups and batching. It replaced the 21-row static DFS stack with dynamic shared storage for `max(1, N−1−effectiveDepth)` rows and indexed saved alternatives relative to the split depth. The last row needs no saved alternatives; the single allocation row in zero-tail cases is unused. CPU completion and other-device paths were unchanged and not exercised. This differs from earlier byte-board and packed-stack experiments.

Release, RTX 4060 / driver 610.88, ILGPU 1.5.3, .NET 11, 100% GPU tasks, depth 6, 32,768-task batches. Baseline sources matched production at `5e958c9`; both variants used identical isolated project definitions. Three fresh-process sequential pairs per mode ran in production/candidate, candidate/production, production/candidate order, All then Unique within each round, without adaptive continuation. All twelve N=19 runs returned canonical All 4,968,057,848 or Unique 621,012,754, with 1,158,842 tasks and 36 batches each.

| Mode | Configuration | Counter mean ± sample SD, ms | Counter range, ms | Worst observed batch, ms |
|---|---|---:|---:|---:|
| All | Production | 6,080.901 ± 20.592 | 6,057.136–6,093.430 | 271.207 |
| All | Tail stack | 5,791.844 ± 26.397 | 5,765.445–5,818.239 | 259.431 |
| Unique | Production | 6,042.424 ± 11.257 | 6,029.989–6,051.919 | 268.895 |
| Unique | Tail stack | 5,803.384 ± 7.431 | 5,795.667–5,810.491 | 263.389 |

Candidate means were 4.75% lower for All and 3.96% lower for Unique in this small uncontrolled sample. Each variant/mode also passed 30 small-board canonical CUDA checks (N=4–12 and 14, split arguments 2/6/19, capped at N−1, 127-task batches including partial and zero-tail cases), plus an N=18 gate: 120 small checks and four gates in total. These reuse existing symmetry logic rather than independently proving it. The three isolated builds and seven synthetic monitor checks passed; production sources and the unit suite were unchanged.

Separate first-full-batch All Nsight Compute captures verified 1,024 blocks of 32 threads for both. Actual static/dynamic/driver shared bytes per block changed from 5,376/0/1,024 to 2,688/1,536/1,024: total allocation fell from 6,400 to 5,248 bytes, and the reported shared-memory residency limit rose from 16 to 19 blocks/SM. Theoretical occupancy rose from 33.33% to 39.58%; achieved occupancy in these samples was 26.25% / 31.36%, and eligible warps per scheduler 1.11 / 1.52. Register use also changed from 35 to 34, so the elapsed change cannot be attributed exclusively to occupancy. Each capture used ten replay passes and stopped after capture, without completing its own full count. Replay durations are not application timings.

The same harness measured both counter calls including generation, allocations, JIT, warm-up, launches, synchronization, transfers, aggregation and common instrumentation; startup/CUDA initialization were excluded. Callback and heartbeat overhead were not calibrated; desktop load, clocks and thermals were uncontrolled. Batch maxima exclude warm-up and include host/driver scheduling; they do not establish watchdog safety or cancellation latency. Raw logs, source and binary hashes, commands and verified records are retained locally. Production remains unchanged pending repeat/larger-board validation; GUI, cancellation/progress integration, N=20/21, CPU/hybrid modes and other devices were not tested.

## Production 32-thread detailed profile (2026-12-21)

Nsight Compute 2026.4.1 captured two launches of unchanged `Kernel_CountSharedKernelRtx4060` on RTX 4060 / driver 610.88, Windows WDDM, ILGPU 1.5.3 and .NET 11. The session was already elevated; permissions and watchdog settings were not changed. N=19 All used depth 6, 100% GPU tasks, 32,768-task batches and 32-thread groups. The retained Release source matched production at `50ec3be`. A separate unprofiled process returned canonical 4,968,057,848 in 6,046.197 ms counter elapsed, with 36 batches and a 265.525 ms maximum host-observed batch. This single timing is not evidence of a gain.

| Metric | First full batch | Full batch 17 |
|---|---:|---:|
| Replay passes | 22 | 24 |
| Duration under replay, ms | 129.43 | 196.45 |
| Achieved occupancy, % | 26.34 | 28.99 |
| Theoretical occupancy, % | 33.33 | 33.33 |
| Active threads per warp (of 32) | 10.53 | 10.36 |
| Scheduler cycles with no eligible warp, % | 38.15 | 38.60 |
| Eligible warps per scheduler | 1.11 | 1.09 |
| Registers per thread | 35 | 35 |
| Static / driver shared bytes per block | 5,376 / 1,024 | 5,376 / 1,024 |
| Resident-block limit from shared memory | 16 | 16 |
| DRAM throughput / peak, % | 0.56 | 0.55 |
| L2 throughput / peak, % | 0.18 | 0.18 |

Both launches used 1,024 blocks of 32 threads. Shared memory limited theoretical residency to 16 blocks, versus architectural and register limits of 24 and 48; this is not proof that occupancy alone limits performance. Nsight's inst-normalized Stall Wait values were 1.90 / 2.17, versus Short Scoreboard 0.28 / 0.34 and Long Scoreboard rounding to 0.00 in both samples. No local or shared spilling requests were reported. Low active lanes and scheduler gaps suggest divergent DFS work and limited latency hiding, but do not identify a source-level bottleneck. The older 64-thread local-memory hypothesis should not be assumed to apply to this path.

A possible next experiment is a tail-only DFS stack: omit unused stack rows before the split depth and at the leaf, retaining full-width entries, board representation and task order. This differs from discarded byte-board and packed-stack designs. Compiler allocation, correctness and matched elapsed timings must be checked; reduced memory or higher occupancy alone does not demonstrate a gain. No candidate was implemented here; production remains unchanged.

The same retained harness measured the unprofiled counter including generation, allocations, JIT, warm-up, launches, synchronization, transfers, aggregation and common instrumentation, excluding startup and CUDA initialization. Hardware captures used the sections documented in the earlier elevated profiling instructions, with kernel filter `regex:Kernel_CountSharedKernelRtx4060`, skips 1 / 17 and `--kill 1`. Profiled processes therefore did not complete or validate the full count. Capture wall times were 22.009 / 37.509 s; slow-workload warnings appeared but both completed. The first controller stopped after expecting `.ncu-rep` instead of the emitted `.ncu-repz`; recovery preserved that report and captured only the remaining batch. Raw reports, hashes, commands and logs are retained locally. Desktop load, clocks and thermals were uncontrolled; two replayed batches do not establish whole-workload bottlenecks, GUI responsiveness, watchdog safety, cancellation bounds, Unique behavior or other-size/device results.

## All-mode adjacent-row-swap pilot (2026-12-21)

A limited traversal candidate swapped the first two unfinished rows after each prefix when neither was the last row and neither crossed the side-pruning boundary (`bound2`). Logical stack levels remained sequential; board slots and absolute diagonal shifts used physical row indices. All later rows, task generation and symmetry classification were unchanged. This tests one adjacent-row swap, not a fully alternating or adaptive traversal. The CPU completion path was unchanged and unused.

The Release pilot used RTX 4060 / driver 610.88, ILGPU 1.5.3, .NET 11, 100% GPU tasks, depth 6, 32-thread groups and 32,768-task batches. Baseline sources matched production at `0e02a28`; both variants were rebuilt in isolated projects. Three fresh-process pairs ran sequentially in production/candidate, candidate/production, production/candidate order, with no adaptive continuation. All six returned the canonical N=19 All count 4,968,057,848, with 1,158,842 tasks and 36 batches each.

| Configuration | Counter samples, ms | Counter mean ± sample SD, ms | Worst observed batch, ms |
|---|---|---:|---:|
| Production | 6,075.875; 6,081.840; 6,071.350 | 6,076.355 ± 5.262 | 267.882 |
| Adjacent-row swap | 7,514.739; 7,542.972; 7,576.521 | 7,544.744 ± 30.929 | 336.345 |

The candidate mean was 24.17% higher, so this candidate was discarded; production remains unchanged. This limited negative result does not rule out other row orders or different All traversals. Both variants passed 20 small-board All CUDA checks each (N=4–12 and 14, depths 2 and 6, 127-task batches including partial batches), plus one N=18 All gate each. These checks reuse existing symmetry logic rather than independently proving it. The monitor passed seven synthetic success/failure/timeout checks before GPU runs.

The same harness measured both counter calls, including generation, allocations, JIT, warm-up, launches, synchronization, transfers, aggregation and common instrumentation; startup and CUDA initialization were excluded. Callback and heartbeat overhead were not calibrated; desktop load, clocks and thermals were uncontrolled. Batch maxima exclude warm-up and include host/driver scheduling, so they do not establish watchdog safety or cancellation latency. Unique, GUI behavior, cancellation, N=20/21 and other devices were not tested. Source, hashes, commands, raw logs and verified records are retained in local experiment artifacts. The resumed experiment used the responsive PowerShell tool instead of the previously nonresponsive VS terminal route.

## Selective depth-5 batch sizing at N=19 (2026-12-21)

On RTX 4060 / driver 610.88, ILGPU 1.5.3 and .NET runtime 11.0.1, the eight-child selective prototype was compared with pristine production and a candidate capped at 16,384 tasks only for its depth-5 group. Both references and the candidate's depth-6 group used 32,768 tasks. Six fresh GPU-only processes per variant and mode ran sequentially in interleaved rounds. All 36 returned canonical All 4,968,057,848 or Unique 621,012,754.

| Mode | Configuration | Counter mean ± sample SD, ms | Counter range, ms | Worst depth-5 batch, ms | Worst depth-6 batch, ms |
|---|---|---:|---:|---:|---:|
| All | Pristine production | 6,090.773 ± 41.686 | 6,047.666–6,168.485 | — | 269.157 |
| All | Existing selective | 5,935.568 ± 22.741 | 5,895.940–5,961.572 | 1,143.030 | 256.104 |
| All | Smaller depth-5 batches | 6,283.633 ± 51.811 | 6,221.308–6,364.166 | 807.795 | 260.140 |
| Unique | Pristine production | 6,052.701 ± 18.466 | 6,025.480–6,074.916 | — | 268.044 |
| Unique | Existing selective | 5,929.073 ± 16.357 | 5,902.685–5,949.545 | 1,124.580 | 265.059 |
| Unique | Smaller depth-5 batches | 6,250.459 ± 15.961 | 6,226.383–6,274.028 | 806.318 | 262.441 |

The candidate was 5.86% / 5.42% slower than existing selective and 3.17% / 3.27% slower than production for All / Unique. Its worst depth-5 batches were 29.3% / 28.3% shorter than existing selective but about three times the respective production depth-6 maxima. It does not justify a production change in this sample.

The same modified harness and per-depth callback instrumentation were used for all variants; the candidate's counter source differs from the original selective source only in its depth-5 batch cap, but was built separately. Counter timing includes generation, allocation, JIT, per-group warm-up, launches, transfers, aggregation, callbacks and heartbeat interference; process startup and CUDA initialization are excluded. Callback overhead was not calibrated, and variants have different numbers of batches. Desktop GPU activity, clocks and thermals were uncontrolled. Host-observed launch-and-synchronization maxima exclude warm-up and do not establish watchdog safety or cancellation latency.

All three variants passed 20 small-board CUDA checks each (N=4–12 and 14, both modes), including splits and partial batches. Their batch arguments were below the candidate cap, so only the N=19 trials exercised that cap. These checks reuse existing symmetry logic; the earlier selective CPU tests were not rerun on this build. GUI responsiveness, cancellation, progress, N=20/21 and other devices were not tested. No monitored GPU/display error was detected. Raw logs, source and binary hashes, commands and analysis are retained in local experiment artifacts; production remains unchanged.

## N=19 GPU-counter cancellation observations (2026-12-21)

Pristine production depth 6 and the complete eight-child selective prototype were tested on the RTX 4060 / driver 610.88 with the same instrumented harness, 100% GPU share and 32,768-task batches. A dedicated thread requested cancellation after a nominal delay from the first completed batch callback. Each table cell is one fresh process; times run from the registered token callback to the counter throwing `OperationCanceledException`, including counter-owned buffer unwinding but excluding explicit accelerator and context disposal.

| Requested delay after first batch | Production All, ms | Selective All, ms | Production Unique, ms | Selective Unique, ms |
|---:|---:|---:|---:|---:|
| 30 ms | 107.4 | 342.6 | 110.7 | 341.4 |
| 75 ms | 63.3 | 292.5 | 57.6 | 288.9 |
| 120 ms | 20.1 | 243.8 | 33.1 | 236.0 |

All 12 trials threw with the matching token and returned no partial result. Four pre-cancel controls threw with no measured batch callbacks; four post-completion controls returned canonical N=19 counts. CPU partition checks passed 19/19, and small CUDA checks passed 40/40 across both variants for N=4–12 and 14, including partial batches and actual candidate splits. These checks reuse existing symmetry logic. Both GPU DLL hashes matched the previous pristine comparison; the selective entry point already accepted a token but is internal and has no production progress callback.

Signals fell within reconstructed host launch-and-synchronization envelopes, but actual GPU instruction overlap was not established: the batch callback runs after synchronization, and host preemption may precede it. The variants' second batches differ in work; scheduling and instrumentation affect timing. No later batch callback appeared after each exception, while absence of further launches is supported by source control flow rather than direct device tracing. Explicit accelerator disposal after the exception took 17.6–61.7 ms and context disposal 0.47–0.71 ms, separately from the table. These observations are not latency bounds or watchdog-safety guarantees. GUI cancellation, other devices and N=20/21 were not tested. Production remains unchanged; raw timing and control records are local artifacts.

## Selective depth-5 versus pristine production at N=19 (2026-12-21)

The eight-child selective prototype was compared with pristine production depth 6 at `89cff6d` on RTX 4060 / driver 610.88, ILGPU 1.5.3 and .NET runtime 11.0.1. Six fresh GPU-only processes per variant and mode ran sequentially in interleaved rounds with 32,768-task batches. All 24 returned canonical counts: All 4,968,057,848 and Unique 621,012,754. Production GPU sources matched their Git blobs. Each process checked its loaded DLL path and SHA-256: production `484BAB0C6A91EBE5A4085DFD1E811312E41DF8E3D4B047C269635F2C52090ADF`; selective `3DA7EAEB1461D04395E13C51D8D1B39AA0EB348C1F7789F36EE06A2A469A613A`.

| Mode | Configuration | Counter mean ± sample SD, ms | Counter range, ms | Worst observed batch, ms |
|---|---|---:|---:|---:|
| All | Pristine depth 6 | 6,073.729 ± 23.438 | 6,034.636–6,100.469 | 275.615 |
| All | Selective ≥8 | 5,925.065 ± 22.997 | 5,897.830–5,959.593 | 1,137.325 |
| Unique | Pristine depth 6 | 6,086.104 ± 29.313 | 6,051.469–6,137.198 | 270.687 |
| Unique | Selective ≥8 | 5,925.300 ± 24.108 | 5,889.193–5,959.004 | 1,147.255 |

Candidate means were 2.45% and 2.64% lower than production for All and Unique, respectively, but worst observed batches were 4.13 and 4.24 times longer. The same byte-identical harness measured both counter calls, including generation, allocations, JIT, warm-up, launches, transfers and aggregation, while excluding process startup and CUDA initialization. Shared callbacks and heartbeat overhead were not separately calibrated; variants have different numbers of batches. This compares the entire refactored selective implementation against production, not fanout alone. Desktop load and clocks were uncontrolled.

The selective CPU partition/count suite passed 19/19 tests; CUDA correctness passed 40/40 checks across both variants for N=4–12 and 14, including partial batches and actual N=14 splits. These checks reuse existing symmetry logic. Host-observed launch-and-synchronization times exclude warm-up and do not establish watchdog safety or cancellation latency. N=20/21, other devices and candidate cancellation/progress remain untested. Production remains unchanged; raw per-run and batch records are local artifacts.

## Selective depth-5 N=19 comparison (2026-12-21)

The eight-child selective-splitting candidate was compared with fixed-depth 5 and 6 references on RTX 4060 / driver 610.88, ILGPU 1.5.3 and .NET runtime 11.0.1. All variants used the same experimental assembly and refactored host, not pristine production references. Six fresh GPU-only processes per configuration and mode ran sequentially in balanced rounds with 32,768-task batches. Each verified loaded assembly SHA-256 `B468683860B3F4664B582F432698410E766DB41F013EB9663785C1BCD9901AA1` and returned the canonical N=19 All count 4,968,057,848 or Unique count 621,012,754. The CPU gate passed 34/34 tests; the CUDA gate passed 60 canonical checks across all three variants at N=4–12 and 14, including partial batches and actual candidate splits. These checks reuse the production symmetry classifier.

| Mode | Configuration | Counter mean ± sample SD, ms | Counter range, ms | Worst observed batch, ms |
|---|---|---:|---:|---:|
| All | Depth 5 | 5,455.350 ± 74.343 | 5,377.614–5,548.002 | 1,718.395 |
| All | Depth 6 | 6,138.968 ± 56.424 | 6,079.310–6,229.232 | 273.209 |
| All | Selective ≥8 | 5,971.718 ± 78.531 | 5,896.093–6,082.724 | 1,174.880 |
| Unique | Depth 5 | 5,464.760 ± 94.545 | 5,357.406–5,586.976 | 1,723.993 |
| Unique | Depth 6 | 6,110.259 ± 45.642 | 6,064.210–6,195.571 | 275.966 |
| Unique | Selective ≥8 | 5,927.992 ± 22.272 | 5,902.129–5,966.008 | 1,145.099 |

Candidate means were 2.72% lower for All and 2.98% lower for Unique versus depth 6, but 9.47% and 8.48% higher versus depth 5. Candidate worst observed batches were 31.63% and 33.58% lower than depth 5, respectively, yet over four times the depth-6 maxima. An optional continuation initially stopped before launching a GPU process due to a JSON resume-bookkeeping error; the 24-run checkpoint was verified, the runner fixed and 12 further runs completed. Counter time includes generation, allocation, JIT, warm-up, launches and aggregation but excludes CUDA initialization; shared instrumentation overhead was not separately measured. Desktop load and clocks were uncontrolled. The monitor's two-second stop rule runs only after a batch synchronizes; observed launch times do not establish watchdog safety or cancellation latency. N=20/21, other devices and candidate cancellation/progress remain untested. Production remains unchanged; per-run and batch records are local artifacts.

## Selective depth-5 N=18 repeat (2026-12-21)

The eight-child selective-splitting candidate was compared with fixed-depth 5 and 6 references on RTX 4060 / driver 610.88, ILGPU 1.5.3 and .NET runtime 11.0.1. All variants used the same experimental assembly and refactored host, not pristine production references. Six fresh GPU-only processes per configuration and mode ran sequentially in balanced rounds with 32,768-task batches. Each verified loaded assembly SHA-256 `9EA93DCAC1E214AF273530F9C60CD973D3ACFE0C67750BC236AD2306B6E2CC88` and returned the canonical N=18 All count 666,090,624 or Unique count 83,263,591. The CPU gate passed 34/34 tests; the CUDA gate passed 60 canonical checks across all three variants at N=4–12 and 14, including partial batches and actual candidate splits. These checks reuse the production symmetry classifier.

| Mode | Configuration | Counter mean ± sample SD, ms | Counter range, ms | Worst observed batch, ms |
|---|---|---:|---:|---:|
| All | Depth 5 | 904.354 ± 16.386 | 887.947–932.135 | 322.853 |
| All | Depth 6 | 1,037.687 ± 5.779 | 1,030.258–1,047.385 | 56.174 |
| All | Selective ≥8 | 962.885 ± 5.316 | 955.101–968.994 | 243.539 |
| Unique | Depth 5 | 896.508 ± 13.241 | 879.711–913.497 | 317.423 |
| Unique | Depth 6 | 1,038.775 ± 3.921 | 1,034.895–1,044.991 | 59.494 |
| Unique | Selective ≥8 | 965.516 ± 3.564 | 961.000–970.615 | 240.528 |

Candidate means were 7.21% lower for All and 7.05% lower for Unique versus depth 6, but 6.47% and 7.70% higher versus depth 5. Candidate worst observed batches were 24.57% and 24.22% lower than depth 5, respectively, missing the earlier pilot's 25% target. Counter time includes generation, allocation, JIT, warm-up, launches and aggregation but excludes CUDA initialization; shared callback and heartbeat overhead was not separately measured. Desktop load, clocks and temperature were uncontrolled; some pre-run utilization samples may include the preceding trial. These exploratory samples from one machine do not establish watchdog safety or cancellation latency. N=19–21 and candidate cancellation/progress remain untested. Production remains unchanged; per-run and batch records are local artifacts.

## Selective depth-5 threshold pilot (2026-12-21)

The prior selective prototype was changed to split a depth-5 parent into all its depth-6 children only when it had at least eight symmetry-filtered legal children. This threshold was chosen before GPU timing from the N=18 fanout distribution: 39,404 of 105,541 parents (37.34%) met it, versus 101,880 (96.53%) at the prior threshold of five. Separate homogeneous-depth batches used unchanged kernels. CPU partition, metadata, state and canonical-count checks passed 34/34 tests, including N=14 subtree equality for All/Unique. The CUDA gate passed 60 canonical checks across all three variants for N=4–12 with 13-task batches and N=14 with 127-task batches, including partial batches and actual candidate splits. These tests reuse the production symmetry classifier.

The Release harness used RTX 4060 / driver 610.88, ILGPU 1.5.3, .NET runtime 11.0.1, GPU-only task share and 32,768-task batches. Two fresh N=18 All processes per configuration ran sequentially in balanced order: candidate, depth 5, depth 6, depth 6, depth 5, candidate. All returned 666,090,624 and verified loaded assembly SHA-256 `CF41F13671D609CAC95E8C85EC4A03030CCD962E1D316494265FEB576F5D5F35`. References used the same experimental assembly and refactored host, not pristine production binaries. Desktop load and clocks were uncontrolled; pre-pilot GPU utilization samples were 3–8% and do not establish load during kernels.

| Configuration | Tasks | Counter times, ms | Per-run maximum launch, ms |
|---|---:|---|---|
| Depth 5 reference | 105,541 | 902.118, 908.047 | 312.762, 317.093 |
| Depth 6 reference | 739,154 | 1,034.411, 1,038.297 | 56.267, 56.319 |
| Selective ≥8 candidate | 396,434 | 985.323, 974.015 | 251.892, 240.533 |

Candidate mean counter time was 979.669 ms: 5.47% lower than depth 6 and 8.24% higher than depth 5. Before timing, further trials were gated on both a lower mean than depth 6 and at least 25% reduction in the worst observed batch versus depth 5. The candidate reduced the worst batch by 20.56%, so the pilot stopped; two samples are exploratory, not proof of a performance effect. Counter time includes generation, allocation, JIT, warm-up, launches and aggregation but excludes CUDA initialization; shared callback and heartbeat overhead was not separately measured. Host-observed launch times do not establish watchdog safety or cancellation latency. N=18 Unique performance, N=19–21, other devices and candidate cancellation/progress were not tested. Production is unchanged; raw logs and prototype are local artifacts.

## Selective depth-5 splitting pilot (2026-12-20)

A disposable candidate retained a depth-5 prefix unless it had at least five symmetry-filtered legal children, in which case it emitted all depth-6 children instead. Separate homogeneous-depth batch sequences used the existing kernels and combined counts; small-board depth stayed capped at N−1. CPU tests checked exact partitions, metadata, board bits and state masks against existing generators for N=4–12 and 14; N=14 selected-parent counts matched their child sums in both modes. A 34-test CPU suite passed before an instrumentation-only change, and the CUDA gate passed 54 canonical N=4–12 All/Unique checks across all three variants with 13-task batches. These checks reuse the production symmetry classifier; they are not an independent proof.

The Release CUDA harness used RTX 4060 / driver 610.88, ILGPU 1.5.3, .NET runtime 11.0.1, 100% GPU share and 32,768-task batches. Two fresh N=18 All processes per configuration ran sequentially in order candidate, depth 5, depth 6, depth 6, depth 5, candidate. All returned 666,090,624 and verified loaded assembly SHA-256 `A04A2E56E046AA8DD964CFE8F592A052B3928E5B7B8F035E879AFF4F09E29F0B`. All used the same experimental assembly and unchanged kernels, but the reference host code was refactored and is not a pristine production binary. Desktop load was uncontrolled; pre-launch GPU utilization samples were 9–14% after the user closed a GPU-using application, but do not establish load during kernels.

| Configuration | Counter times, ms | Per-run maximum launch, ms |
|---|---|---|
| Depth 5 reference | 933.092, 909.624 | 315.739, 314.610 |
| Depth 6 reference | 1,046.024, 1,051.948 | 56.292, 56.267 |
| Selective candidate | 1,123.107, 1,101.261 | 66.915, 59.311 |

Candidate mean counter time was 1,112.184 ms, 20.71% longer than depth 5 and 6.02% longer than depth 6. It generated 728,685 tasks versus 105,541 and 739,154 respectively. Counter timing includes generation, allocation, JIT/kernel setup, warm-up, launches and aggregation but excludes CUDA initialization; callbacks and heartbeat instrumentation were shared and their overhead was not separately measured. Batch maxima are host-observed synchronized times, not watchdog-safety or cancellation-latency guarantees. N=18 Unique performance, N=19–21, other devices and selective-entry-point cancellation/progress were not tested. No production change was made; raw logs and prototype are temporary local artifacts.

## Depth-5 striped task-map pilot (2026-12-20)

A disposable GPU-only candidate reordered the depth-5 task map by interleaving 32-task contiguous groups across 32 stripes, retaining the incomplete final group. Length, bounds and uniqueness checks verified an exact map permutation; for N=18, 105,541 indices were checked. The kernel, task payloads and GPU assignment were unchanged. The candidate matched All/Unique canonical counts for N=4–12 with 31-task batches, including partial batches; N=4/5 use an effective depth below 5.

The Release spike used RTX 4060 / driver 610.88, ILGPU 1.5.3, .NET runtime 11.0.1, GPU-only task share and 32,768-task batches. Two fresh-process N=18 All pilots per configuration ran sequentially in order depth-5 baseline, depth-6 baseline, candidate, candidate, depth-6 baseline, depth-5 baseline; all returned 666,090,624. Loaded GPU assembly identity was verified in each run. Desktop load was uncontrolled; this is a small pilot, not a general performance conclusion.

| Configuration | Counter times, ms | Synchronized totals, ms | Maximum launch times, ms |
|---|---|---|---|
| Depth 5 baseline | 943, 918 | 750, 728 | 314.2, 321.0 |
| Depth 6 baseline | 1,066, 1,072 | 798, 808 | 57.5, 57.5 |
| Depth 5 striped candidate | 1,118, 1,134 | 928, 938 | 300.7, 292.1 |

Mean counter times were 930.5, 1,069 and 1,126 ms respectively: the candidate was 21.0% slower than depth 5 and 5.3% slower than depth 6. Its mean maximum launch was 6.7% shorter than the depth-5 baseline but remained far above depth 6. The candidate-only map construction, allocation and permutation validation were inside the counter timing; validation overhead was not measured separately. Both variants used the same instrumented spike with per-batch logging inside the counter timing. Launch durations are host-observed synchronized times excluding warm-up and logging, not watchdog or cancellation bounds. N=18 Unique performance, N=19–21, cancellation, mixed CPU/GPU sharing and other devices were not measured. The candidate was not pursued further; production remains unchanged. Raw logs and candidate source are temporary local artifacts.

## Depth-5 batch sizing (2026-12-20)

The Release spike used the production RTX 4060 counter at depth 5 with 8,192, 16,384 and 32,768 tasks per batch, compared with depth 6 / 32,768. GPU task share was 100%; host prefix generation and aggregation remained enabled. Four fresh-process runs per case were sequential and interleaved in position-balanced order. RTX 4060 driver 610.88, ILGPU 1.5.3 and .NET runtime 11.0.1 were used; desktop load was uncontrolled. Every run verified the loaded GPU assembly path and SHA-256 `4EF506809C0B50854E7E9A5FF2BFBE03BF7EC01ADE64CC0C8204E3C9E1921C77`. Counter time includes generation, allocation, transfers, compilation, warm-up, launches and aggregation, excluding process startup and CUDA initialization.

| N / mode | Depth / batch | Counter mean (range), ms | Change vs depth 6 | Per-run batch maxima range, ms |
|---|---:|---:|---:|---:|
| 18 All | 5 / 8,192 | 1,366.75 (1,358–1,375) | +29.24% | 138.0–139.1 |
| 18 All | 5 / 16,384 | 1,053.25 (1,032–1,065) | -0.40% | 197.1–201.0 |
| 18 All | 5 / 32,768 | 926.00 (917–932) | -12.43% | 320.9–325.0 |
| 18 All | 6 / 32,768 | 1,057.50 (1,051–1,064) | reference | 57.1–59.3 |
| 18 Unique | 5 / 8,192 | 1,369.50 (1,354–1,400) | +24.08% | 137.9–140.2 |
| 18 Unique | 5 / 16,384 | 1,051.00 (1,045–1,057) | -4.78% | 197.3–201.2 |
| 18 Unique | 5 / 32,768 | 996.00 (920–1,218) | -9.76% | 320.2–339.8 |
| 18 Unique | 6 / 32,768 | 1,103.75 (1,056–1,237) | reference | 56.3–143.0 |
| 19 All | 5 / 8,192 | 8,862.00 (8,791–8,894) | +42.48% | 736.9–743.9 |
| 19 All | 5 / 16,384 | 6,569.25 (6,529–6,613) | +5.62% | 1,068.5–1,078.9 |
| 19 All | 5 / 32,768 | 5,609.25 (5,583–5,628) | -9.82% | 1,711.7–1,738.8 |
| 19 All | 6 / 32,768 | 6,219.75 (6,153–6,259) | reference | 273.4–280.9 |
| 19 Unique | 5 / 8,192 | 8,861.75 (8,803–8,893) | +42.37% | 735.1–743.9 |
| 19 Unique | 5 / 16,384 | 6,538.75 (6,474–6,571) | +5.05% | 1,057.5–1,075.1 |
| 19 Unique | 5 / 32,768 | 5,599.25 (5,513–5,664) | -10.04% | 1,703.0–1,796.8 |
| 19 Unique | 6 / 32,768 | 6,224.25 (6,148–6,273) | reference | 269.9–281.8 |

All 64 runs returned canonical counts: N=18 All 666,090,624 and Unique 83,263,591; N=19 All 4,968,057,848 and Unique 621,012,754. N=18 Unique included counter-time outliers in both the depth-5 / 32,768 and reference groups; these small samples do not establish statistical significance. Batch maxima are host-observed launch-and-synchronization times excluding warm-up and including driver and scheduling overhead, not watchdog-safety or cancellation-latency guarantees. N=20/21, cancellation, mixed CPU/GPU sharing and other devices were not tested. No GPU or relevant display-driver error was detected by the experiment checks. Production remains unchanged. Raw process logs and results are temporary local artifacts, not persistent repository benchmarks.

## Isolated prefix-depth comparison (2026-12-20)

The Release spike compared depths 5 and 6 on the same production 32-thread RTX 4060 counter with 32,768 tasks per batch and 100% GPU task share. The RTX 4060 used driver 610.88, ILGPU 1.5.3 and .NET runtime 11.0.1. Six fresh processes per depth and mode at N=18/19 ran sequentially in adjacent pairs, alternating depth order. Desktop load was uncontrolled. Each process verified the loaded GPU assembly path and backing-file SHA-256 `4EF506809C0B50854E7E9A5FF2BFBE03BF7EC01ADE64CC0C8204E3C9E1921C77`. Counter time includes host prefix generation, allocations, copies, compilation, warm-up, launches and aggregation, but excludes process startup and CUDA initialization.

| N / mode | Depth 5 mean (range), ms | Depth 6 mean (range), ms | Depth 5 mean change |
|---|---:|---:|---:|
| 18 All | 921.83 (914–933) | 1,075.00 (1,054–1,126) | -14.25% |
| 18 Unique | 917.33 (908–931) | 1,064.00 (1,058–1,078) | -13.78% |
| 19 All | 5,593.00 (5,545–5,640) | 6,230.50 (6,199–6,266) | -10.23% |
| 19 Unique | 5,646.17 (5,616–5,721) | 6,244.83 (6,226–6,268) | -9.59% |

| N / mode | Depth 5 per-run maximum batch mean (range), ms | Depth 6 per-run maximum batch mean (range), ms |
|---|---:|---:|
| 18 All | 323.67 (320.0–330.6) | 57.58 (57.0–58.0) |
| 18 Unique | 325.83 (320.4–335.0) | 57.37 (56.3–58.5) |
| 19 All | 1,720.20 (1,708.0–1,737.9) | 273.57 (269.9–276.6) |
| 19 Unique | 1,743.52 (1,725.8–1,775.6) | 273.77 (270.0–278.4) |

All 48 runs returned canonical counts: N=18 All 666,090,624 and Unique 83,263,591; N=19 All 4,968,057,848 and Unique 621,012,754. For reproduction, run the Release spike with a board size and `--depth=5 --batch-size=32768 --gpu-percent=100 --skip-cpu-baseline`, repeat with `--depth=6`, and add `--unique` for Unique. Individual counter times (ms), in per-depth run order, were:

| N / mode | Depth 5 | Depth 6 |
|---|---|---|
| 18 All | 918, 925, 923, 914, 918, 933 | 1,081, 1,073, 1,057, 1,054, 1,059, 1,126 |
| 18 Unique | 911, 931, 923, 911, 908, 920 | 1,078, 1,058, 1,061, 1,066, 1,059, 1,062 |
| 19 All | 5,600, 5,593, 5,545, 5,605, 5,575, 5,640 | 6,266, 6,203, 6,247, 6,234, 6,199, 6,234 |
| 19 Unique | 5,637, 5,721, 5,616, 5,618, 5,661, 5,624 | 6,238, 6,268, 6,237, 6,226, 6,265, 6,235 |

Batch measurements are host-observed launch-and-synchronization times, excluding warm-up and including driver and scheduling overhead. The largest observed batch, 1,775.6 ms, does not establish a watchdog-safe limit or cancellation-latency bound. N=20/21, cancellation, mixed CPU/GPU sharing and other devices were not tested in this comparison. Raw process logs were not retained; individual counter times and batch summaries are recorded above. Production remains at depth 6.

## 48-thread shared-board group investigation (2026-12-20)

A disposable candidate changed only the exact RTX 4060 shared-board group-size constant from 32 to 48; the capability guard, shared storage strides and launch geometry used that constant. A 48-thread block occupies two 32-lane warps, leaving 16 lanes without threads in the second warp. No candidate occupancy measurement was made.

On RTX 4060 / driver 610.88, ILGPU 1.5.3, .NET SDK 11.0.101 and Release baseline `a8d0cbc`, six fresh processes per build and mode at N=18/19 were interleaved in alternating baseline/candidate and candidate/baseline order, GPU-only at depth 6 and 32,768 tasks/batch. Counter time includes generation, allocations, copies, compilation, warm-up, launches and aggregation, but excludes CUDA initialization and process startup. Desktop load was uncontrolled. The process loaded GPU assembly path and backing-file SHA-256 were verified in every run: baseline `4EF506809C0B50854E7E9A5FF2BFBE03BF7EC01ADE64CC0C8204E3C9E1921C77`, candidate `F56C0B4076412BDF4922C841920888976C2F0FB00506C25AA1040C42BE47B654`.

| N / mode | Baseline mean (range), ms | Candidate mean (range), ms | Mean change |
|---|---:|---:|---:|
| 18 All | 1,032.67 (1,022–1,046) | 1,138.33 (1,128–1,165) | +10.23% |
| 18 Unique | 1,026.33 (1,022–1,036) | 1,133.00 (1,126–1,139) | +10.39% |
| 19 All | 6,061.33 (6,041–6,100) | 6,800.83 (6,758–6,848) | +12.20% |
| 19 Unique | 6,053.83 (6,007–6,103) | 6,803.67 (6,760–6,831) | +12.39% |

All 48 runs matched canonical counts: N=18 All 666,090,624 and Unique 83,263,591; N=19 All 4,968,057,848 and Unique 621,012,754. Separate candidate checks matched All/Unique N=4–12 and 16 using 997-task batches, including partial batches. N=20/21, cancellation, mixed CPU/GPU sharing, other devices and fallback behavior were not tested. Production is unchanged.

A separate Nsight Compute 2026.4.1 capture on the production 32-thread N=19 All kernel, first full batch, used 13 replay passes and recorded 26.78% achieved occupancy, 10.53 active threads per warp and 38.44% scheduler cycles without an eligible warp. The full profiled run returned the canonical All count, and the loaded GPU assembly was verified. One replayed batch does not establish a bottleneck or representative performance; replayed duration is not a benchmark. Neither these observations nor the 48-thread comparison establishes the cause of the slowdown. Candidate builds and raw logs are session artifacts, not a persistent repository benchmark.

After the 32-thread change merged, the user reported one GUI N=20 Unique / CountOnly / Hide run with GPU enabled: 4,878,666,808 solutions, 43.8 s elapsed and 730 MB memory usage. The count matches the canonical value. This was not a matched performance comparison; the memory metric and measurement conditions were not further specified.

## 32-thread shared-board group investigation (2026-12-20)

A disposable candidate changed the RTX 4060 group-size constant from 64 to 32. The shared stack and board strides, allocations, capability guard and launch geometry use that constant. The change was subsequently integrated only for the exact `NVIDIA GeForce RTX 4060` CUDA name; other devices retain their existing paths. On RTX 4060 / driver 610.88, ILGPU 1.5.3, .NET SDK 11.0.101 and Release baseline `e0acc75`, runs used GPU-only, depth 6 and 32,768-task batches. Each process included generation, allocation, transfers, kernel compilation, warm-up, launches and aggregation in its counter time, but excluded CUDA initialization and process startup. Desktop load was uncontrolled.

Six fresh processes per build and mode at N=18/19 were interleaved in alternating baseline/candidate and candidate/baseline order; N=20 used three per build and mode with alternating order. Each process verified the loaded GPU assembly path and backing-file SHA-256: baseline `16435A41D94DD8AEEB8F7889D2742275DCA21B6D5C62569998819B757B3A832A`, candidate `F38BA314DC371E9B921E72775E931D84B2F7AC67F1136157AA1B5835B8501C34`.

| N / mode | Baseline mean (range), ms | Candidate mean (range), ms | Mean change |
|---|---:|---:|---:|
| 18 All | 1,064.5 (1,046–1,076) | 1,032.0 (1,023–1,055) | -3.05% |
| 18 Unique | 1,052.8 (1,047–1,061) | 1,031.0 (1,027–1,038) | -2.07% |
| 19 All | 6,251.7 (6,208–6,298) | 6,068.3 (6,035–6,117) | -2.93% |
| 19 Unique | 6,241.5 (6,202–6,276) | 6,070.3 (6,033–6,102) | -2.74% |
| 20 All | 45,586.0 (45,511–45,676) | 44,370.3 (44,280–44,471) | -2.67% |
| 20 Unique | 45,616.7 (45,508–45,765) | 44,263.3 (44,192–44,361) | -2.97% |

All 60 timed runs matched canonical counts: N=18 All 666,090,624 and Unique 83,263,591; N=19 All 4,968,057,848 and Unique 621,012,754; N=20 All 39,029,188,884 and Unique 4,878,666,808. The candidate also matched All/Unique N=4–12 and 16 with 997-task batches, including partial batches.

The same binaries and conditions were then used for two N=21 runs per build and mode. Order was baseline All / candidate All / candidate Unique / baseline Unique, followed by baseline Unique / candidate Unique / candidate All / baseline All. Every process verified loaded assembly identity and returned the canonical count: All 314,666,222,712 and Unique 39,333,324,973.

| N=21 mode | Baseline counter seconds | Candidate counter seconds | Mean change |
|---|---|---|---:|
| All | 371.560 / 371.560 | 359.879 / 359.550 | -3.19% |
| Unique | 371.955 / 371.126 | 360.391 / 360.166 | -3.03% |

Every run used 2,778,575 tasks and 85 batches. Maximum host-observed batch times were 7.890–8.036 s baseline and 7.652–7.686 s candidate; these are not GPU watchdog measurements or cancellation bounds. The two samples per mode are close to a 3% threshold and cannot establish a precise long-term gain; other physical devices and the N=21 GUI were not tested. These measurements do not establish why 32 was faster.

After integration, Release focused tests passed 54/54 each with CUDA enabled and with the CPU accelerator, covering exact-device selection, resource guard boundaries, simulated CUDA fallback, mapped partial batches, mixed shares, cancellation and synthetic N=21 deep prefixes. Integrated N=19 All and Unique solver runs matched canonical counts. These checks do not establish actual insufficient-capability hardware behavior, display-driver safety or bounded cancellation latency. The integrated kernel was renamed after the timed candidate was built, so these timings characterize the candidate, not an independently benchmarked integrated binary. Raw logs and the candidate are session artifacts, not a persistent repository benchmark.

## Persistent-block queue investigation (2026-12-20)

Two disposable variants of the block-cooperative queue below capped the grid at `min(ceil(batchLength / 64), NumMultiprocessors * multiplier)`, with multipliers 4 and 8. The per-batch queue reset, 64-task claims, barriers and result mapping remained in place. ILGPU reported 24 multiprocessors on the tested RTX 4060: a full 32,768-task batch contains 512 chunks and launches at most 96 or 192 blocks respectively. Thus at least some blocks must claim multiple chunks for a correct full-batch result; the actual per-block claim distribution was not instrumented.

On RTX 4060 / driver 610.88, ILGPU 1.5.3, .NET SDK 11.0.101 and Release baseline `e7bcf01`, six fresh processes per build, N and mode were interleaved in balanced order, GPU-only at depth 6 and 32,768 tasks/batch. Counter time includes generation, allocation, transfers, compilation, warm-up, launches and aggregation, but excludes CUDA initialization and process startup. Desktop load was uncontrolled. The loaded GPU assembly path and backing-file SHA-256 were verified in every run: production `EF91506E2CAFD37E7E0893A93364E9F04E4021530334B4E23CDEDBDCCBC54792`, cap-4 `B4177C3F99E33DECF4E6051D5BD824DFFCFB2231C0C616422B3C912CB324427B`, cap-8 `D1106FE71ADD285D50078144525C8D725699D2558CE8DFF52F1F1B1482A03779`.

| N / mode | Production mean (ms) | Cap-4 mean (ms; change) | Cap-8 mean (ms; change) |
|---|---:|---:|---:|
| 18 All | 1,056.0 | 1,450.5 (+37.36%) | 1,067.0 (+1.04%) |
| 18 Unique | 1,058.0 | 1,447.7 (+36.83%) | 1,064.7 (+0.63%) |
| 19 All | 6,231.3 | 9,227.7 (+48.08%) | 6,267.2 (+0.58%) |
| 19 Unique | 6,239.7 | 9,223.5 (+47.82%) | 6,258.5 (+0.30%) |

All 72 runs matched canonical counts: N=18 All 666,090,624 and Unique 83,263,591; N=19 All 4,968,057,848 and Unique 621,012,754. Separate candidate checks used 997-task batches, including partial batches, and matched All and Unique at N=4–12 and 16 for cap-4 and N=4, 7, 8, 10, 12 and 16 for cap-8. These samples do not demonstrate a gain, so production remains unchanged. N=20/21, cancellation, mixed CPU/GPU sharing, other devices and fallback behavior were not tested. No occupancy, cause of slowdown or watchdog bound was established. Candidate builds and raw logs are session artifacts, not a persistent repository benchmark.

## Block-cooperative queue investigation (2026-12-20)

A disposable candidate replaced the RTX 4060 64-thread kernel's fixed task assignment with a per-batch atomic queue. One lane claims 64 consecutive tasks for each block, whose lanes process them in parallel; the block can claim again after synchronizing. The queue is reset for each launch and the grid has the same number of blocks as production. The experiment did not measure how many chunks were actually claimed per block, so it does not establish how much work was redistributed. Queue initialization and barriers add overhead; no production code was changed.

On RTX 4060 / driver 610.88, ILGPU 1.5.3, .NET SDK 11.0.101 and Release baseline `d086c07`, the candidate and production builds ran GPU-only at depth 6 and 32,768 tasks/batch. Three fresh processes per build and case ran in production/candidate, candidate/production, production/candidate order. Counter time includes generation, allocation, transfers, compilation, warm-up, launches and aggregation; CUDA initialization and process startup are excluded. Desktop load was uncontrolled. The process's loaded GPU assembly path and backing-file SHA-256 were checked at runtime in every run; baseline `38E42731B105348CFEFA2D61511DA9781AC3B9535A1EEBDD30FC50DF33F910BC`, candidate `A72C80129C16C49B8083024A5CFEA5F1B66938932F8CC5A768DCF0BB83D91DE3`.

| N / mode | Production counter (ms) | Candidate counter (ms) | Mean change |
|---|---|---|---:|
| 18 All | 1,058 / 1,059 / 1,067 | 1,088 / 1,060 / 1,067 | +1.0% |
| 18 Unique | 1,053 / 1,056 / 1,057 | 1,076 / 1,074 / 1,064 | +1.5% |
| 19 All | 6,258 / 6,283 / 6,297 | 6,349 / 6,326 / 6,300 | +0.7% |
| 19 Unique | 6,254 / 6,290 / 6,252 | 6,285 / 6,270 / 6,290 | +0.3% |

All 24 runs matched canonical counts: N=18 All 666,090,624 and Unique 83,263,591; N=19 All 4,968,057,848 and Unique 621,012,754. These small, uncontrolled samples show no speedup for this queue; they do not rule out different queue designs. N=20/21, cancellation, mixed CPU/GPU sharing, other devices and production fallback behavior were not tested. Host-observed maximum batch durations ranged from 56.9 to 59.5 ms at N=18 and 274.1 to 288.1 ms at N=19; these are not GPU watchdog or cancellation bounds. Candidate sources and the identity-checking runner and raw logs are session artifacts, not a persistent repository benchmark.

## Byte-index shared-board investigation (2026-12-19)

An independent disposable candidate encoded board rows as byte-sized column indices rather than 32-bit one-hot values to reduce shared memory and potentially raise occupancy. The candidate also modified its local-board fallback, which was not tested; it was not integrated. A one-DLL overlay ensured that only `NQueen.Gpu.dll` differed from the baseline output. Both versions matched canonical All and Unique counts at N=4–12, 16, 18 and 19; N=20/21, cancellation, mixed shares and other accelerator paths were not tested.

On RTX 4060 / driver 610.88, ILGPU 1.5.3, Release, baseline `319d16a`, depth 6, 32,768 tasks/batch and 100% GPU share, six fresh processes per build/mode were interleaved at each N. Loaded GPU assembly path and backing-file hash were checked. Counter times include task generation, allocations, copies, compilation/warm-up, synchronized batches and aggregation, but exclude CUDA initialization and process startup. Desktop load was not isolated.

| N / mode | Baseline mean (range), ms | Candidate mean (range), ms | Change |
|---|---:|---:|---:|
| 19 All | 6,242 (6,213–6,271) | 6,569 (6,530–6,618) | +5.24% |
| 19 Unique | 6,234 (6,210–6,251) | 6,574 (6,525–6,624) | +5.46% |
| 18 All | 1,058 (1,054–1,062) | 1,123 (1,116–1,131) | +6.13% |
| 18 Unique | 1,060 (1,053–1,071) | 1,121 (1,113–1,133) | +5.72% |

Two N=19 All Nsight Compute replay captures, first and 17th full batches, showed achieved occupancy of 25.30–27.92% baseline versus 39.35–42.82% candidate and roughly 22% more executed warp instructions in the candidate. A further matched source-counter capture of those batch positions reported approximately two-way shared-memory conflicts on two hot candidate byte operations versus one-way on corresponding baseline word operations; the reported metric does not mean every warp had a conflict. Extra integer, logic and shift operations and excessive shared wavefronts are plausible contributors, but the samples lack C# line attribution and cannot quantify causes of the slowdown. Profiled processes were stopped after capture and did not count a complete board; separate unprofiled runs above verified counts. Host-observed maximum batch ranges at N=19 were 271.4–284.7 ms baseline and 285.0–315.3 ms candidate; these are not watchdog measurements or cancellation bounds. No driver settings were changed.

A separate matched depth comparison at 8,192 tasks/batch found N=19 depth 5 about 8.8% faster than depth 6 but with approximately 6.2 times longer maximum host-observed batches; depth 5 remained about 38% slower than the default depth 6 / 32,768 configuration. Three fresh processes per configuration and mode matched canonical All and Unique counts. Different depths change task distribution and do not isolate a cause. No production change is justified by these samples.

Commands, raw timing and profiler evidence, candidate patch and build identities are preserved in `D:\repos\Code\nqueen-gpu-next-evidence-20261219`. Results do not rule out different board representations or scheduling.

## Prefix granularity and selective splitting (2026-12-19)

On RTX 4060 / driver 610.88, ILGPU 1.5.3, Release, merged baseline `29fe9ff`, two fresh-process N=19 All runs at depth 6 / batch 32,768 took 6.247 and 6.228 s counter time; depth 5 / batch 8,192 took 8.652 and 8.686 s. All returned 4,968,057,848. Maximum host-observed batches were 273–277 ms versus 711–713 ms. One depth 6 / batch 8,192 run took 9.514 s, so the matched-batch depth comparison was not replicated. CUDA initialization was excluded, desktop load uncontrolled, and these small samples do not isolate depth from batch size or establish watchdog safety. No N=20/21, Unique or cancellation test was run in this comparison.

A separate CPU-only study measured DFS node visits for all depth-5 prefixes at N=14/15/16 (16,645 / 26,894 / 45,025 tasks). A three-level legal-child count had Spearman correlations of 0.760 / 0.675 / 0.695 with visits and recalled 45.0% / 39.9% / 35.7% of the actual heaviest tenth. The heaviest tenth contained about 20–21% of visits. Per-prefix All/Unique counts matched the production CPU counter and aggregates matched canonical counts, but the harness reused the production symmetry classifier. At N=16, selectively splitting the score-selected tenth added 26,818 tasks (about 60%); a crude 32-lane maximum-visit proxy was 0.18% worse than unsplit depth 5. This proxy is not a GPU timing and ignores scheduling, memory and setup costs. Do not implement this specific predictor/split on this evidence; other predictors and split policies remain untested. No production change was made.

The external [nqueens-cpu-vs-gpu project](https://github.com/lepned/nqueens-cpu-vs-gpu) reports 25.5 s N=21 All and 25.6 s Unique on RTX 5090, excluding CUDA initialization, with correct counts. Its documented border-oriented decomposition and persistent task scheduling differ from this code; its hardware and measurement conditions are not matched to ours. Our earlier border, queue and reduction experiments are described below; no third-party source was copied. Detailed local harness and raw evidence are preserved separately at `D:\repos\Code\nqueen-gpu-prefix-evidence-20261219`.

## RTX 4060 shared-board integration and experiment (2026-12-19)

At the time, the production counter used a shared DFS board in the 64-thread CUDA kernel selected for the exact `NVIDIA GeForce RTX 4060` name; the later 32-thread change is described above. The experiment was based on baseline `ce2a713`; the hypothesis from the kernel profiles was that moving the per-thread board out of local memory might help. The previous packed shared-stack experiment was slower and used a different design. The kernel keeps the existing shared alternatives stack and adds a `uint[MaxN * 64]` shared board, indexed as `row * 64 + lane`. Prefix initialization, placement, backtracking and every `Classify` board access use the board stride and lane. The 128-thread shared-stack path and local kernel retain local boards using stride 1/lane 0; their logical operations are equivalent. The 64-thread capability requirement doubles from `21 * 64 * 4 = 5,376` to `10,752` shared bytes per group, alongside the existing CUDA and thread/group limits. If the selected shared path fails the capability guard, the existing local-memory kernel is used; there is no silent CPU fallback. Simulated capability limits exercised counter routing and CUDA fallback on RTX 4060; automatic fallback on an actual insufficient-capability device was **not tested**.

### Correctness and scope

Release test project build succeeded with 0 warnings/errors after restoring missing worktree assets. `NQUEEN_TEST_CUDA=1` and the built xUnit executable's two `-class` filters ran **32/32**, no failures or skips: 20 `GpuSharedStackLaunchTests` cases including CUDA 64/128 partial groups, deep N=21 **single-prefix** All/Unique, mixed shares/progress and batch cancellation; and 12 `GpuSymmetryCounterTests` cases, primarily on its explicitly selected CPU accelerator. The N=21 prefix expected 8 All / 1 Unique; that prefix test is not a full enumeration. A subsequent focused CUDA-configured run passed **34 tests**, including direct CUDA local-kernel fallback launches, and a separate CPU-focused guard run passed **19 cases**, including resource boundaries. After a corrected Release rebuild, the CUDA-configured suite passed **681/681** tests; an earlier **667-test** run used stale binaries and is not evidence for the updated tests. The initial focused 34-test CUDA result was correct after rebuilding. Selector logic and the direct fallback launch were tested separately, not end-to-end on an actually insufficient-capability device. CUDA cancellation was exercised at N=10, and one N=21 cancellation sample was measured as described below. The earlier 32-test command was (external 120-second process limit):

```powershell
$env:NQUEEN_TEST_CUDA='1'
dotnet NQueen.UnitTests\bin\Release\net11.0\NQueen.UnitTests.dll -class NQueen.UnitTests.Tests.Solver.GpuSharedStackLaunchTests -class NQueen.UnitTests.Tests.Solver.GpuSymmetryCounterTests -parallelMode none -reporter verbose -noColor -stopOnFail
```

On RTX 4060, both assemblies matched canonical counts for N=4–12, 16, 19 and 20 in both modes. In N order 4,5,6,7,8,9,10,11,12,16,19,20: All = `2, 10, 4, 40, 92, 352, 724, 2,680, 14,200, 14,772,512, 4,968,057,848, 39,029,188,884`; Unique = `1, 2, 1, 6, 12, 46, 92, 341, 1,787, 1,846,955, 621,012,754, 4,878,666,808`. Full N=21 candidate counts were subsequently validated as described below; the baseline was not rerun at N=21 for a matched comparison. No actual insufficient-capability device was tested, and other devices were not performance-tested. The observed performance mechanism is **not proven**.

### N=21 candidate validation

On the RTX 4060 / driver 610.88, candidate `631a0b5` (based on `ce2a713`) returned both canonical N=21 counts with depth 6, 100% GPU share and 32,768-task batches. Each run used 2,778,575 tasks and 85 batches. The actually loaded candidate GPU assembly path and SHA-256 were verified; the hash was `AE5DE18FC15BFFC54978269FCD428533646BB217C985A42445A6F87C3A99C64B`.

| Mode | Count | Counter (s) | CUDA init (ms) | Wall (s) | Host-observed max batch (s) | Average GPU load |
|---|---:|---:|---:|---:|---:|---:|
| All | 314,666,222,712 | 371.413 | 347 | 373.002 | 7.963 | 97.58% |
| Unique | 39,333,324,973 | 369.110 | 155 | 369.951 | 8.0672 | 97.46% |

Counter timings exclude CUDA initialization; GPU load averages include startup and were uncontrolled. Each process had a 1,200-second timeout and a 300-second silence warning that was **warning-only**; neither timed out or required a retry. A locale-parser issue was corrected with raw output preserved. These were single candidate runs, not matched baseline comparisons; host-observed batch times do not establish display-driver watchdog safety. The tested candidate was built before the later guard-helper extraction; that extraction leaves the execution path semantically unchanged. The N=10 CUDA cancellation test is separate from the N=21 measurement below.

### N=21 cancellation sample

A separate N=21 All cancellation run used the original pre-guard-extraction candidate `631a0b5` and verified the loaded `NQueen.Gpu.dll` SHA-256 `AE5DE18FC15BFFC54978269FCD428533646BB217C985A42445A6F87C3A99C64B` on an RTX 4060 / driver 610.88, depth 6, 100% GPU share and 32,768-task batches. Cancellation was requested during batch 26 after batch 25 completed. The call raised `OperationCanceledException` and returned no count; the interval from request marker to exception was **4.333997 s**. The marker immediately preceded the console write and `Cancel`, so the interval includes logging and is not a pure cancellation-call-to-exception measurement. Batch 26 host synchronization took **4.590948 s**; total counter time until exception was **96.329 s**. Sampled GPU load averaged **95%**. The process had a 240-second hard timeout, exited successfully, and did not retry. This is one sample, not a worst-case bound or cancellation guarantee; host-observed batch times do not establish display-driver watchdog safety. The harness and raw run evidence are in session artifacts under `n21-cancellation-latency-20261219`.

### Follow-up: simulated fallback and shorter batches

A test-only shared-memory cap exercises actual counter selection and launch on the RTX 4060. With 10,751 bytes it selected the local CUDA fallback, and with 10,752 bytes it selected the 64-thread shared kernel; both returned canonical N=10 All and Unique counts. The rebuilt CUDA-configured focused suite passed 50/50 and the full unit suite passed 685/685. This simulates the resource limit, not a different physical device.

One N=21 All run at 8,192 tasks per batch timed out after 510 seconds without a result. A monitored retry using the same candidate GPU assembly and an instrumented harness completed 267 of 340 batches by 512.7 seconds and returned 314,666,222,712 after 558.373 seconds counter time (559.477 seconds process wall), with a 3.200-second maximum host-observed batch. The earlier 32,768 run took 371.413 seconds with a 7.963-second maximum. These are single runs at different times with different instrumentation, not a controlled comparison. The retry used candidate `631a0b5`, not the later test seam. An 8,192-task cancellation observation requested cancellation 250 ms after batch 100; batch 101 took 1.339 seconds and the request-marker-to-exception interval was 1.088 seconds, with no count returned. Neither cancellation sample is a worst-case bound. Raw logs, telemetry and harness are preserved in session artifacts under `n21-8192-retry-20261219-164055`.

No batch-size change is justified by these limited observations. The simulated routing and existing direct kernel tests reduce fallback risk, but other devices remain untested. [Microsoft's WDDM documentation](https://learn.microsoft.com/en-us/windows-hardware/drivers/display/timeout-detection-and-recovery) describes a default two-second preemption wait. Host-observed batch durations are not preemption waits and prove neither a timeout nor safety; reducing batch size cannot bound an individual prefix. No driver timeout settings were changed.

### Build identity and conditions

Detached baseline and candidate Release spike builds were placed in separate immutable-by-convention artifact directories. The `DOTNET_STARTUP_HOOKS` assembly-load callback checked the **actually loaded** `NQueen.Gpu` path and backing-file SHA-256 against the expected values on every process; the confirmation additionally compared an all-artifact file-hash manifest before and after each run. Hashes:

| Variant | `NQueen.Gpu.dll` SHA-256 |
|---|---|
| Baseline | `F0A5EB0907EDCBE741CE8768F50F0796591EA0C4E89A8AE549FCE800F6DB6EC2` |
| Candidate | `AE5DE18FC15BFFC54978269FCD428533646BB217C985A42445A6F87C3A99C64B` |

Windows 11 Pro build 10.0.26300, Intel i7-14700K, RTX 4060 8,188 MiB, driver 610.88, ILGPU 1.5.3, .NET SDK 11.0.101. Each invocation was a fresh process with `--depth=6 --gpu-percent=100 --batch-size=32768 --skip-cpu-baseline` and `--unique` for Unique. Counter time includes generation, allocation, transfers, compilation, synchronized kernels and aggregation; CUDA initialization is excluded and separately shown. Host-observed synchronized batch sum/max exclude warm-up and include host/driver scheduling; they are not kernel-only profiling or watchdog-safety guarantees. Wall time includes process startup and CUDA initialization; confirmation wall also includes harness sampling/cleanup overhead. Timings are rounded by the spike to milliseconds (batch max to 0.1 ms); small uncontrolled samples cannot establish a statistically certain gain.

Builds were produced separately from their worktrees using `dotnet build NQueen.GpuSpike\NQueen.GpuSpike.csproj -c Release -o <artifact-dir> --nologo --ignore-failed-sources`. Representative process invocation, with `DOTNET_STARTUP_HOOKS`, `EXPECTED_GPU_PATH` and `EXPECTED_GPU_SHA256` set to the corresponding absolute artifact paths/hash:

```powershell
dotnet <artifact-dir>\NQueen.GpuSpike.dll 19 --depth=6 --gpu-percent=100 --batch-size=32768 --skip-cpu-baseline [--unique]
```

`[--unique]` is optional, not a literal argument. The initial validation ran small boards for baseline All, baseline Unique, candidate All, candidate Unique, then N=19 validation in the order shown below. N=19 used 1,158,842 tasks and 36 batches in every run; counts were as above. Table order is actual process order. All rows exited 0 with verified loaded assembly identity. `B` = baseline, `C` = candidate, `A` = All, `U` = Unique. Values are milliseconds; wall is seconds. The initial series had a 60-second external per-process timeout, no timeouts or retries. Before/after GPU utilization was sampled only, not controlled: measured-series boundary readings were 31–100% (often 100%, including residual activity), memory 2,385–2,388 MiB, temperature 46–59°C. Initial pre-run reading was 8% GPU, 13% memory utilization. Desktop load was uncontrolled.

### Initial N=19 series

| # | Phase | Build/mode | Init ms | Counter ms | Batch sum ms | Batch max ms | Wall s |
|---:|---|---|---:|---:|---:|---:|---:|
| 05 | validation | B/A | 128 | 6490 | 6178 | 283.5 | 6.754 |
| 06 | validation | C/A | 143 | 6271 | 5953 | 277.7 | 6.518 |
| 07 | validation | C/U | 142 | 6325 | 6004 | 285.4 | 6.583 |
| 08 | validation | B/U | 131 | 6414 | 6107 | 273.7 | 6.688 |
| 09 | measurement | B/A | 136 | 6423 | 6121 | 275.3 | 6.685 |
| 10 | measurement | C/A | 166 | 6291 | 5996 | 278.5 | 6.674 |
| 11 | measurement | C/U | 134 | 6259 | 5955 | 273.5 | 6.499 |
| 12 | measurement | B/U | 131 | 6488 | 6173 | 286.7 | 6.727 |
| 13 | measurement | C/A | 147 | 6232 | 5937 | 273.4 | 6.486 |
| 14 | measurement | B/A | 137 | 6397 | 6071 | 280.5 | 6.662 |
| 15 | measurement | B/U | 139 | 6435 | 6121 | 288.6 | 6.675 |
| 16 | measurement | C/U | 150 | 6244 | 5948 | 282.0 | 6.524 |
| 17 | measurement | B/A | 141 | 6418 | 6112 | 291.6 | 6.659 |
| 18 | measurement | C/A | 136 | 6244 | 5944 | 275.1 | 6.527 |
| 19 | measurement | C/U | 145 | 6283 | 5986 | 281.9 | 6.533 |
| 20 | measurement | B/U | 192 | 6452 | 6156 | 296.5 | 6.751 |

The measurement-only initial mean candidate counter was 2.45% lower for All (6,255.7 vs 6,412.7 ms) and 3.04% lower for Unique (6,262.0 vs 6,458.3 ms). Two earlier N=4–16 baseline-All process attempts produced correct `[OK]` outputs but the harness stopped on a locale thousands-separator parsing error; these were preserved separately and excluded. UTF-8 parsing was corrected before the listed series.

### Independent confirmation

The confirmation used the same unchanged binaries and a different balanced fresh-process order. Four non-overlapping idle GPU utilization snapshots, three seconds apart, were 6%, 0%, 8%, 3% (memory utilization 13%, 13%, 12%, 12%; 2,387 MiB used; 40–41°C; P8, 210 MHz). GPU and system CPU utilization were sampled at approximately two-second intervals during each process; samples across the series spanned GPU 0–100%, temperature 41–59°C, clocks 210–2,805 MHz, CPU 4.3–15.2%. These ranges include startup/teardown and do not establish controlled load. Each process had a 120-second external timeout; no timeout, device failure or retry occurred. All processes exited 0 with verified loaded identity and expected count. N=19 task/batch counts were 1,158,842/36; N=20 1,879,998/58. Table order is process order **within each N stage**. Init/counter/batch values are ms; wall is seconds.

| N | # | Build/mode | Init ms | Counter ms | Batch sum ms | Batch max ms | Wall s |
|---:|---:|---|---:|---:|---:|---:|---:|
| 19 | 01 | C/U | 154 | 6235 | 5944 | 283.6 | 6.505 |
| 19 | 02 | B/U | 145 | 6436 | 6139 | 281.5 | 6.687 |
| 19 | 03 | B/A | 157 | 6464 | 6164 | 293.5 | 6.729 |
| 19 | 04 | C/A | 146 | 6369 | 6055 | 283.8 | 6.695 |
| 19 | 05 | B/U | 162 | 6457 | 6134 | 289.4 | 6.773 |
| 19 | 06 | C/U | 130 | 6219 | 5913 | 278.3 | 6.476 |
| 19 | 07 | C/A | 132 | 6218 | 5930 | 276.0 | 6.467 |
| 19 | 08 | B/A | 145 | 6391 | 6094 | 282.1 | 6.696 |
| 19 | 09 | C/U | 131 | 6226 | 5933 | 278.5 | 6.465 |
| 19 | 10 | B/U | 131 | 6367 | 6072 | 281.2 | 6.606 |
| 19 | 11 | B/A | 134 | 6418 | 6119 | 279.1 | 6.721 |
| 19 | 12 | C/A | 137 | 6314 | 6027 | 291.2 | 6.563 |
| 20 | 01 | B/A | 202 | 48237 | 47811 | 1534.9 | 48.565 |
| 20 | 02 | C/A | 235 | 45449 | 45058 | 1404.2 | 45.872 |
| 20 | 03 | C/U | 134 | 45520 | 45138 | 1441.0 | 45.808 |
| 20 | 04 | B/U | 147 | 47925 | 47563 | 1504.7 | 48.183 |
| 20 | 05 | C/A | 132 | 45529 | 45166 | 1440.7 | 45.838 |
| 20 | 06 | B/A | 141 | 47895 | 47526 | 1462.4 | 48.154 |
| 20 | 07 | B/U | 141 | 48111 | 47745 | 1475.6 | 48.374 |
| 20 | 08 | C/U | 144 | 45485 | 45115 | 1408.3 | 45.754 |

Confirmation mean candidate counter times were 1.93% lower for N=19 All (6,300.3 vs 6,424.3 ms), 3.01% lower for N=19 Unique (6,226.7 vs 6,420.0 ms), 5.36% lower for N=20 All (45,489.0 vs 48,066.0 ms), and 5.24% lower for N=20 Unique (45,502.5 vs 48,018.0 ms). The first N=20 baseline All process returned the canonical count and exit 0, but its parser did not accept the locale thousands separator in `max-batch`; the runner stopped, its original raw output/metadata were preserved, an independent correction verified its count and identity, and the remaining sequence resumed without rerunning that process. The initial test attempt with unsupported MTP options ran zero tests; the supported direct xUnit command above was then used. The first no-restore build reported `NETSDK1004` for missing assets; the subsequent build restored assets and passed.

Session artifacts (not permanent repository files): `C:\Users\ramin\AppData\Local\Microsoft\VisualStudio\CopilotCli\session-state\files\gpu-shared-board-experiment`, with initial `logs`, the baseline/candidate binaries, hook and `run.py`; independent confirmation is under `confirmation-20261219` with raw `.stdout.bin`, per-process JSON samples, `environment.txt`, `manifest.json`, and `run-confirmation.py`. The initial runner overwrites its named logs if rerun; preserve them first. Confirmation refuses to overwrite completed logs. Actual assembly paths in each raw log and the manifest identify the artifacts.

**Next before any integration:** keep the PR draft pending validation. Deliberately validate automatic fallback on an actual insufficient-capability device, cancellation latency variability and batch/display-driver safety under suitable limits, and other accelerator/device paths; repeat controlled measurements and use device profiling to test the mechanism. The single N=21 runs do not establish watchdog safety or a matched performance gain. Avoid treating this isolated candidate as already shipped.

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

### Production All plus CPU rotations (2026-12-19)

To isolate Burnside's CPU rotation overhead from the older reflection-All prototype, the current Release `NQueen.GpuSpike --verify-solver` path was run at N=19 using the production CUDA All and Unique counters. Three fresh processes per mode were interleaved All / Unique. RTX 4060, driver 610.88, ILGPU 1.5.3, CUDA initialization included; process startup excluded. Desktop load was uncontrolled.

| Mode | Solver elapsed (ms) | Returned count |
|---|---:|---:|
| Production All | 6,460 / 6,431 / 6,366 | 4,968,057,848 |
| Production Unique | 6,411 / 6,416 / 6,398 | 621,012,754 |

Every solver result matched its expected canonical count. The separately timed CPU rotation counter returned R90=0 and R180=44,184 in 27.171 ms (including rotation setup/traversal, excluding process startup). Applying `Unique = (All + 2 * R90 + R180) / 8` to the actual GPU All result gives 621,012,754 with zero remainder. The resulting All-plus-rotation estimate is 6.446 s (6.419 s mean All solver + 0.027 s CPU rotations), versus 6.408 s mean production Unique solver: an estimated 38 ms / 0.6% slower. This is a composition of separate timings, not a measured integrated implementation; the sample is small and the difference is below the All-run range. It establishes correctness and negligible CPU rotation cost, but no Unique speedup. The user's GUI timings (6.1 s Unique / 6.9 s All) are not directly comparable to this console solver timing. N=20/21, cancellation, and an integrated implementation were not tested; production code is unchanged.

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

At the time of this investigation, the CUDA kernel stored saved DFS alternatives in shared memory, indexed by row and thread within a group. The then-current RTX 4060 path used 64 threads per group; other capable CUDA devices used 128. Board state was thread-local. Later shared-board and 32-thread changes are described above. Devices that do not meet the shared-kernel capability checks and other accelerators retain the local-stack kernel. Batches, task mapping, progress and cancellation checks remain in the counter. The shared stack used 5,376 bytes per 64-thread group or 10,752 bytes per 128-thread group. A fixed batch size does not guarantee display-driver safety or cancellation latency.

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

The 64-thread variant was promising on this RTX 4060, but one device cannot establish a portable default. Production initially selected 64 only when ILGPU reported the exact device name `NVIDIA GeForce RTX 4060`; the later 32-thread experiment and integration are described above. CUDA devices with other names and all non-CUDA accelerators retain their existing 128-thread shared kernel or local-stack fallback as appropriate. An exact-name match intentionally fails closed if the runtime uses a different name. The data do not establish why 64 was faster, and do not prove cancellation latency or driver-watchdog safety. Isolated experiment builds remain in session storage, not as a persistent repository benchmark.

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
