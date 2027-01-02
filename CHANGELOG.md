# Changelog

All notable changes to this project are documented here.

---

## [Unreleased]

### GPU responsiveness observations (2027-01-02)

- Record the user's unprofiled N=19, N=20 and N=21 GPU All / CountOnly / Hide results and their report of no responsiveness issues. Counts matched; these observations do not establish that the intermittent issue is fixed or determine its cause. Document that Nsight permits concurrent sessions and that snapshots or cooperative locks cannot establish exclusive ownership against independent processes.

### GPU timeline control (2027-01-02)

- Add an opt-in CPU supervisor observer that borrows the exact retained Job handle for descendant membership checks and requires verified cleanup. Inert-process tests check a descendant and an unrelated process; this does not establish profiler ownership or authorize GPU work.
- Exercise invocation-bound Nsight start, held inert CPU worker, deferred stop, verified Job cleanup, matching report finalization and empty session enumeration. The exported report contains two thread records for the worker PID. This does not prove exclusive session ownership, CUDA tracing or GPU cleanup; no CUDA workload ran and profiler metadata may include GPU identity.
- Add a non-authorizing session-binding building block: create a fresh reservation, require a matching owner acknowledgement and verified Job cleanup before invoking reconciliation, and fail closed on errors. Tests use fake callbacks and an inert CPU worker; this does not establish actual Nsight session ownership or implement a live launcher. No GPU work ran.
- Add opt-in retained-Job membership and zero-active-process verification to the CPU supervisor, with bounded failure handling and inert nested-Job tests. Existing callers retain their behavior. Profiler-session ownership, escaped or externally created processes, GPU cleanup and live readiness remain unproven; no GPU work ran.
- Distinguish incomplete supervisor cleanup from other supervision errors while retaining the original failure as the exception cause. This is a failure signal, not proof of profiler-session or native GPU cleanup; the live launcher remains blocked.
- Prepare an optional, bounded named-session stop after validated completion hold and before supervised worker termination. CPU-only protocol, helper and inert-worker checks cover ordering and failures; an interactive Nsight CPU control successfully stopped and finalized while its worker was held. Session ownership and failed-setup cleanup for a live launcher remain unresolved, so no additional CUDA control ran and existing locks remain unchanged. The profiler may query GPU metadata even without a CUDA workload.
- Record one user-approved supervised 32-thread CUDA control captured by Nsight Systems: launch-to-kernel correlation and expected readback were observed, with supervisor job cleanup. Nsight warned of potentially incomplete CUDA trace data; solver behavior, desktop responsiveness and the cause of the reported blockage remain unverified. Locks were restored and temporary unlocked artifacts removed.

### Offline telemetry interpretation (2026-12-29)

- Summarize the inconclusive GPU-blockage investigation, distinguish sampled warp activity from desktop responsiveness, and record a future CUDA-timeline review and tool-availability check. No GPU query or live run was performed.
- Review PDH raw-counter semantics: the current collector's local collection timestamp and uninterpreted raw fields do not expose a documented GPU Engine utilization window, so they cannot prove kernel overlap. Record app-aware CUDA kernel timing as the more direct future source, with system-wide coverage and desktop correlation still separate requirements. No GPU or profiler query ran.

### In-flight diagnostic preparation (2026-12-23)

- Add an offline N=10 pilot patch that cross-checks fresh NVIDIA/DXGI adapter identity against selected CUDA UUID/LUID before setup, before first launch and after completion, persisting create-new snapshots. CPU-only mismatch tests cover the comparison; helper trust, actual adapter observation, GPU activity and authorization remain unverified. Document the evidence required to establish a utilization measurement interval; no GPU work ran.
- Add a CPU-only N=10 readback verifier for interleaved host inputs and separate device-array captures, with CI-tested corruption and mapping checks. No actual GPU readback, provenance, device identity or authorization is established.
- Add an offline N=10 pilot patch that checks selected CUDA UUID and identity continuity and persists device input/map readbacks. CPU-only failure checks and locked synthetic stages passed; independent adapter binding, actual CUDA execution and telemetry attribution remain unverified. Locks remain in place; no GPU work ran.
- Add an N=10-only scope patch for the locked experimental controller and GPU entry, layered on the deadline and bounded-health patches. Offline checks passed for four real CPU-synthetic stages, hard locks, scope rejection, deadlines and health failures. No GPU work ran; the patched copy is not authorized or ready for a live pilot.
- Review retained telemetry and define a proposed N=10-only pair-domain correctness gate: existing owner-only raw records and queue evidence cannot establish PDH utilization intervals or competing-work attribution. The gate separates measurable correctness from safety policy; it does not unlock or authorize a pilot. No GPU work or new trace occurred.
- One separately approved N=19 desktop-observation run returned `4,968,057,848` in 12.666 seconds. Its 10.827-second final collection exceeded the former 10-second limit and completed the supervisor handshake and observed job cleanup; this live run exercised the interval fix. The user reported no desktop lag or freezing; this subjective observation is not a safety guarantee. GPU attribution and native cleanup remain unverified. No retry or trace occurred; locks were restored, the Release worker rebuilt locked, and 34 focused Python tests passed. Evidence remains local at `Results\desktop-responsive-n19-20261223-1444`.
- One approved N=19 All/Hide/CountOnly solver check returned `4,968,057,848` in 12.40 seconds and completed the supervisor handshake and observed job cleanup. Its final collection span was 9.744 seconds, below the former 10-second limit, so this live run did not exercise the fixed over-limit case; at that point the case had only synthetic coverage. Outcome remains inconclusive for GPU attribution. No retry occurred; locks were restored, the Release worker rebuilt locked, and 34 focused Python tests passed. Evidence remains local at `Results\solver-interval-check-20261223-1436`.
- Offline analysis of the retained N=19 ETW trace linked 36 worker queue-start/stop pairs to the matching NVIDIA adapter; their observed packet lifetimes ranged from 7.29 to 260.48 ms. A 77.44 ms gap between recorded desktop present events overlapped the longest packet; a 200.50 ms gap also occurred in the pre-dispatch comparison window. These are not kernel execution or displayed-frame latency measurements and do not establish causation or user-perceived responsiveness. No new GPU work occurred; the original failed supervisor outcome and attribution limitations remain unchanged.
- Fix cumulative final-collection validation in the Python coordinators and C# protocol peers: retain the 0.5–10-second initial baseline limit, but allow a fresh, advancing final snapshot up to the existing session deadline (40 seconds for the fixed worker, 110 for the solver). Synthetic tests cover an 11-second cross-language pipe/job exchange and the session-limit and continuity boundaries. This does not change the previous failed trace outcome, prove PDH measurement intervals, or authorize GPU work; locks remain unchanged.
- One separately approved N=19 All/Hide/CountOnly solver attempt was captured with WPR GPU and desktop profiles. The worker returned the canonical `4,968,057,848` in 13.56 seconds, but the supervisor rejected the final 11.46-second collection span against its 10-second limit; the completion handshake and supervisor-observed job cleanup were not recorded. The worker PID was absent at a later check. The analyzed relogged ETL reports zero lost events/buffers, not an independent original-recording loss measurement, and contains lost-event records attributed to another logger and unresolved-provider events. Owner-PID GPU queue events and desktop composition events align with the host dispatch window; kernel attribution, PDH intervals and desktop responsiveness remain unverified. No retry occurred. Source locks were restored, the Release worker rebuilt locked, and 4 executable-lock plus 19 coordinator tests passed. Protected local evidence: `Results\solver-etw-20261223-1347`.
- Two explicitly approved live attempts released the fixed single 32-thread CUDA kernel once each and returned all expected values. Native PDH returned 13 instances for the diagnostic PID in both; one 3D sample read 0.7545% and 2.6398%, respectively, but intervals are unverified and attribution to the kernel is not established. The first attempt exceeded the 15-second deadline; after increasing process/protocol budgets to 45/40 seconds, the second completed post-sample acknowledgement and supervisor-observed job cleanup in 9.27 seconds. Both outcomes remain inconclusive and not authorized. Locks were restored and the Release diagnostic rebuilt locked; 34 focused tests passed. Protected evidence is retained locally at `Results\live-cuda-diagnostic-20261223-1223` and `Results\live-cuda-diagnostic-20261223-retry1`.
- A third separately approved one-kernel RTX 4060 diagnostic returned the expected values and completed supervisor-observed cleanup. Nine raw-PDH samples each contained 416 selected-adapter and 13 owner instances; one post-synchronization 3D reading was 0.156894%. Raw local FILETIME tracked the collector's local log time closely in eight of nine samples (one was about 88 ms earlier), but no utilization interval or kernel overlap was established. Outcome remains inconclusive/not authorized. Locks were restored, the Release executable rebuilt locked, and 32 focused Python plus 27 focused .NET tests passed. Protected evidence is retained at `Results\live-cuda-diagnostic-20261223-1305-raw-pdh`.
- Add an independently locked protected streaming entry point reusing the existing evidence-directory preflight. Existing unprotected entry points remain available; complete evidence sealing, validated sample intervals and GPU cleanup guarantees remain unresolved. No CUDA locks were changed in the committed implementation.
- Exclude `NQueen.Gpu` from coverage instrumentation to prevent ILGPU kernel compilation failures; tests still run, and the published report already excludes that assembly. Keep per-project coverage files separate so they cannot overwrite each other. The fast test gate is unchanged.
- Extend native streaming evidence with bounded raw PDH arrays correlated to formatted instance sets; persist owner-only raw status, local FILETIME collection timestamp, first/second values and multi-count. The timestamp is not a proven measurement interval. Focused native collector and streaming/CPU-bootstrap tests passed (7/7 and 16/16); no GPU query or workload ran.
- Add a separately locked supervised production-solver path for exactly N=19 All/Hide/CountOnly. In one user-approved attempt it returned the canonical `4,968,057,848` in 11.83 seconds including initialization, using 1,158,842 GPU tasks across 36 synchronized batches; selected CUDA/adapter identity matched before setup, after warm-up and after dispatch, and supervisor-observed job cleanup completed. Eighteen samples each contained 416 selected-adapter and 13 owner-PID instances with valid statuses; ten positive 3D collection readings (57.38–100%) were timestamped within the host dispatch window and one 44.19% reading after it. PDH measurement intervals remain unverified, so no kernel overlap or causal attribution is claimed. Evidence is retained locally at `Results\supervised-solver-n19-20261223-132327`. No retry occurred; both locks were restored and the Release executable rebuilt locked (0 warnings/errors). Focused CPU-only checks passed: 19 coordinator, 4 locked-executable, 9 owned-CUDA bootstrap, 2 synthetic pipe/job, 15 GPU-counter and 20 solver-routing tests. The 120/110-second limits are best effort, and the production warm-up/setup precedes baseline collection.
- Exercise the native streaming PDH reader against a real Windows CPU wildcard rate counter, including formatted/raw arrays and query closure. This CPU-only control does not validate GPU counter discovery, timing or CUDA coverage.
- Include the protected-directory helper in the offline diagnostic inventory. Older inventories no longer compare equal; this does not authenticate the helper or seal its execution.
- Add an opt-in protected locked-run entry point that runs the existing directory preflight before starting the locked worker; helper failures prevent worker startup. Existing supervisor entry points remain unchanged, and directory access, provenance, path races and live authorization remain unresolved.
- Add a standalone Windows evidence-directory preflight that creates a new directory with a protected current-user/SYSTEM ACL and verifies it; tests check synthetic files and actual locked-worker evidence. It does not enforce that the supervisor uses the directory, secure its parent, protect against privileged access or authorize live GPU work.
- Preserve CUDA supervisor failures alongside pipe-close, journal-close and failure-evidence errors, attempting both cleanup operations even if one fails. Locked-worker and synthetic coordination tests cover the paths without GPU work; cleanup remains best effort.
- Pass CUDA protocol configuration in an explicit child-only Windows Unicode environment instead of mutating the supervisor's process-wide environment. The remaining inherited environment is copied, not sanitized or sealed; CUDA and streaming locks remain unchanged. The diagnostic build and 41 focused Python tests passed without GPU queries or workloads.
- Report an unconfirmed adapter-observer process exit after termination, preserving the original observation failure alongside cleanup failure. Focused harmless-script tests exercise confirmed exit and simulated cleanup failures. This does not guarantee descendant or GPU cleanup; all live diagnostic locks remain unchanged.
- Add an offline, non-authorizing SHA-256 inventory and comparison for selected CUDA diagnostic scripts and top-level Release binaries. Evidence uses create-new output and explicitly remains inconclusive; it does not seal a launch, verify trusted origins, control evidence access, cover external runtimes/environment or eliminate file races. Focused inventory, locked bootstrap and synthetic end-to-end tests passed; the spike build succeeded. No GPU work or metadata query is performed.
- Exercise the actual Python streaming coordinator and C# protocol bootstrap together over a Windows pipe and supervised job using a separate synthetic worker, adapter and counters. Verify completion hold, correlated evidence, process termination and an identity-mismatch failure before release. Production locks remain unchanged; this does not validate live CUDA, native counters or GPU cleanup.
- Review executable/dependency provenance and cleanup limitations; sealing, evidence access, native-call deadlines and live risk acceptance remain open.
- Wire the streaming coordinator to the fixed CUDA executable and job supervisor behind the independent unconditional streaming lock and unchanged CUDA locks. The integrated path checks retained-owner identity, completion hold, outcome and job cleanup; synthetic exchanges and a real locked-rejection check do not validate live CUDA/collector behavior. No live GPU query or workload is authorized.
- Add an independently and unconditionally locked, **unwired** CUDA streaming coordinator prototype. Synthetic protocol tests exercise retained-owner binding, independent adapter comparison, streaming baseline, readback validation and failure handling; the actual CUDA executable still stops at lock rejection. No live collector, GPU counter query or CUDA workload is exercised.
- Attach the actual CUDA diagnostic to a fixed job/pipe supervisor for **locked rejection only**. Parent and worker verify pipe ownership, preserve run-bound evidence and reject unexpected output or status; the parent verifies the untouched outcome marker and observes job cleanup. All CUDA locks remain unconditional: this does not exercise the streaming collector, adapter observer, CUDA initialization or a GPU kernel.
- Connect the existing host orchestration to bounded worker/collector identity-ready, baseline-ready, single-release and completion messages, correlated flushed evidence, and an actual job-owned **CPU-only** bootstrap with retained-handle/pipe-peer checks. Native PDH streaming provider code exists; its native calls were tested with a fake API, not a GPU query.
- Reserve run-bound worker/outcome evidence in the parent before pipe/process creation; stale evidence and reservation-flush failures block startup. Journal worker hold-send intent, entry and failures without treating a worker outcome as successful supervision/cleanup.
- Correct startup ordering to **identity validation → preparation → fresh selected-device/adapter reads and verification → baseline request → single release → launch**. Preparation may itself cause GPU activity (context/accelerator creation, compilation or transfers); missing owner counters after setup still fail inconclusive without release or retry.
- Re-read selected-device and adapter identities after preparation and verify against pre-setup values before readiness/baseline/release. Changed identities, refresh errors or cancellation stop without launch and still dispose the backend; retain available refreshed observations in outcome evidence. Targeted fake tests cover both identity changes, both read errors and cancellation at each read boundary.
- Latest focused validation: **22/22** Visual Studio CUDA bootstrap tests and **19/19** Python streaming/combined integration and locked-bootstrap tests passed; the spike and synthetic worker builds succeeded. Previously, 50 Visual Studio and 42 Python diagnostic tests passed. Full suite and coverage were not rerun locally. No native GPU-counter query, CUDA initialization or GPU launch ran in this increment; all CUDA locks remain unconditional.
- **Not live-ready:** real CUDA worker/streaming collector coordination beyond lock rejection, real selected-device binding/adapter refresh, native rate-baseline/discovery behavior, kernel/sample interval overlap, attribution and provenance remain unverified. Native calls, filesystem flush and cleanup are not hard-bounded; explicit live review/risk acceptance is still required. This remains in-flight preparation, not a live-ready or authorized CUDA control.


- **Locked diagnostic evidence wiring**: connect the existing outcome runner to the private CUDA prototype behind its unconditional lock; the lock prevents file creation and CUDA setup, and the live path remains untested.

- **Locked diagnostic telemetry**: observe the supervisor-owned, still-locked diagnostic process with a retained handle and read-only collector; no CUDA workload runs and GPU attribution remains unverified.

- **Owned CPU telemetry**: observe a supervisor-owned inert CPU process using its retained handle and creation time, with read-only collection and liveness checks; CUDA attribution remains unverified.

- **Supervised read-only collector**: run the existing inert CPU-child telemetry collector under a Windows job and revalidate its report; CUDA process observation and dynamic discovery remain unverified.

- **Locked CUDA diagnostic executable**: add a separate executable that rejects arguments and exits at the existing unconditional host lock; direct and Windows job tests launch no GPU work.

- **Fixed CPU job supervisor**: connect the CPU-only diagnostic to the Windows process-supervision prototype, enforce fixed input and validate its exact result; this does not authorize or supervise CUDA.

- **Process-supervision prototype**: CPU-only tests exercise suspended startup, Windows job cleanup, capped output and deadlines with inert and CPU diagnostic workers; arbitrary commands are not restricted and no GPU use is authorized.

- **CUDA identity recheck**: a metadata-only CUDA and NVIDIA/DXGI comparison matched; ILGPU selection and GPU telemetry attribution remain unverified.

- **Read-only telemetry control**: three CPU-child samples returned 403 selected-adapter instances without observed path churn; CUDA visibility and dynamic discovery remain unverified.

- **Diagnostic outcome evidence**: exercise an unconnected single-use runner with fake backends that reserves a new evidence file before running and records the outcome, bounded readback and available device identity observations, including mismatches; it remains inconclusive and cannot authorize GPU work.

- **Diagnostic validation evidence**: distinguish readback and final identity verification boundaries in fake-backend host snapshots; incomplete verification remains inconclusive and cannot authorize GPU work.

- **Locked CUDA host sketch**: test single-use orchestration, failure boundaries, host phase timestamps and an unconnected create-new snapshot writer with a CPU-only fake backend. The real backend remains unconditionally locked and untested; no live execution is authorized.

- **CPU timeout control**: exercise the supervisor's timeout against a substituted, inert child and verify direct-child termination without retry; actual worker timeout, descendants and GPU cleanup remain unverified.

- **CPU diagnostic supervision**: add a separate CPU-only worker and fixed-command supervisor, with end-to-end and simulated failure tests in CI; the CUDA control remains unimplemented.

- **Adapter identity comparison**: parse adapter-probe-shaped observations and compare them with selected CUDA identity values in CPU-only tests; collection, freshness and live matching remain unverified.

- **Selected CUDA identity reader**: add an unconnected ILGPU device-handle metadata reader with fake-API tests; native interop, independent identity matching and live use remain unverified.

- **CPU diagnostic host**: execute and verify the fixed one-group kernel on ILGPU's CPU backend with a single-use host; no live GPU control is implemented.

- **One-launch diagnostic kernel**: add an unconnected 32-lane ILGPU write kernel and verify it on the CPU backend; the live control and its safety prerequisites remain unimplemented.

- **CUDA identity validation**: reject malformed or nil UUIDs, malformed or zero LUIDs and invalid node-mask or filter metadata in the metadata-only probe; validation was CPU-only.

- **ILGPU identity investigation**: document a source-based device-handle binding lead and enumeration limitations; no live identity binding or GPU control was performed.

- **Synthetic CUDA control protocol**: exercise ordering, supplied identity, output and fail-stop behavior in a CPU-only model; no GPU control or authorization is implemented.

- **GPU diagnostic proposal**: document an independently reviewed, unimplemented one-launch CUDA control and its safety and attribution limitations; neither execution nor a pilot unlock is authorized.

- **CUDA device identity control**: compare a single CUDA device's UUID and LUID with NVIDIA/DXGI metadata; GPU activity and attribution remain unverified.

- **CPU and GPU investigation**: document an inconclusive small-board scheduling control and CUDA driver compatibility guidance; no optimization or GPU attribution was established.

- **CUPTI local inventory**: found bundled DLLs in Nsight Compute without loading them; compatibility and GPU attribution remain unverified.

- **CUDA timing source assessment**: document CUPTI activity records as an untested option for owned-kernel timing; GPU counter coverage and competing-work attribution remain unverified.

- **CPU PDH query timing**: capture the first-counter query timestamp and document a post-reboot CPU-only comparison; GPU measurement intervals and attribution remain unverified.

- **CPU-only telemetry consistency**: reject synthetic or collected owner churn exceeding selected-adapter churn; GPU discovery and attribution remain unverified.

- **All-mode sample cap**: honor the configured positive display cap for CPU materialization and solution notifications below the lookup threshold.

- **Result snapshot protection**: expose retained solution references through a read-only collection so callers cannot change the snapshot independently of its count.

- **Result snapshot consistency**: infer solution counts from the retained snapshot, enumerating lazy solution sequences only once.

- **CPU in-flight cancellation**: skip final counting after canceled sample or visualization phases, preserve samples with an inferred count when needed, and suppress post-cancellation completion progress.

- **CPU pre-cancellation**: return an empty result without notifications when a CPU solver call is already canceled at dispatch, including fast and lookup paths; preserve input validation and GPU behavior.

- **CPU count cancellation controls**: test pre-canceled N=18 All/Unique calls and subsequent solver reuse; document six dedicated-thread observations and their limits. See `NQueen.Benchmarking/README.md`.

- **CPU depth-specialization experiment**: recorded matched N=18 results; no speedup was established, so the candidate was not merged. A separate baseline cancellation check was inconclusive. See `NQueen.Benchmarking/README.md`.

- **Benchmark discovery**: add a benchmark-local solution and document launching from its directory to avoid duplicate projects in preserved repository-level artifacts.

- **CPU benchmark count validation**: the focused All CountOnly benchmark checks its exact configuration against the canonical count before timing.

- **CPU benchmark investigation**: recorded a short in-process N=18 baseline and a non-destructive workaround for duplicate benchmark projects in local evidence; no solver improvement was established. See `NQueen.Benchmarking/README.md`.

- **CPU late-instance rate control**: observed an invalid first formatted rate for a newly started CPU process and a valid later sample; GPU rate behavior remains unverified. See `NQueen.GpuSpike/README.md`.

- **CPU-only telemetry timing**: reject sample timestamps that differ by more than one second from their monotonic arrival offsets; this diagnostic remains unsuitable for GPU authorization. See `NQueen.GpuSpike/README.md`.

- **CPU PDH rate baseline**: a fixed CPU counter needed a baseline before producing valid formatted values; documented local raw timestamps and a read-only post-wake adapter check. GPU timing and attribution remain unverified; see `NQueen.GpuSpike/README.md`.

- **Fresh GPU path observations**: eight read-only queries returned unchanged selected-adapter path sets; natural GPU-instance churn and PDH dynamic discovery remain unverified. No GPU workload ran; see `NQueen.GpuSpike/README.md`.

- **CPU-only PDH wildcard control**: a native raw-array query observed an owned process start and exit in three controls. GPU provider behavior, rate baselines and attribution remain unverified; see `NQueen.GpuSpike/README.md`.

- **Telemetry wildcard discovery limitation**: a CPU-only process control and PowerShell 7.7.1 source show that an ongoing `Get-Counter` query can miss new instances. The diagnostic now flags unverified discovery; the GPU pilot remains locked. See `NQueen.GpuSpike/README.md`.

- **GPU CPU-only telemetry diagnostic**: added a read-only owned-process collector prototype and synthetic controls. Returned-path churn and measurement intervals do not establish complete telemetry; the pilot stays locked. See `NQueen.GpuSpike/README.md`.

- **GPU CUDA telemetry validation design**: documented an unexecuted, staged method to distinguish a positive selected-process observation from missing or inconclusive samples. No GPU work was authorized or run; see `NQueen.GpuSpike/README.md`.

- **GPU telemetry adapter mapping**: a read-only DXGI and GPU Engine probe matched the RTX 4060 adapter to observed counter instances, but CUDA coverage and competing-workload attribution remain unverified. The pilot remains locked; see `NQueen.GpuSpike/README.md`.

- **GPU pilot bounded health experiment**: a locked controller copy limits live health-worker waiting and contains its subprocesses in a Windows job; CPU-only timeout and process-tree controls passed. GPU execution and strict attribution remain locked; see `NQueen.GpuSpike/README.md`.

- **GPU pilot authorization deadline**: a locked experimental controller copy rejects expired requests before sending authorization; CPU-only regression and protocol checks passed. The strict attribution gate and GPU locks remain unchanged; see `NQueen.GpuSpike/README.md`.

- **GPU observational preflight review**: a CPU-only simulator tested a weaker-evidence alternative, but cannot prove GPU idleness or authorize a launch. The original pilot remains locked; see `NQueen.GpuSpike/README.md`.

- **GPU telemetry diagnosis**: the experimental controller unconditionally rejects unverified selected-device attribution; its gate cannot currently pass even if compute counters appear. The cause of unavailable metrics remains unconfirmed. See `NQueen.GpuSpike/README.md`.

- **GPU telemetry handoff**: Windows GPU tracing tools are installed, but their selected-device compute attribution has not been validated; no trace or GPU pilot ran. See `NQueen.GpuSpike/README.md`.

- **GPU pilot CPU preparation**: isolated controller, liveness and synthetic N=10 input/output checks passed, but per-process compute telemetry was unavailable and the GPU pilot remains locked and untested. See `NQueen.GpuSpike/README.md`.

- **GPU predictor identity checks**: CPU task regeneration and small-board mapping controls passed, but the old GPU trace lacks captured task states. The staged GPU pilot stopped at preflight because display idleness could not be established; no GPU workload ran. See `NQueen.GpuSpike/README.md`.

- **GPU pair-domain predictor feasibility**: a CPU-only N=19 study improved a held-out task-order model over the earlier predictor and passed its predeclared feasibility gate. No GPU speedup or watchdog safety was established; production remains unchanged. See `NQueen.GpuSpike/README.md`.

- **GPU work predictor feasibility**: a CPU-only N=19 row-domain predictor gave a modest improvement in a held-out task-order model, with measurable preprocessing cost. No GPU speedup was established; production remains unchanged. See `NQueen.GpuSpike/README.md`.

- **Border and queue feasibility pilot**: an isolated All-only queue matched fixed per-task outputs through N=16; the N=18 fixed run exceeded the conservative batch-duration escalation gate, so larger-board queue testing stopped. No speedup was established; production remains unchanged. See `NQueen.GpuSpike/README.md`.

- **GPU per-task work investigation**: N=19 All/Unique instrumented counts matched the baseline per task; loop work varied substantially. An idealized ordering model suggests a possible research direction, not a measured speedup. Production remains unchanged; see `NQueen.GpuSpike/README.md`.

- **Integrated tail-stack GPU profile**: four N=19 All/Unique kernel-replay captures showed low active lanes and scheduler gaps; separate complete counts matched. These observations motivate further investigation, not a claimed speedup. Production remains unchanged; see `NQueen.GpuSpike/README.md`.

- **N=21 tail-stack comparison**: two matched pairs per mode at 8,192 tasks per batch returned canonical counts but showed no speedup over the existing static stack. Production remains unchanged; the default 32,768-task configuration was not compared. See `NQueen.GpuSpike/README.md`.

- **RTX 4060 tail-only GPU stack**: use dynamic shared storage only for unfinished non-leaf rows in All/Unique at N=4–20; keep N=21, other-device paths and conservative fallback guards unchanged. Three matched pairs per mode repeated the N=19 gain and measured 4.40% / 4.88% lower N=20 All / Unique counter means, with canonical counts and cancellation/fallback controls. GUI responsiveness and watchdog safety are not established; see `NQueen.GpuSpike/README.md`.

- **GPU tail-stack pilot**: an isolated full-width tail-only stack averaged 4.75% / 3.96% lower N=19 All / Unique counter time in three matched pairs per mode. Counts matched, and Nsight verified lower shared allocation and a higher residency limit. Production remains unchanged pending broader validation; see `NQueen.GpuSpike/README.md`.

- **Production 32-thread GPU profile**: two N=19 All Nsight captures identify shared-memory-limited theoretical residency and low active lanes; a separate full run returned the canonical count. A tail-only stack is a follow-up hypothesis, not a demonstrated gain. Production remains unchanged; see `NQueen.GpuSpike/README.md`.

- **GPU All traversal pilot**: an adjacent-row-swap candidate matched tested counts but averaged 24.17% slower than production in three N=19 All pairs. The candidate was discarded; production remains unchanged. See `NQueen.GpuSpike/README.md`.

- **GPU selective-depth batch sizing**: halving only the selective prototype's depth-5 batch size shortened observed N=19 batches but was slower than both production and the original selective configuration in six repetitions per mode. Counts matched; production remains unchanged. See `NQueen.GpuSpike/README.md`.

- **GPU cancellation observations**: bounded N=19 counter trials returned matching cancellation exceptions with no partial result; the selective candidate responded more slowly under the tested schedule. These observations do not establish GUI latency or watchdog safety. See `NQueen.GpuSpike/README.md`.

- **GPU selective-depth production comparison**: the experimental candidate averaged 2.45–2.64% faster at N=19 than pristine production in six repetitions per mode, but had over four times longer observed batches. Counts matched; production remains unchanged. See `NQueen.GpuSpike/README.md`.

- **GPU selective-depth N=19 comparison**: six matched repetitions per mode returned canonical counts and averaged about 3% faster than an experimental depth-6 reference, with much longer observed batches. Production remains unchanged; see `NQueen.GpuSpike/README.md`.

- **GPU selective-depth N=18 repeat**: six matched repetitions per mode showed lower mean counter times versus an experimental depth-6 reference but did not meet the earlier batch-duration target. Counts matched; production remains unchanged. See `NQueen.GpuSpike/README.md`.

- **GPU selective-depth threshold pilot**: a higher split threshold improved N=18 All timing versus an experimental depth-6 reference but missed the predeclared batch-duration target. Production remains unchanged; see `NQueen.GpuSpike/README.md`.

- **GPU selective-depth pilot**: splitting depth-5 prefixes with at least five legal children shortened observed N=18 batches but did not retain the depth-5 speed in two instrumented samples. Production remains unchanged; see `NQueen.GpuSpike/README.md`.

- **GPU depth-5 task-order pilot**: a striped task map modestly shortened the longest N=18 All launch but was slower in two instrumented samples. Production remains unchanged; see `NQueen.GpuSpike/README.md`.

- **GPU depth-5 batch sizing**: smaller batches shortened observed N=19 launches but were slower than the depth-6 default in small matched RTX 4060 samples. Counts matched; production remains unchanged. See `NQueen.GpuSpike/README.md`.

- **GPU prefix-depth comparison**: at the same batch size, depth 5 was 10–14% faster than depth 6 at N=18/19 All and Unique in small RTX 4060 samples, but produced much longer observed batches. Counts matched; production remains unchanged. See `NQueen.GpuSpike/README.md`.

- **GPU 48-thread investigation**: a disposable RTX 4060 candidate matched N=18/19 All and Unique counts but was 10–12% slower than the 32-thread path in small matched samples. Production remains unchanged; see `NQueen.GpuSpike/README.md`.

- **GPU GUI result**: recorded the user's post-merge N=20 Unique CountOnly / Hide result and canonical count; this single run is not a matched benchmark. See `NQueen.GpuSpike/README.md`.

- **RTX 4060 32-thread GPU group**: select 32 threads for the exact RTX 4060 CUDA device; other device paths are unchanged. Two matched N=21 All/Unique pairs averaged 3.19% / 3.03% faster with canonical counts, but the samples are small and desktop load was uncontrolled. See `NQueen.GpuSpike/README.md` for validation and limitations.

- **GPU 32-thread group investigation**: a disposable candidate matched N=18–20 All and Unique counts and was 2–3% faster in small matched RTX 4060 samples. See `NQueen.GpuSpike/README.md`.

- **GPU persistent-block investigation**: capped block queues matched N=18/19 All and Unique counts but did not improve matched RTX 4060 timings. Production remains unchanged; see `NQueen.GpuSpike/README.md`.

- **GPU work-partitioning investigation**: a block-cooperative task queue matched N=18/19 All and Unique counts but showed no speedup in small matched samples. Production remains unchanged; see `NQueen.GpuSpike/README.md`.

- **GPU Burnside follow-up**: verified production N=19 GPU All plus CPU rotation counts reproduces canonical Unique, but its separately timed estimate was 0.6% slower than production Unique; no solver change. See `NQueen.GpuSpike/README.md` for conditions and limitations.

- **CA1068 analyzer cleanup**: moved the GPU symmetry counter's cancellation parameter to the final position and updated both private helper call sites.

- **GPU compact-board investigation**: tested byte-index shared board storage; verified N=18/19 runs were slower despite higher measured occupancy. Production remains unchanged; see `NQueen.GpuSpike/README.md`.

- **GPU prefix granularity investigation**: compared depth/batch configurations and assessed a selective-splitting predictor; neither justified a production change. See `NQueen.GpuSpike/README.md`.

- **GPU shared-board validation**: tested simulated resource-limited counter routing on CUDA, and documented N=21 shorter-batch and cancellation observations. See `NQueen.GpuSpike/README.md` for limitations.

- **RTX 4060 GPU shared board**: use shared-memory DFS board storage in the existing 64-thread CUDA kernel on the exact NVIDIA GeForce RTX 4060, with capability-checked local fallback. Other devices retain their existing paths. Tested N=21 All/Unique counts matched; N=19/20 comparisons favored the candidate in small samples. GUI N=21, other physical devices and watchdog safety remain unverified; see `NQueen.GpuSpike/README.md`.

- **Production 64-thread GPU profile**: captured two N=19 RTX 4060 kernel launches with authorized Nsight Compute access and separately validated the All count. See `NQueen.GpuSpike/README.md` for measurements and limitations.

- **Named CPU/GPU count limits**: defined the CPU CountOnly enumeration cap and tied the count-lookup threshold to it; named the shared pruning depth gate and added limit invariants. The existing GPU CountOnly cap remains explicit.

- **Adaptive GPU border orientation investigation**: tested a per-border search heuristic; counts matched, but N=19 was slower than fixed reverse orientation. Production remains unchanged; see `NQueen.GpuSpike/README.md`.

- **End-to-end Burnside experiment**: combined GPU reflection All with CPU rotation counting; tested counts matched, but N=19 was slower than production Unique. No production change; see `NQueen.GpuSpike/README.md`.

- **GPU reduction and Burnside investigations**: a device-reduction prototype showed no demonstrated N=19 gain; Burnside rotation rules were independently verified on CPU. Production remains unchanged; see `NQueen.GpuSpike/README.md` for scope and limitations.

- **GPU border-orientation investigation**: an independent All-only prototype matched tested counts; reverse traversal was faster than forward but remained slower than production at N=19. Production remains unchanged; see `NQueen.GpuSpike/README.md` for scope and limitations.

- **GPU reflection decomposition investigation**: an independent All-only prototype matched tested counts but was substantially slower at N=19; production remains unchanged. See `NQueen.GpuSpike/README.md` for scope and limitations.

- **N=21 GPU All validation**: the production GPU counter and full `BitmaskSolver` path returned the canonical count in monitored spike runs; see `NQueen.GpuSpike/README.md` for measurements and limitations. GUI verification remains unreported.

- **RTX 4060 GPU tuning**: use the measured 64-thread shared-stack kernel only for the exact NVIDIA GeForce RTX 4060 device name; other devices retain the 128-thread path. See `NQueen.GpuSpike/README.md` for benchmark evidence and limitations.

- **GPU group-size investigation**: compared 64, 128 and 256 threads per shared-stack group; 64 was faster on the tested RTX 4060. See `NQueen.GpuSpike/README.md` for measurements and limitations.

- **GPU backtracking-state investigation**: tested a packed shared-stack candidate; verified N=19 runs were slower, so production code remains unchanged. See `NQueen.GpuSpike/README.md` for measurements and limitations.

- **GPU detailed profiling**: collected elevated shared-stack hardware counters for two N=19 batches without changing counter permissions; documented possible optimization leads and limitations.

- **Production GPU profiling follow-up**: repeated N=19 All and Unique timings on the current RTX 4060 64-thread kernel; counts matched, but Nsight metric access was denied, so the kernel bottleneck remains unattributed. See `NQueen.GpuSpike/README.md` for results and limitations.

- **GPU shared-stack profiling follow-up**: measured N=19 counting phases; hardware-counter permissions initially prevented identifying a kernel-level bottleneck. See `NQueen.GpuSpike/README.md` for results and limitations.

- **GPU task depth investigation**: compared depths 5–7 with the shared-stack kernel. Depth 5 was faster but produced substantially longer batches; the production default remains unchanged. See `NQueen.GpuSpike/README.md` for measurements and limitations.

- **GPU test maintenance**: share the private task-set reflection setup between prefix-storage and shared-stack tests.

- **GPU prefix memory**: store only occupied prefix rows rather than a full board per task, reducing measured host allocation and peak memory without changing the search. See `NQueen.GpuSpike/README.md` for measurements and limitations.

- **ViewModel retention cleanup**: release completed results on disposal and buffered solutions after canceled or disposed runs finish; add managed-object lifetime regression tests.

- **Simulation result reset**: clear the previous result when starting, canceling, or resetting a simulation, preventing stale counts and retained solution lists.

- **GPU shared stack**: use a shared-memory DFS stack on capable CUDA accelerators, retaining the local-stack path elsewhere. Matched N=19 comparisons were faster with verified counts; see `NQueen.GpuSpike/README.md` for measurements and limitations.

- **GPU dynamic scheduling investigation**: tested an atomic per-thread task queue. Correct counts and a small N=19/20 All timing difference were observed, but the prototype was discarded because the limited evidence did not justify the added complexity. See `NQueen.GpuSpike/README.md` for measurements and limitations.

- **GPU counter cleanup**: place the cancellation token last in the internal counter API and preserve cancellation forwarding and input validation.

- **GPU task grouping investigation**: tested stable grouping by a two-row workload estimate. Counts matched, but the candidate was slower at N=17 and N=19 All/Unique and N=20 All; the prototype was discarded and production task order is unchanged. See `NQueen.GpuSpike/README.md` for measurements.

- **GPU kernel profiling**: captured first and middle N=19 CUDA batches and tested a packed-stack candidate. All tested N=19 counts matched; the candidate was about 43% slower across interleaved runs and was discarded. Production solver behavior is unchanged.

- **GPU batch investigation**: added opt-in spike batch-size and host timing measurements; 8,192-task batches reduced maximum observed batch time but were slower than the existing 32,768-task default at N=19 and N=20. No production batch-size change. Recorded the user-confirmed N=20 All GPU result (71.2 s, 39,029,188,884).

- **GPU guidance and N=21 result**: removed the experimental label from the GUI; recorded the user-confirmed Unique GPU count of 39,333,324,973 in 600.1 s. The N=21 All GPU count remains to be verified. CPU remains the default.

- **Experimental GPU N=21**: enable opt-in All and Unique Hide / CountOnly GPU calculations for testing; CPU CountOnly retains its known-count lookup. CUDA N=21 counts and runtime remain to be verified on hardware.

- **Larger GPU boards**: documented an N=21 feasibility assessment, approximate runtime extrapolation, existing CPU lookup behavior, and verification prerequisites; no supported limits or solver behavior changed.

- **GPU guidance**: reduced the font size of the GPU requirements explanation.

- **Board-size editing**: validate and apply the board size when the input loses focus, preserving NVIDIA GPU selection for supported sizes while clearing it for unsupported sizes. Recorded user-reported Unique GPU GUI timings for N=17–20 in `docs/BASELINE-RESULTS.md`.

- **ILGPU update**: updated ILGPU from 1.5.1 to 1.5.3, including upstream CUDA compatibility and correctness fixes.

- **Optional GPU Unique CountOnly**: added symmetry-class Unique counting to the opt-in NVIDIA CUDA backend for GUI Unique / Hide / CountOnly, N=4–20; CPU remains the default. GPU errors and cancellation follow the existing All path.

- **GPU selection clarity**: distinguished result storage from compute device, displayed GPU eligibility requirements, and made board-size edits update GPU eligibility immediately.

- **Application timing reference**: recorded user-reported CPU Unique and All CountOnly elapsed times for N=17–20 and GPU GUI All CountOnly timings for N=18–20 in `docs/BASELINE-RESULTS.md` for future comparisons.

- **Analyzer suggestions**: modernized eligible MainViewModel observable properties to partial properties and addressed applicable style and API-shape suggestions while preserving notification behavior and existing public contracts. Added a standing instruction to review and apply applicable suggestions after refactoring.

- **Optional GPU All CountOnly**: added an opt-in NVIDIA CUDA backend for GUI All / Hide / CountOnly at N=4–20. CPU remains the default; unsupported requests and device failures are reported, and cancellation is observed between GPU batches. Separated experimental hybrid CPU and GPU reductions to remove a race, added input validation and hardware-independent regression tests, and added CPU-first ordering and CUDA initialization timing to the benchmark.

- **RTX 4060 GPU CountOnly investigation** (`investigate/gpu-countonly-rtx4060`): evaluated an ILGPU/CUDA prototype for All CountOnly using symmetry-reduced corner/side prefixes, iterative DFS, and symmetry-class leaf weighting. Exact All counts validate for N=4–20. N=20 depth-6 GPU-only measured 74.88/75.24 s across two runs vs production CPU 188.60 s; hybrid 95/90/75% GPU task splits took 83.29/89.65/111.79 s. N=18 GPU-only took 1.61 s vs CPU 3.45 s; tested hybrid shares (25–75% GPU) were 2.12–3.34 s. At N=19, depth-5 GPU-only repeated at 9.83/9.77 s; depth 6/7 took 9.93/11.05 s. Hybrid shares at 95/90/75/50/33% GPU took 10.61/11.57/14.69/18.53/21.86 s. GPU-only was fastest at every measured size/share, so no hybrid scheduler was added to the application. Measurements are exploratory, not controlled benchmark statistics. See `NQueen.GpuSpike/README.md`.

- **NuGet package refresh** (`chore/nuget-refresh-2026-12`): updated Microsoft.Extensions.DependencyInjection and Hosting to 11.0.1, Microsoft.NET.Test.Sdk to 18.13.0, xunit.v3.core and assert to 4.0.4, and xunit.runner.visualstudio to 4.0.2. NuGet reported no known vulnerable packages.

- **Test parameterization review** (`test/consolidate-related-cases`): reviewed the unit and ViewModel test projects for useful consolidation. Combined null-image converter null, empty, and whitespace cases into one theory with three separately reported rows; retained distinct tests where merging would obscure behavior or independent expectations.

- **Fast-subset coverage refresh** (`docs/refresh-fast-coverage`): the corrected Release selection passed 773 tests and measured 94.4% line / 82.6% branch overall, including TestShared; GUI measured 94.2% / 79.8%. Historical results used a different test selection and are not directly comparable. Recorded the deferred review of related tests for useful parameterization.

- **Fast test filtering** (`fix/test-speed-filters`): use the `Speed` and `SkipInCI` traits for CI and coverage selection instead of `Category!=Slow`, which did not exclude tests tagged `Speed=Slow`. Update the local coverage script for Microsoft.Testing.Platform and check command failures. The selected coverage subset changes; historical coverage remains unchanged and is not directly comparable.

- **Completed-run progress isolation** (`fix/stale-progress-after-completion`): discard delayed progress from completed simulations, preventing it from reopening progress or changing a later run's percentage. Recorded an exploratory N=19 reference and the preference to include N=19 occasionally in solver comparisons.

- **Simulation failure handling** (`fix/simulation-failure-state`): report solver failures without signaling successful completion or displaying stale results; clear partial output and ignore late progress while allowing a retry.

- **Solver run-context cleanup** (`fix/clear-solver-run-context`): release per-call cancellation, notification sinks, and pause gate after each asynchronous run, including failed runs, so later direct solves cannot inherit stale state.

- **Solver call isolation** (`fix/solver-concurrent-context-isolation`): serialize per-call context assignment with solving on the same solver instance, preventing concurrent calls from replacing each other's cancellation tokens, board sizes, or notification sinks. Solver configuration and disposal must still wait for calls to finish.

- **Canceled-run isolation** (`fix/serialize-canceled-simulation`): keep Simulate and input controls disabled until a canceled solver exits, prevent direct overlapping starts, and retain its cancellation source and pause gate until cleanup. Canceled results no longer replace the current result.

- **Framework and documentation refresh** (`docs/framework-version-refresh`): updated the GUI title to .NET 11 / C# 15, corrected README navigation and platform details, and marked older reports as historical; the GitHub repository About description also reflects the current framework and language.

- **Canceled-run progress** (`fix/stale-progress-after-cancel`): discard queued progress from a canceled simulation, including after a new run starts; added dispatcher-based regression tests.

- **IDE suggestion cleanup** (`refactor/address-ide-suggestions`): modernized chessboard observable properties, made the visualization prefix input read-only, simplified test syntax, and replaced single-value benchmark parameters with fixed defaults. Those single-size benchmark reports no longer show a `BoardSize` parameter column.

- **Cancel simulation on disposal** (`fix/cancel-simulation-on-dispose`): signal cancellation and release a paused solver when the MainViewModel is disposed; defer run-owned cleanup until the simulation unwinds and ignore late progress/solution callbacks.

- **Canceled window close lifecycle** (`fix/cancelled-window-close-lifecycle`): keep the MainViewModel alive when a `Closing` handler cancels window closure; added a regression test for canceled then successful close.

- **Chessboard lookup investigation** (`perf/chessboard-lookup-evaluation`): documented exploratory direct-scan and dictionary measurements; no production change or user-visible gain established.

- **GUI startup diagnostics** (`fix/gui-startup-diagnostics`): preserve original startup exceptions and their stack traces instead of labeling every failure as dependency registration; added a startup failure regression test.

- **Chessboard cleanup** (`refactor/chessboard-unused-code`): removed the unused chessboard dispatcher dependency and an unreachable visualization render branch; added a regression test for replacing and clearing queen positions.

- **Centralized C# language version** (`chore/centralize-language-version`): moved C# 15 configuration to the root `Directory.Build.props`; project target frameworks remain unchanged.

- **Visualization timer cleanup** (`refactor/visualization-timer`): consolidated delay clamping and duplicate render conditions without changing channel-draining behavior; added delay-boundary regression tests.

- **Benchmark path documentation** (`docs/benchmark-path-accuracy`): corrected descriptions of symmetry-class, bitboard, and lookup routes while retaining historical benchmark names and result labels.

- **Benchmark documentation** (`docs/benchmark-current-baseline`): linked the existing .NET 11 / C# 15 runtime comparison from the benchmark guide and marked older .NET 10 profile timings as historical. No benchmarks were rerun.

- **GUI coverage follow-up** (`test/gui-coverage-followup`): added tests for square properties and change notifications, window closing, and a missing chessboard view. Release non-slow coverage run passed 791 tests; the merged report measured GUI 91.9% line / 75.7% branch, with `SquareViewModel` and `MainWindow` at 100% line coverage.

- **.NET 10 / .NET 11 GA benchmarks** (`docs/runtime-comparison`): recorded N=16–18 Unique/All CountOnly results and a multi-launch N=17 All repeat in `docs/BASELINE-RESULTS.md`. The repeat showed about a 1.3% difference in favor of .NET 11 on the measured machine; results are workload-dependent.

- **.NET 11 / C# 15 upgrade** (`upgrade/dotnet11-csharp15`): retargeted all projects, CI and Microsoft.Extensions packages. BenchmarkDotNet 0.16.0-preview.2 is required because the latest stable version does not support .NET 11. Preliminary N=18 All CountOnly short runs measured 3.009 s on .NET 10 versus 2.993 s on .NET 11 (3 iterations; different BenchmarkDotNet versions, insufficient for a performance conclusion).

- **Baseline results** (`docs/baseline-results`): added `docs/BASELINE-RESULTS.md` with the desktop i7-14700K / .NET 10 Unique/All CountOnly timings and memory for N=16..20 (N=20 193.4 s) plus exact OEIS counts up to N=27, for future optimization/.NET upgrade comparisons.

- **NuGet refresh** (`chore/nuget-refresh-2`): Microsoft.VisualStudio.DiagnosticsHub.BenchmarkDotNetDiagnosers 18.12.37802.2 -> 18.13.37903.2 (only outdated package). .NET 11 is still RC (rc.3, go-live), so projects stay on .NET 10 / C# 14.

### Added
- NativeAOT publish profile for Console (`NativeAot-win-x64`): `dotnet publish NQueen.Console -p:PublishProfile=NativeAot-win-x64`. Publishes with 0 AOT/trim warnings (startup ~87 -> 19 ms).

- **NuGet bump + C# 14 cleanup** (`nuget-package-upgrade`): Microsoft.Extensions.DependencyInjection/Hosting 10.0.14, BenchmarkDotNetDiagnosers 18.12.37802.2; collection expressions in tests and `BitmaskParallelEngine.Unique`; `field` keyword for `BitmaskSolver.DelayInMillisec`; sealed 13 leaf classes (converters, dispatchers, services, leaf ViewModels, formatters, validator).

- **Roadmap: .NET 11 + NativeAOT backlog** (`docs/net11-backlog`): registered the NativeAOT Console publish profile and the .NET 11-at-GA upgrade (with per-feature impact notes) under *Backlog — CI & Tooling* in `docs/ROADMAP.md`.

- **NuGet refresh** (`chore/nuget-refresh`): FluentValidation(+DI) 12.2.0, Microsoft.Extensions.DependencyInjection/Hosting 10.0.13, Microsoft.NET.Test.Sdk 18.11.0, Microsoft.Testing.Extensions.CodeCoverage 18.12.0, xunit.v3.core/assert 4.0.2, xunit.runner.visualstudio 4.0.1. Removed the DiagnosticsHub package's injected netstandard2.0 `System.Collections.Immutable` reference in `NQueen.Benchmarking` (framework copy is used; clears the VS yellow triangle).

- **.NET 11 runtime evaluation** (`perf/net11-preview-eval`): same Unique/All CountOnly harness (median of 9-13 runs, idle machine) on .NET 10.0.13 vs 11.0.0 (SDK 11.0.100-rc.2). Unique N=16/17/18 64.4 / 434.7 / 3,050.5 vs 60.6 / 420.2 / 3,025.8 ms; All 63.2 / 432.3 / 3,038.7 vs 60.5 / 420.8 / 3,036.2 ms. Gain ~3-6 % at N=16/17, ~0-1 % at N=18 (where the long runs dominate). An earlier run under background load showed bimodal ~2.4x slowdowns on both runtimes; discarded. No upgrade for performance; move to .NET 11 at GA for maintenance.

- **Q27 border pre-placement, negative result** (`perf/q27-border-preplacement`): time-boxed prototype (symmetry-reduced border constellations weighted by orbit size + interior bitmask DFS) matched All counts for N=4..18 but was slower than the Takaken path: N=16/17/18 125.5 / 733.8 / 5,170 ms vs 73.5 / 440.9 / 3,108 ms (single Stopwatch run). Reverted; no code change.

- **Removed dead prefix-prune path** (`test/parallel-prefix-prune-coverage`): `BitmaskParallelEngine.RunUnique`'s N>=18 `IdentityPrefixMinimal` pruning was unreachable (sole caller uses N < 8) and incorrect (forced on at N=8/10/12 it returned 0 instead of 12/92/1787). Removed `PrefixPruneThresholdN`, `PrefixPruneStartDepth`, the gate and the method; no behavior change.

- **GUI coverage, phase 2** (`test/gui-coverage-phase2`): added `VisualizationTimerTests` (8) running Visualize simulations on the `WpfTestHost` dispatcher so the `DispatcherTimer` channel-drain/render path executes. GUI 83.7 / 65.4 % -> 91.2 / 75.4 % line/branch (target >= 85 / 75 % met); overall 92.9 / 80.4 %; `MainViewModel` 81.8 -> 90.8 %.

- **Penultimate-row inlining, negative result** (`perf/backtrack2-penultimate-row`): resolving the leaf inline at row N-2 in `Backtrack2` measured 61.28 / 419.59 / 2,992.7 ms vs 60.75 / 426.74 / 3,013.9 ms at N=16/17/18 (within noise, tests green); reverted. GUI coverage phase 2 registered as the next own-branch task; Q27 border pre-placement left as the only algorithmic research candidate.

- **N=20 + tuning evidence** (`docs/n20-perf-evidence`): N=20 Unique CountOnly = 4,878,666,808 in 192.3 s (was 641.5 s), 27.2/28 effective cores. Negative: `Backtrack2` unchecked `_board` refs (N=16/17/18 61.20 / 424.64 / 3,024.5 vs 60.75 / 426.74 / 3,013.9 ms, noise); more parallelism (no idle headroom). NativeAOT Console: startup 87 -> 19 ms, N=16 330 -> 95 ms, N=18 ~-3 %.

- **Remove unpublished N=28/29 counts** (`fix/remove-unpublished-counts`): dropped invalid N=28/29 rows (All/Unique ratio ~15-16 > 8) from `ExpectedSolutionCounts`; table now holds only published OEIS values (N=1..27). Symmetry-bound test now covers every table row.

- **NQueen Results workbook** (`docs/nqueen-results-workbook`): added `Results/NQueen Results.xlsm` (replaces `Elapsed Times.xlsm`, now removed); corrected Unique counts for N=21/24/25/26 to OEIS values (original formatting kept).

- **Coverage refresh after GUI phase 1** (`docs/coverage-refresh`): 91.5 % line / 77.9 % branch overall (was 88.0 / 76.0); GUI 83.7 / 65.4 % (was 71.7 / 59.4). Recorded in `docs/ROADMAP.md`.

- **GUI coverage, phase 1** (`test/gui-coverage`): STA `WpfTestHost`; tests for GUI DI registrations, view construction, `MainWindow` lifecycle, real `WpfDispatcher`, and `SaveFileDialogService` (new injectable dialog seam). +27 tests.

- **GPU spike, negative result** (`perf/gpu-spike`): ILGPU/CUDA Unique CountOnly on an RTX 4060 is correct but 2.4-3.7x slower than the CPU (N=18 7,324 vs 3,014 ms); spike removed, no ILGPU dependency added.

- **Unique disassembly evidence** (`perf/unique-disasm-evidence`): fresh N=16/17/18 baseline (61.3 / 423.7 / 3,013.6 ms) + `SymmetryClassCounter` disasm; BMI already emitted, only `Backtrack2` bounds checks remain; SIMD/iterative DFS not justified. Iterative `Backtrack2` A/B prototype: no gain (within noise), reverted.

- **Kernel perf backlog entry** (`docs/kernel-perf-backlog`): registered iterative DFS / SIMD as a deferred, low-value (<10 %) investigation gated on disassembly-level evidence; marked the solver-mode parity investigation complete.

- **GUI coverage plan** (`docs/gui-coverage-plan`): registered the 7-step *Next Track — GUI Coverage* in `docs/ROADMAP.md` (target GUI >= 85 % line / 75 % branch) and pointed the handoff at it.

- **Coverage gap tests** (`test/coverage-gaps`): added `InteractiveMenuTests` (20, Console menu/`Program.Main` via redirected stdin/stdout, non-parallel collection) and `BitmaskEngineDirectTests` (16, `BitmaskSearchEngine` CountOnly/pruning/symmetry/cancel paths and `BitmaskParallelEngine.RunUnique`). Coverage 81.1/67.7 -> 88.0/76.0 % line/branch; ConsoleApp 40.2 -> 96.4 %, Kernel 87.4 -> 93.5 %, `BitmaskSearchEngine` 58.6 -> 92.8 %.

- **Coverage refresh** (`test/coverage-refresh`): replaced the stale 2025 baseline (40.2 % / 23.4 %) with current figures: 81.1 % line / 67.7 % branch across 710 tests; per-assembly breakdown and refresh command in `docs/ROADMAP.md`.

- **Console vs GUI parity check** (`perf/console-gui-parity`): confirmed Console and GUI share `BitmaskSolverRunConfigurator` -> `BitmaskSolver.Solve`; extended `FrontEndInvocationPathBenchmark` to N=8/12/14/16. Time and allocations match (Alloc Ratio 1.00-1.01); GUI-style async + sinks add a fixed ~3-13 us, negligible from N=12. Results in `NQueen.Benchmarking/README.md`.

- **Roadmap and docs refresh** (`docs/materialize-handoff`): rewrote the `docs/ROADMAP.md` handoff section (solver-mode parity complete, next track from backlog), refreshed the Current State table, and replaced stale "in progress" entries with PRs #52–#57.

- **Roadmap handoff** (`docs/materialize-handoff`): closed the Visualize/Materialize sample-collection item and the solver-mode parity track in `docs/ROADMAP.md`.

- **All Materialize small-N fix** (`perf/materialize-sample-collection`): All Materialize for N<14 now uses the two-phase sample + fast-count path instead of a full sequential enumeration (N=12 5.6 -> 0.4 ms, N=13 30 -> 1.1 ms); removed dead `RunAllUnified`.

- **Single mode audit** (`chore/single-mode-audit`): verified valid single solutions for N=1..37 in <=5 ms (Hide mode); no code change required.

### Added
- **Solver-mode parity benchmark.** Added `ModeParityBenchmark` (`parity` profile) measuring
  Single, All, and Unique in CountOnly/Materialize at N=14/15/16 through the shared
  `BitmaskSolverRunConfigurator` path used by both Console and GUI.
- **Local artifact cleanup script.**
  cleanup of project `bin`/`obj` folders, root `.vs`, and `TestResults` without relying on a broad
  `git clean -fdX` pass that can stall on Visual Studio-locked files.
- **N=20 Unique CountOnly validation guard.** Added explicit test coverage for the canonical
  N=20 unique count (`4,878,666,808`) and documented the manual console validation command,
  while keeping N=20 as a real simulation path for performance evidence.
- **Fresh BenchmarkDotNet solver baseline.** Recorded current local `unique` and `all`
  profile results for the i7-14700K/.NET 10 environment in `NQueen.Benchmarking/README.md`
  before starting any further solver-performance changes.
- **Benchmarking usage guide.** Added `NQueen.Benchmarking/README.md` documenting the
  canonical BenchmarkDotNet profiles, focused benchmark commands, switcher usage, and how to
  treat manual N=20 Unique CountOnly timings as context that must be verified against the
  canonical expected count before driving performance work.
- **Elapsed-times workbook plots.** Updated `Documentation/Elapsed Times.xlsm` with
  workbook chart additions for the recorded N-Queens data.
- **Direct N=18 coverage in the canonical Unique fast half-board benchmark.** Extended
  `UniqueFastHalfBoardEvenOddBenchmark` to cover N=16, N=17, and N=18 so even-board
  Unique CountOnly gains no longer rely on extrapolation from N=16 alone. Current measured
  means: N=16 183.1 ms, N=17 1,449.8 ms, N=18 9,487.6 ms.
- **Focused shared solver configurator tests.** Added `BitmaskSolverRunConfiguratorTests`
  covering GUI/Console shared run-configuration rules for parallelism, split depth,
  automatic All-mode half-board behavior, count-only flags, pruning defaults, and visualized runs.
- **Benchmark for GUI-style vs Console-style solver invocation.** Added
  `FrontEndInvocationPathBenchmark` to compare direct console-style `Solve()` with GUI-style
  backend `GetSimResultsAsync()` inside the same BenchmarkDotNet process across comparable
  Hide-mode paths (`Single`, `Unique` CountOnly/materialize, and `All` CountOnly/materialize).
  Initial same-process Unique CountOnly results for N=17/18 show no meaningful invocation gap,
  indicating the observed manual GUI-vs-console timing spread is likely process/runtime
  scheduling or measurement noise rather than a different solver branch.
- **Restored `Documentation/Elapsed Times.xlsm` to source control.** The spreadsheet is tracked
  again (visible locally and on GitHub) via a targeted `.gitignore` negation, while the blanket
  `*.xls*` ignore rules still exclude build artifacts and other spreadsheets. Future local edits
  to this file should be ignored with `git update-index --skip-worktree`.
- **Stop/Resume pause control for Visualized Single mode (N â‰¤ 8).** A new toggle button
  in `SimulationPanel.xaml` lets the user pause the live queen-placement animation and
  resume it exactly where it stopped; placed queens stay on the board while paused. The
  button label toggles between "Stop" and "Resume" and is visible only for the
  `Visualize` + `Single` mode within `SimulationSettings.MaxVisualizeSingleBoardSize`
  (= 8); it is hidden for every other mode/size. Implemented cooperatively: an optional
  `ManualResetEventSlim PauseGate` is threaded through `SimulationContext` â†’
  `BitmaskSolver` â†’ a new `WaitIfPaused` action on `BitmaskSearchEngine.Request`, invoked
  once per `MainLoop` iteration **guarded by `s._Visualize`** so the count/parallel hot
  paths are untouched (null gate + guard = zero cost). The gate is created per-run in
  `MainViewModel.SimulateAsync`, released on `Cancel` (so a paused wait unblocks and
  observes cancellation), and disposed at run end / on `Dispose`. Added
  `MainViewModelPauseTests` (visibility matrix, label default/flip, command enablement,
  and a live-run toggle asserting gate reset/set). Build clean; ViewModelTests 135/135.

### Removed
- **Removed unused `xunit.runner.console` central package version.** The package is not
  referenced by any project, so its orphaned `Directory.Packages.props` entry was removed
  during NuGet maintenance cleanup.
- **Removed redundant `coverlet.collector` / `coverlet.msbuild` packages.** Code coverage is
  now collected through Microsoft.Testing.Platform's native `--coverage` (backed by
  `Microsoft.Testing.Extensions.CodeCoverage`), so the coverlet references and their central
  package versions are no longer needed. Build and full test suite (667/667) remain green.

### Changed
- **Unique N<16 parity.** Lowered `UniqueCountOnlyParallelThresholdN` 16 -> 8 so N=8..15 use the
- **Symmetry-class counter tuning:** work items now split three rows deep (~N^3 items for better core balance) and corner-root search counts the last two rows without recursion or board writes. Same-harness Release: Unique N=18 `3,273 -> ~3,050 ms` (~7%), Unique N=17 `483 -> ~426 ms` (~12%). Also recovers the All symmetry-class routing from closed PR #53: All N=17 `1,048 -> ~430 ms`, N=18 `7,180 -> ~3,057 ms` (~2.35x).
- **Code-style cleanup:** applied collection expressions (IDE0028/0300/0305), primary constructors (IDE0290), expression-bodied methods (IDE0022), unused parameters (IDE0060) switch expressions (IDE0066) and Length/Count property over Enumerable.Count() (CA1829); `clean-local-artifacts.bat` now runs `dotnet format style` for these diagnostics. Measured All N=16..20 Release (user hardware): CountOnly `0.2/0.4/3.3/24.4/201.2 s`, Materialize `0.1/0.5/3.3/24.7/203.7 s`.
- **All CountOnly (N>=8) and All Materialize count phase (N>=14) now use the symmetry-class counter** (All = 2*C2 + 4*C4 + 8*C8), sharing `CountSymmetryClasses` with Unique. Measured: N=17 `1,083 -> 473 ms`, N=18 `7,150 -> 3,348 ms` (~2.2x) for both storage modes; exact counts N=4..18 verified, 710/710 tests pass.
- **Unique CountOnly/Materialize count (N=8..20) now uses a symmetry-class (Takaken) counter** (`BitmaskSolver.SymmetryClass.cs`): corner roots count as class-8 directly, non-corner roots prune non-canonical branches with boundary masks, and only surviving leaves get a short rotation check (C2/C4/C8). Replaces the half-board leaf-canonical DFS (removed). Measured CountOnly: N=17 `1,371 -> 447 ms` (3.1x), N=18 `8,517 -> 3,245 ms` (2.6x); exact counts N=8..18 verified, 710/710 tests pass.
  half-board parallel counter (Unique CountOnly N=14 `15.6 -> 4.6 ms`, N=15 `122.7 -> 30.2 ms`,
  allocations `32 MB / 242 MB -> ~25 KB`). Unique Materialize now uses the two-phase
  sample+count path for N>=15 and an early-exit sample DFS for capped N<15 (N=14
  `96 ms -> 10 us`, N=15 `88.8 -> 30.2 ms`). 710/710 tests pass.
- **All-mode odd-N parallel tail removed.**
  parallel) now schedules the odd-N middle-row subtree as weighted depth-2 work items instead
  of running it sequentially after the parallel phase. All N=15 (CountOnly and Materialize)
  improved `87.1 -> 23.9 ms`; N=14/16 unchanged within noise; 710/710 tests pass.
- **Registered the next solver performance track.**
  investigation from more Unique CountOnly micro-optimization to solver-mode parity across
  `Single`, `All`, and `Materialize`, including a first check that Console and GUI use the shared
  Kernel configuration path for comparable modes.
- **Optimized Unique CountOnly half-board DFS pruning.** Split the hot count-only DFS into a
  no-reflection path for even boards and an incremental horizontal-reflection prefix path for
  pruning-enabled odd boards. Short BenchmarkDotNet comparison on the local i7-14700K improved
  N=16 `186.2 â†’ 177.9 ms`, N=17 `1,457.2 â†’ 1,351.4 ms`, and N=18 `8,866.6 â†’ 8,507.7 ms`;
  a manual N=20 Unique CountOnly validation improved from about `575 s` to about `556 s`.
  Count tests remain green.
- **Cleaned up private-field naming analyzer warnings.** Aligned `.editorconfig` naming rules
  with the repository convention for constants, static fields, and instance fields, then renamed
  the reported private members without changing runtime behavior.
- **Simplified solution-summary label selection.** Extracted the CountOnly vs Materialize label
  decision into a small ViewModel helper so the cap wording is tied directly to storage mode.
- **Refreshed clean-machine benchmark baselines.** Updated benchmark documentation with the
  rerun captured after closing competing applications: Unique N=18 `9,093.3 ms`, All parallel
  N=18 `7,056.0 ms`, and All iterative N=18 `7,126.4 ms`.
- **Corrected CountOnly solution summary label.** The GUI now shows `Solutions` for
  CountOnly All/Unique runs and reserves `Solutions (Max: 5)` for Materialize mode, where
  the displayed sample list is capped.
- **Fixed CountOnly progress completion.** Count-only All/Unique solver runs now keep terminal
  progress reporting enabled so the GUI receives the final 100% update without adding hot-path
  callbacks or materialization events.
- **Made benchmark profiles non-interactive.** Named `NQueen.Benchmarking` profiles now pass a
  wildcard BenchmarkDotNet filter internally, so `unique`, `all`, and other local profiles run
  without prompting for benchmark selection.
- **Refreshed benchmark harness defaults.** `NQueen.Benchmarking` now supports named local
  profiles (`canonical`, `unique`, `all`, `frontend`, `console`) and defaults to the current
  canonical evidence set instead of the historical Console pruning comparison.
- **Updated NuGet packages to latest compatible stable versions.** Bumped central versions for
  `Microsoft.Extensions.DependencyInjection` / `Microsoft.Extensions.Hosting` 10.0.11 â†’ 10.0.12,
  `Microsoft.NET.Test.Sdk` 18.9.0 â†’ 18.10.1,
  `Microsoft.Testing.Extensions.CodeCoverage` 18.11.0 â†’ 18.11.2,
  `Moq` 4.20.72 â†’ 4.21.0, and
  `xunit.v3.core` / `xunit.v3.assert` 4.0.0 â†’ 4.0.1. Quick package assessment found no
  version divergence or source-breaking public API diffs; restore/build passed and the full
  test suite remains green (702/702).
- **Updated GitHub Actions to Node 24-compatible versions.** Bumped checkout,
  setup-dotnet, and cache workflow actions from v4 to v5 to remove Node 20
  deprecation warnings.
- **Corrected large-board solution counts.** Updated `ExpectedSolutionCounts` and
  `Documentation/Elapsed Times.xlsm` so N=20-23 use canonical Unique counts, N=22-23
  use canonical All counts, and all N=18-23 All/Unique factors are below 8.00.
- **Aligned Unique/All board-size limits with lookup data.** Added
  `BoardSettings.MaxKnownSolutionCountSize` and raised Unique/All validation limits to
  the full known-count range through N=29.
- **Aligned Console board-size validation with mode limits.** ConsoleApp now rejects
  Unique/All board sizes above the known-count range instead of attempting an unsupported
  simulation.
- **Kept packed solution storage limit explicit.** Added `MaxPackedSolutionStorageSize`
  for N=25 sample-solution boundaries so tests no longer infer that limit from Unique/All
  mode maxima.
- **Kept high-board test coverage lookup-backed.** Updated opt-in high-board count tests
  to cover only `LookupThresholdN` through `MaxKnownSolutionCountSize`; N=20 actual
  enumeration remains a manual/performance validation case.
- **Made BenchmarkDotNet an explicit benchmark project dependency.** Added a direct
  `BenchmarkDotNet` package reference to `NQueen.Benchmarking` so Visual Studio and
  restore resolve the centrally pinned version instead of relying on the profiler diagnoser's
  older transitive dependency.
- **Updated Microsoft.Testing.Extensions.CodeCoverage.** Bumped the central package version from
  18.10.0 to 18.11.0 and refreshed restore/build validation.
- **Split larger Unique count-only work items at depth 3.** `CountUniqueFastHalfBoard`
  now keeps depth-2 partitioning for N=16/17 and uses depth-3 work items for N>=18,
  improving load balance for larger boards while preserving the same leaf set. BenchmarkDotNet
  validation for `UniqueFastHalfBoardEvenOddBenchmark.Unique_CountOnly_HalfBoard` improved
  N=18 from 9,488.9 ms to 9,125.0 ms (~3.8% faster), with N=16/N=17 neutral.
  Unit tests: 560/560.
- **Skipped redundant even-board reflection prefix checks in Unique count-only half-board mode.**
  `CountUniqueFastHalfBoard` now disables the later horizontal-reflection prefix gate for even
  board sizes after the top-half root partition has already made every first row strictly
  canonical against its mirror. BenchmarkDotNet validation for
  `UniqueFastHalfBoardEvenOddBenchmark.Unique_CountOnly_HalfBoard` improved N=16 from
  199.1 ms to 182.9 ms, while N=17 improved from 1,453.5 ms to 1,444.3 ms after reducing
  cancellation polling frequency in the same DFS hot path.
  Manual GUI validation on the same Windows 11 Pro x64 desktop improved N=20 Unique CountOnly
  from 710.2 sec to 652.0 sec (~8.2%).
  Unit tests: 560/560.
- **Enabled CPU trace collection for the canonical Unique baseline benchmark.** Added the
  Visual Studio CPU diagnoser to `UniqueFastHalfBoardEvenOddBenchmark` so profiler-driven
  runs can produce hotspot traces instead of benchmark tables only.
- **Consolidated Single-mode engine callback handling.** Extracted the duplicate
  validate/materialize/stop logic in `BitmaskSolver.Single.cs` into a shared helper while
  preserving the one-notification behavior from `MaterializeSingle`.
- **Extracted Console non-interactive runner.** Moved the remaining Console flag-detection,
  help, solve, and output flow from `Program.cs` into `ConsoleNonInteractiveRunner` and
  added focused runner tests.
- **Extracted Console CLI parsing.** Moved non-interactive Console argument parsing into
  `ConsoleRunOptions` and added focused parser tests for defaults, mode/size/count-only,
  help, materialize override, and the legacy `--halfboard` no-op.
- **Trimmed roadmap handoff noise.** Condensed stale historical blocks from the top of
  `docs/ROADMAP.md` so the next-session section stays focused on current state and next work.
- **Cleaned up legacy Console `--halfboard` handling.** The flag remains accepted as a
  no-op for compatibility, but the stale local state and warning path were removed because
  All-mode Hide runs now derive half-board behavior from `BitmaskSolverRunConfigurator`.
- **Refreshed README usage guidance for consolidated GUI/Console paths.** Documented that
  comparable non-visual GUI and Console runs share `BitmaskSolverRunConfigurator`, added
  non-interactive Console examples, updated benchmark guidance for
  `FrontEndInvocationPathBenchmark`, aligned Console help text with automatic All-mode
  half-board behavior, and refreshed the test count to 667.
- **Consolidated GUI and Console solver setup.** Added a shared
  `BitmaskSolverRunConfigurator` so comparable GUI and Console Hide-mode runs use the same
  solver setup rules for parallelism, root split depth, pruning, storage/count-only mode, and
  All-mode half-board restriction. The front-end invocation benchmark now uses this shared
  configurator for both paths.
- **Updated NuGet packages to latest stable versions (central package management).**
  `Microsoft.Extensions.DependencyInjection` 10.0.9 â†’ 10.0.11,
  `Microsoft.Extensions.Hosting` 10.0.9 â†’ 10.0.11,
  `Microsoft.NET.Test.Sdk` 18.7.0 â†’ 18.9.0,
  `xunit.v3.core` / `xunit.v3.assert` 3.2.2 â†’ 4.0.0,
  `xunit.runner.visualstudio` 3.1.5 â†’ 4.0.0.
  `xunit.runner.console` left at 3.0.0 (higher than the latest published stable 2.9.3).
  All remaining packages were already at their latest stable versions. Solution builds
  clean and all 141 tests pass on the upgraded packages.
- **Migrated `dotnet test` to Microsoft.Testing.Platform (MTP) mode.** The `xunit.v3` 4.0.0
  upgrade drops the VSTest bridge, and the .NET 10 SDK no longer supports the legacy VSTest
  target â€” so CI's `dotnet test` failed with "Testing with VSTest target is no longer
  supported." Added a root `global.json` opting into the MTP runner
  (`"test": { "runner": "Microsoft.Testing.Platform" }`), switched CI coverage collection to
  MTP-native `--coverage --coverage-output-format cobertura`, and added the
  `Microsoft.Testing.Extensions.CodeCoverage` package to the runnable test projects. Marked
  `NQueen.TestShared` with `IsTestingPlatformApplication=false` so the shared infrastructure
  assembly is not treated as a (zero-test) test app. Full suite: 667/667 passing.

### Fixed
- **Single-mode solution notifications no longer duplicate.** Visualized and fallback
  Single-mode callbacks now rely on `MaterializeSingle` for the `SolutionFound` event,
  matching the materialized result one-to-one.
- **Console non-interactive flag detection no longer accepts prefix lookalikes.** Exact
  `--mode` / `--size` matching prevents invalid flags such as `--model` or `--sizeLimit`
  from bypassing the interactive menu.
- **Chessboard no longer distorts when changing board size, solution mode, or display mode.**
  The `UniformGrid` in `ChessboardView.xaml` bound its `Columns`/`Rows` to
  `MainViewModel.BoardSize` (a computed property whose change is raised in only one code path),
  while the `Squares` collection is rebuilt from several paths (`ResetChessboard`,
  `EnsureBoardSized`, `CreateSquares`). When the squares were repopulated for a new size but the
  grid still held the previous column/row count, the board was laid out against the wrong
  dimension â€” producing the order-dependent distortion. Added a `BoardDimension` observable to
  `ChessboardViewModel`, set at the end of `CreateSquares` (after the squares are populated), and
  rebound the `UniformGrid` to it so the layout dimension and the squares always change atomically.
  Added `ChessboardViewModelTests` asserting `Squares.Count == BoardDimension * BoardDimension`
  across multiple sizes and consecutive resizes, plus a DEBUG-only `Debug.Assert` invariant in
  `CreateSquares`.
- **Delay slider is now locked at its decided value during a simulation.**
  delay mid-run had little effect because the engine had already captured the pacing value,
  which was confusing. The slider's `IsEnabled` now binds to a new `CanEditDelaySlider`
  property (`DisplayMode == Visualize && !IsSimulating`) so it is disabled while a simulation
  is running and re-enabled when it finishes, keeping the delay fixed at the value chosen
  before the run started. Notifications are raised on `IsSimulating` and `DisplayMode` changes.
- **Visualized Single delay now stays in sync with the queen placements.**
  The UI `DispatcherTimer` previously ran at the full delay interval, matching the engine's
  own `Thread.Sleep(delay)` between placements. Because `DispatcherTimer` is imprecise
  (~15ms granularity) it drifted against the engine's precise sleep, letting a backlog build
  in the channel so the display fell progressively behind. The engine is now the single pacing
  clock; the UI timer polls at half the delay (`ComputePollInterval`, min 1ms) so every frame
  renders as soon as it arrives and the visible spacing equals the fixed delay. On Resume,
  `TogglePause` re-establishes the poll interval via `SyncTimerInterval` before restarting the
  timer, so the fixed-delay pacing is reapplied from the last placement.
- **Visualized Single animation no longer skips stages / runs ahead of the engine.**
  The queen-placement pipeline used a conflating capacity-1 `DropOldest` channel while the
  UI timer ran its own "one column per tick" sub-animation, so intermediate placements and
  backtracks were dropped and the board appeared to "jump over stages" (most visible around
  Stop/Resume). When a delay is set, `MainViewModel.SimulateAsync` now uses an unbounded FIFO
  `Channel<QueenPlacedInfo>` and `DrainQueenPlacedChannel` consumes exactly one engine frame
  per timer tick, keeping the display in lock-step with the engine so evaluation resumes right
  after the last placement. The no-delay fast path keeps the conflating (latest-only) channel.

### Chore
- **`.editorconfig` consolidation â€” deleted dead `.editconfig`, merged rules.**
  `.editconfig` (missing `or` in the filename) was an unread file that no editor or
  tool ever processed. Deleted it and merged its three net-new rules into the canonical
  `.editorconfig`: `trim_trailing_whitespace = true`; `IDE0065` (using-directive
  placement) and `IDE0161` (file-scoped namespace) upgraded from `:silent` â†’ `:warning`
  so they surface as build warnings; `IDE0005` (remove unnecessary usings) kept at
  `:suggestion` because it requires `GenerateDocumentationFile` to enforce on build
  (Roslyn limitation â€” effective in the IDE). `csharp_style_namespace_declarations` and
  `csharp_using_directive_placement` upgraded from `:silent` â†’ `:warning` to match.
  Deferred `charset = utf-8-bom` and `insert_final_newline` changes to avoid mass
  file-content noise. Build clean: 0 errors / 0 warnings. 651 / 651 tests passing.

### CI
- **Codecov coverage badge + no-regression ratchet wired** (`ci/coverage-badge-ratchet`).
  Extended the existing non-blocking `coverage` job in `.github/workflows/ci.yml`:
  (1) coverage now runs on every PR in addition to pushes to `main`; (2) `reportgenerator`
  now emits `Cobertura` XML alongside the HTML artifact; (3) `codecov/codecov-action@v5`
  uploads the filtered XML to Codecov (`fail_ci_if_error: false` so a missing token never
  breaks a build). Added `.github/codecov.yml` â€” no-regression ratchet (`target: auto`,
  1 % threshold), informational patch gate, PR comment layout, and ignore list scoped to
  the three production assemblies (`NQueen.Domain`, `NQueen.Kernel`, `NQueen.Shared`).
  Added Codecov badge to `README.md`. **One manual step required after merge:** add
  `CODECOV_TOKEN` to the repo's Actions secrets (Settings â†’ Secrets â†’ Actions â†’ New).
  CI trigger broadened: `docs/**`, `test/**`, and `ci/**` branches now also trigger the
  push workflow so these branch patterns don't have to wait for a PR to see CI results.

### Docs
- **README rewritten: replaced legacy `SearchComparisonNet` content with correct NQueen
  description.** The file was the original README from the pre-rename repository and
  described an unrelated search-comparison application. It now accurately describes the
  NQueen project: solver modes (All / Unique / Single), feature table, correct solution
  layout, CI badge pointing to `Ramin-Developer/NQueen`, and correct `dotnet` build /
  test / run commands. Source-only change (`README.md`); no production code affected.

- **Coverage reporting: stopped hand-maintaining a stale number, registered CI
  automation as backlog.** Rewrote the `docs/ROADMAP.md` *Current State* "Code
  coverage" row so it no longer presents the frozen `40.24 % line / 23.36 % branch`
  (2025-04-23) figure as current reality â€” it is now kept only as a dated historical
  marker, with coverage described as measured on demand / per-PR, `branch` coverage
  called out as the metric to watch, and no hard percentage gate. Added a new
  `## Backlog â€” CI & Tooling` section registering a future GitHub Actions coverage
  workflow (`dotnet test --collect:"XPlat Code Coverage"` uploaded as an **artifact**,
  not committed report files; optional Codecov/Coveralls badge; no-regression ratchet
  rather than a fixed `fail-under`). Docs-only.

### Testing
- **Consolidated redundant solution-count tests + trait/API cleanup** â€” folded
  `UniqueCountingAccuracyTests` (Unique, boards 4â€“11) into
  `SolverSolutionCountTests` as a single `UniqueMode_Enumeration_CountMatchesExpected`
  theory that forces the enumeration path, removing a genuine duplicate with **zero
  coverage loss** (the 8 absorbed cases include boards 9â€“11 not otherwise
  enumeration-tested). Dropped the `ExpectedSolutions.GetUniqueCount/GetAllCount`
  wrapper indirection in that file in favor of the Domain
  `ExpectedSolutionCounts.GetUnique/GetAll` API (the `ExpectedSolutions` helper is
  retained for its other data consumers). Fixed two stray wrong-axis
  `[Trait("Category","Slow")]` entries in `LargeBoardAllSolutionCountsTests` to
  `[Trait("Speed","Slow")]`. **651/651 tests unchanged** (âˆ’8 removed, +8 absorbed),
  build clean.
- **Reorganized both test projects into behavior-based folders + unified trait
  taxonomy** â€” restructured `NQueen.UnitTests/Tests/` into `Solver/`, `Counts/`,
  `Symmetry/`, `Domain/`, `Shared/`, and `Registration/` (previously split across
  `Kernel/`, `NQueenSolver/`, `SymmetryPruning/`, `Console/`, and a `Slow/`
  subfolder that mirrored production file layout rather than behavior). All moves
  used `git mv` to preserve history; file-scoped namespaces were updated to match.
  Standardized `[Trait]` usage on two orthogonal axes â€” `Category` (behavior:
  `Solver`, `Counts`, `Symmetry`, `Registration`, `ViewModel`, `Validation`,
  `Converters`, `Services`, `Commands`) and `Speed` (`Slow`/`Heavy`; fast omitted)
  â€” replacing the prior inconsistent mix (e.g. `Slow` appearing under both
  `Category` and `Speed`). `NQueen.ViewModelTests` kept its already-behavioral
  folders and gained consistent `Category` traits. Enables fast inner-loop
  filtering (e.g. `dotnet test --filter "Speed!=Slow&Speed!=Heavy"`). Pure
  reorganization â€” **651/651 tests unchanged**, build clean, no coverage lost.
  Documented the convention in `docs/ROADMAP.md`.
- **Added Domain settings & context coverage** â€” introduced
  `SettingsAndContextTests` under `NQueen.UnitTests/Tests/Domain/`. Covers the
  previously-untested `BoardSettings` and `SimulationSettings` constants (with
  size/delay/threshold invariants and the mutable `ProgressThresholdPct`), the
  `SimulationContext` record (required args, optional sinks defaulting to
  `null`/`CancellationToken.None`, provided-sink pass-through, value equality, and
  `with` copies), and the three sink payload records `ProgressInfo`,
  `SolutionFoundInfo`, and `QueenPlacedInfo` (payload round-trip via
  `Memory<int>.Span`, plus `ProgressInfo` value equality). 15 new tests, all
  passing.
- **Added Console runner service-registration tests** â€” introduced
  `ConsoleServiceRegistrationTests` under `NQueen.UnitTests/Tests/Console/`.
  Covers `ConsoleServiceCollectionExtensions.AddNQueenServices`: formatter
  registration, the `BitmaskSolver` concrete registration and its
  `ISolver`/`ISolverBackEnd`/`ISolverFrontEnd` interface mappings, the
  console-specific `CountOnly` storage-mode defaults, transient solver lifetime
  (distinct instances), non-override of a pre-registered formatter, fluent
  chaining, and `App` resolution/construction. Added a `ProjectReference` from
  `NQueen.UnitTests` to `NQueen.ConsoleApp`. 11 new tests, all passing.
- **Added validation and GUI-converter edge-case tests** â€” introduced
  `BoardSizeValidatorTests` and `ConverterTests` under
  `NQueen.ViewModelTests/Tests/`. `BoardSizeValidatorTests` covers the
  FluentValidation board-size rules: the empty/whitespace guard, the non-integer
  guard, the below-minimum guard, the per-mode upper bounds (Single = 37,
  Unique = 25, All = 25) with their distinct messages, the unsupported-mode
  `ArgumentOutOfRangeException`, and the framework null-model `InvalidOperationException`
  contract. `ConverterTests` covers all three `IValueConverter`s
  (`DisplayModeToEnabledConverter`, `NullImageConverter`,
  `StringNotEmptyToVisibilityConverter`) including their `ConvertBack` behavior.
  36 new tests, all passing.
- **Added Kernel solver edge-case tests** â€” introduced `BitmaskSolverConfigTests`
  and `ProgressReporterTests` under `NQueen.UnitTests/Tests/Kernel/`. Covers the
  previously-untested `BitmaskSolver.DelayInMillisec` clamping rule (non-positive â†’
  0, below-minimum â†’ `MinDelayInMilliseconds`, at/above â†’ preserved), the
  constructor null-formatter `ArgumentNullException` guard, the two `Solve()`
  board-size guards (`InvalidOperationException` for `BoardSize <= 0`,
  `NotSupportedException` for `N > MaxBitmaskBoardSize`), `Dispose()` idempotency,
  and the internal `ProgressReporter` bucket logic (`totalTasks == 0` â†’ 100,
  bucket-crossing reporting, no re-report within a bucket, monotonic buckets).
  17 new tests, all passing.
- **Added dedicated unit tests for untested Domain model types** â€” introduced
  `PositionTests`, `LazyPositionListTests`, `SolutionTests`, and
  `SimulationResultsTests` under `NQueen.UnitTests/Tests/Domain/`, plus a
  supplemental `ExpectedSolutionCountsGetTests` covering the non-`Fast`
  `GetAll`/`GetUnique` lookups. Exercises both `Solution` constructors (array +
  packed `UInt128` round-trip), validation guards, lazy unpacking, and
  `SimulationResults` inferred/explicit counts and `IsTruncated`. 37 new tests,
  all passing.
- **Migrated the test suite from FluentAssertions to Shouldly** â€” replaced the
  commercially-licensed `FluentAssertions` 8.10.0 with the free, open-source
  `Shouldly` 4.3.0 across `NQueen.UnitTests`, `NQueen.ViewModelTests`, and
  `NQueen.TestShared`. Updated `Directory.Packages.props`, the three test project
  `PackageReference` items, and the global `Usings.cs` files, then converted all
  assertion call sites (`x.Should().Be(y)` â†’ `x.ShouldBe(y)`, exception assertions
  to `Should.Throw<T>(...)`, `HaveCount(n)` â†’ `.Count().ShouldBe(n)`,
  `ContainSingle()` â†’ `ShouldHaveSingleItem()`, `BeEquivalentTo` â†’ `ShouldBe`, etc.).
  No behavioral change â€” all 535 tests pass.

### GUI
- **GUI view naming consolidation** â€” renamed the remaining `UserControl`-suffixed views to a
  consistent, suffix-free semantic scheme so every view name reflects its role:
  - `ActiveSolutionUserControl` â†’ `SelectedSolutionBar` (matches its "Selected Solution" header
    and the `SelectedSolution` binding).
  - `ChessboardUserControl` â†’ `ChessboardView`.
  - `ListOfSolutionsUserControl` â†’ `SolutionListPanel`.
  Updated all references in `MainWindow.xaml`, `MainWindow.xaml.cs`, and the DI registrations in
  `GuiServiceCollectionExtensions.cs`. No `UserControl` suffix remains in the GUI project.
- **`SelectedSolutionBar` "Locations" label polish** â€” appended a colon (`Locations:`),
  set it to **Bold** for subtle emphasis, and replaced its hardcoded `Margin="0,0,8,0"`
  with the `LabelCellMargin` spacing token for consistency with the other panels.
- **Spacing-token consolidation (SimulationPanel)** â€” removed the last hardcoded layout
  literals: added a `ButtonInlineMargin` (`8,4`) token referenced by the Cancel/Simulate
  buttons, and applied the previously unused `FieldRowMargin` (`0,4`) token to the
  ProgressBar. Spacing-token utilization is now 100% (no visual change).
- **Comprehensive layout optimization and alignment improvements** (branch `fix/gui-issues`):
  - **Width optimization:** Reduced window default width from 1200px to 1105px (-95px / -7.9%) and 
    minimum width from 820px to 745px through systematic control sizing.
  - **Control sizing:** All input controls (TextBox, ComboBox, Slider) standardized to 120px width 
    with right alignment. Removed unnecessary stretching.
  - **Column widths:** Label column reduced from 200px to 185px, control column from 160px to 120px, 
    right panel column from 420px to 325px.
  - **Vertical spacing optimization:** Reduced `LabelCellMargin` and `InputCellMargin` from 
    `0,4,8,4` / `0,4,0,4` to `0,2,8,2` / `0,2,0,2` (saves ~40px across all panels).
  - **SimulationPanel compression:** Progress row height 36px â†’ 28px, ProgressBar margin 0,8 â†’ 0,4, 
    button margins 8px â†’ 4px vertical.
  - **Label text optimization:** 
    - "Solutions (Max Displayed: 5)" â†’ "Solutions (Max: 5)" 
    - "Memory Consumption (MB)" â†’ "Memory Usage (MB)"
  - **Flicker elimination:** Fixed-height progress row prevents layout recalculation during 
    simulation state changes.
  - **Pixel-perfect rendering:** Added `UseLayoutRounding="True"` and `SnapsToDevicePixels="True"` 
    to MainWindow, Viewbox, and PanelCardStyle to reduce sub-pixel rendering artifacts.
  - **Style cleanup:** Removed layout-interfering defaults from AppStyles.xaml (LabelStyle, 
    TextBoxNumericalStyle, ComboBoxStyle, SliderStyle, ButtonStyle, ProgressBarStyle).
  - **Save button layout:** Centered across both columns with a fixed 120px width to match the 
    other action buttons, no longer pushes grid layout.
  - **Technical note:** Bottom alignment of chessboard and control columns remains approximate 
    due to inherent panel content height requirements (~640px chessboard vs. ~660-680px total 
    panel stack including borders, headers, padding). Forcing exact equality would clip content. 
    Current state prioritizes content visibility while maintaining visual balance.

### Dependencies
- **Updated NuGet packages to latest compatible versions:**
  - `CommunityToolkit.Mvvm`: 8.4.0 â†’ 8.4.2
  - `FluentAssertions`: 8.8.0 â†’ 8.10.0
  - `Microsoft.Extensions.DependencyInjection`: 10.0.2 â†’ 10.0.9
  - `Microsoft.Extensions.Hosting`: 10.0.2 â†’ 10.0.9
  - `Microsoft.NET.Test.Sdk`: 18.0.1 â†’ 18.7.0
  - `coverlet.collector`: 6.0.4 â†’ 10.0.1
  - `coverlet.msbuild`: 6.0.4 â†’ 10.0.1
  - `Microsoft.VisualStudio.DiagnosticsHub.BenchmarkDotNetDiagnosers`: 18.3.36812.1 â†’ 18.7.37220.1
- **Documented FluentValidation license compliance:** Added inline comment confirming that
  FluentValidation 12.1.1 is compliant for this open-source MIT-licensed project under its
  free usage terms for open-source projects.

### Performance
- **Kernel performance â€” `BitboardNQueenSolver.CountSolutions` All-mode count-only DFS
  core ported from recursive to iterative.** Branch `perf/all-mode-iterative-core` off
  freshly-merged `main` (post-PR #19, `0582c13`); step 2.2 of the execution queue (from
  `Backlog â†’ Larger wins, scoped risk`). The recursive `Search` walked the bit-mask DFS via
  ~10 Gâ€“90 G `call` / `ret` pairs on top of its useful work for N = 16 / N = 18; the
  iterative port keeps the bit-mask state in registers and replaces the call stack with a
  `Span<Frame> stack = stackalloc Frame[n - startRow]` (max 32 Ã— 32 B = 1 KB on the stack,
  comfortably below any default thread-stack reservation), with a leaf-shortcut
  (`if (row + 1 == n) { count++; continue; }`) that skips the frame push for terminal rows.
  Modelled on the existing iterative pattern in `BitmaskSearchEngine.MainLoopCountOnly`.
  Same control flow at every dispatch site (parallel N â‰¥ 14 partitioner branch, parallel
  N < 14 simple split, sequential, odd-N centre-row tail), same per-thread `Interlocked.Add`
  reduction â€” behaviour-identical (oracle gate: 20 / 20 parity tests at N âˆˆ [1, 14] across
  both parallel and sequential). **A/B measurement (new
  `AllCountOnlyRecursiveVsIterativeBenchmark`, full job: 3 warmups, 15 iterations, both
  cells in the same job for environment-controlled comparison):** N = 16 = 143.8 ms ->
  139.3 ms (**-3.1 %**, ratio 0.97; CIs 99.9 % [142.6, 145.0] vs [138.5, 140.1],
  non-overlapping by 2.5 ms); N = 18 = 7,314.9 ms -> 7,098.5 ms (**-3.0 %**, ratio 0.97;
  CIs 99.9 % [7,258.2, 7,371.6] vs [7,075.0, 7,122.0], non-overlapping by 136.2 ms; 1
  outlier of 7.16 s removed from the iterative cell). N = 18 throughput moved from ~91.6 M
  to ~94.4 M solutions/sec on 28 logical cores. The decision gate (oracle parity at N âˆˆ [1,
  14] AND > 1 % wall-clock improvement at N = 18 with non-overlapping 99.9 % CIs AND
  non-regression at N = 16) cleared all three checks decisively. Plausible structural
  reason: the contiguous `Span<Frame>` keeps the working set small and L1/L2-friendly
  versus RyuJIT's recursive call frame, and the leaf-shortcut saves one frame push / pop
  per leaf solution â€” at N = 18 (~91 G nodes after half-board reduction) that's a
  meaningful amortised reduction. **First positive profile-driven finding after four
  consecutive negatives** (`perf/unique-iterative-core`, `perf/cached-diagonal-shifts`,
  `perf/all-mode-arraypool`, `perf/all-mode-symmetry-reduction`). Production swap
  implemented as a rename rather than a method-name change: iterative `SearchIterative` â†’
  `Search` (the production name is preserved), recursive `Search` â†’ `SearchRecursive`
  (kept `internal` so `AllCountOnlyRecursiveVsIterativeBenchmark` and the parity tests can
  reach it via `InternalsVisibleTo`). All four production call sites of `CountSolutions`
  (`BitmaskSolver.All.cs:79`, `BitmaskSolver.All.cs:111`, `BitmaskSolver.cs:280`,
  `NQueenBench.cs:11`) were untouched. Correctness preserved (535 / 535 tests green across
  `NQueen.UnitTests` + `NQueen.ViewModelTests`, including the +20 new parity tests:
  `BitboardNQueenSolverTests.CountSolutions_Parallel_MatchesRecursive(n: 1..14)` Ã— 14,
  `BitboardNQueenSolverTests.CountSolutions_Sequential_MatchesRecursive(n: 1, 4, 5, 8, 11,
  13)` Ã— 6, `BitboardNQueenSolverTests.CountSolutionsRecursive_OutOfRange_Throws(n: 0, 33)`
  Ã— 2). The recursive baseline + new A/B benchmark stay as permanent regression guards.
  Files changed: `NQueen.Kernel/Solvers/BitboardNQueenSolver.cs` (the rename + iterative
  `Search` body + Frame record-struct + internal `CountSolutionsRecursive` mirror),
  `NQueen.Kernel/NQueen.Kernel.csproj` (added `InternalsVisibleTo NQueen.Benchmarking`),
  `NQueen.Benchmarking/AllModeBenchmarks.cs` (new
  `AllCountOnlyRecursiveVsIterativeBenchmark`),
  `NQueen.UnitTests/Tests/Kernel/BitboardNQueenSolverTests.cs` (new parity-test theories).
- **Kernel performance â€” `BitboardNQueenSolver.CountSolutions` All-mode count-only parallel
  dispatch switched to a chunk-of-1 dynamic partitioner.** Branch `perf/all-work-stealing`
  off `main` (`f75c5ea`); Candidate queue #3 from the deferred perf track (source:
  `docs/ignored/Archive/Potential All Mode Improvements.txt:1-20`). The N >= 14 branch of
  `CountSolutions` previously fed the depth-2 work-item array directly to
  `Parallel.ForEach(items, ...)`, which uses a static range partitioner; on the dev machine
  (i7-14700K, 28 logical / 20 physical cores) that left tail stragglers because per-item
  cost spans orders of magnitude â€” centre-row first queens generate far larger subtrees
  than edge-row ones, so equal-count ranges produce wildly unequal wall-clock. The fix
  wraps the items array in
  `Partitioner.Create(items, EnumerablePartitionerOptions.NoBuffering)` so each worker
  pulls one item at a time and fast workers help drain the heavy items. Same items, same
  `Search` recursion, same per-thread reduction via `Interlocked.Add` â€” behaviour-identical.
  **A/B measurement (new `AllCountOnlyParallelScalingBenchmark`, full job: 3 warmups, 15
  iterations):** N = 16 = 182.0 ms -> 151.0 ms (**-17.0 %**, CI 99.9 % [180.1, 183.9] ->
  [149.5, 152.4], gap 27.7 ms with no overlap); N = 18 = 9,738 ms -> 7,389 ms (**-24.1 %**,
  CI 99.9 % [9,669, 9,807] -> [7,291, 7,487], gap 2,182 ms with no overlap). N = 18
  throughput moved from ~68 M to ~90 M solutions/sec on 28 logical cores. The larger win at
  N = 18 vs N = 16 matches the hypothesis: tail imbalance grows with subtree size, so the
  heavier the workload, the more headroom the dynamic partitioner recovers. Correctness
  preserved (424 / 424 unit tests green, including every All-mode count-only parallel gate:
  `BitboardNQueenSolverTests.CountSolutions_Parallel_*`,
  `LargeBoardAllSolutionCountsTests.AllMode_CountOnly_LargeBoards_Exact(n: 15)`,
  `HalfBoardFlagAllModeTests.CountOnly_AllMode_FlagOn_MatchesExpected(n: 15, 16, 17)`,
  `SolverParallelConsistencyTests.ParallelVsSequential_CountsMatch(n: 9..12, mode: All)`,
  `Slow.AllMode_CountOnly_LargeBoards_TotalMatches(n: 9..14)`,
  `BitmaskSolverAllModeTests.AllMode_CountOnly_N14_RoutesThroughBitboardCountSolutions`).
  Option B (a true `ConcurrentQueue<PartialState>` with depth-3 splitting and
  `LongRunning` Tasks) was designed as an escalation but is **not needed** for the current
  N range â€” Option A already cleared the Â±1 % noise band at both measured board sizes.
  Files changed: `NQueen.Kernel/Solvers/BitboardNQueenSolver.cs` (the partitioner swap,
  ~5 lines + comment) and `NQueen.Benchmarking/AllModeBenchmarks.cs` (new
  `AllCountOnlyParallelScalingBenchmark`, `[Params(16, 18)]`, same job settings as the
  Unique guard).
- **Kernel performance â€” `BitmaskSolver.CountUniqueFastHalfBoard` Unique-mode count-only
  parallel dispatch switched to the same chunk-of-1 dynamic partitioner.** Same commit /
  same branch as the All-mode fix above. The half-board parallel DFS at
  `NQueen.Kernel/Solvers/BitmaskSolver.CountUnique.cs:90` previously fed its depth-2
  work-item array (built by `BuildUniqueDepth2WorkItems`, col-0 restricted to the top half)
  directly into `Parallel.ForEach(items, â€¦)` with the default static range partitioner.
  Even though the canonical-prune gate (`EnablePartialReflectionPruning`) damps the
  first-queen variance somewhat, item-count-to-cores ratios at N = 16 / 17 are low enough
  that static slicing still leaves stragglers on 28 logical cores. The fix is one line â€”
  wrap the items array in `Partitioner.Create(items, EnumerablePartitionerOptions.NoBuffering)`
  so each worker pulls one item at a time. Same items, same `CountCanonicalDFS` recursion,
  same per-thread `Interlocked.Add` reduction â€” behaviour-identical. **A/B measurement
  (`UniqueFastHalfBoardEvenOddBenchmark`, full job: 3 warmups, 15 iterations):** N = 16 =
  248.9 ms -> 195.8 ms (**-21.3 %**, Â±1.29 ms vs Â±2.56 % baseline error, gap 53.1 ms with
  no CI overlap); N = 17 = 2,059.2 ms -> 1,419.5 ms (**-31.1 %**, Â±6.50 ms vs Â±0.53 %
  baseline error, gap 639.7 ms with no CI overlap). The N = 17 delta is in fact larger than
  the All-mode N = 18 delta â€” fewer total items relative to 28 logical cores makes the
  static-partitioner imbalance worse to start with, so the dynamic dispatcher recovers more.
  Same correctness gates green (513 / 513 across `NQueen.UnitTests` + `NQueen.ViewModelTests`,
  including all canonical-counting and reflection-pruning tests). The companion engine-path
  `Parallel.ForEach` in `NQueen.Kernel/Solvers/Engines/BitmaskParallelEngine.Unique.cs:52`
  is **deliberately untouched** â€” it is reachable only for `N < 16` count-only or for
  materialize/visualize paths, neither of which the regression-guard benchmark exercises.
  File changed: `NQueen.Kernel/Solvers/BitmaskSolver.CountUnique.cs` (~3 lines + comment).

### Docs
- **Test coverage baseline refresh (branch `test/coverage-report-refresh` â€” Step 4
  from `docs/ROADMAP.md` Active Track â€” Kernel Test Coverage).** Ran full test
  suite with `dotnet test --collect:"XPlat Code Coverage"` to establish fresh
  baseline metrics for the five shipped `BitmaskSolver.*.cs` dedicated test
  classes. Updated `docs/ROADMAP.md` Current State table: overall 40.24 % line /
  23.36 % branch coverage (2025-04-23). Updated Active Track table with
  per-partial baselines: `BitmaskSolver.cs` (root) 23.16 % / 16.50 %,
  `BitmaskSolver.Single.cs` 40.90 % / 39.68 %, `BitmaskSolver.All.cs` 53.27 % /
  31.66 %, `BitmaskSolver.Unique.cs` 37.33 % / 31.57 %. Note:
  `BitmaskSolver.CountUnique.cs` and `BitmaskSolver.Materialize.cs` are not
  reported separately by coverlet (methods may be inlined or merged during
  instrumentation); their dedicated test classes (`BitmaskSolverCountUniqueTests`
  with 14 tests, `BitmaskSolverMaterializeTests` with 7 tests) exist and execute
  successfully. Track complete: every `BitmaskSolver.*.cs` partial now has a
  dedicated test class and documented baseline coverage. Enhanced `.gitignore`
  with `*.tmp`, `.git-*.tmp.*`, `*.log` rules to prevent future temp-file clutter
  in Git Changes view.
- **`investigate/unique-materialize-gap` â€” "Unique CountOnly vs Materialize gap"
  investigation (Step 3 from `docs/ROADMAP.md` Investigations) closed as
  gap-already-eliminated (no production-code changes shipped).** Branch opened
  off `main` (`37b8fdf`) to investigate the historical ~5â€“6Ã— performance
  difference between Unique count-only and Unique materialize modes at
  N = 17â€“19, as noted in the ROADMAP Investigations backlog. Fresh baseline
  measurement via `UniqueHighNBenchmark` (ShortRun, 1 warmup / 3 iterations,
  N = 16â€“19) returned **CountOnly/Materialize ratios of 0.99â€“1.01Ã—** (all within
  measurement noise; essentially identical performance). The historical gap was
  **fully eliminated** by the two-phase split in `EnumerateUniqueVisualizeAdaptive`
  shipped earlier (CHANGELOG.md lines 696â€“710): Phase 1 streams/animates up to
  the visualization cap (â‰¤ 100 solutions by default), Phase 2 switches to
  count-only via `CountSolutions` to get the exact total without materialization
  overhead. The two-phase architecture correctly applies the same optimization to
  the Unique materialize path that was already present in the All-mode equivalent.
  Investigation concludes: no further action required; gap is eliminated by shipped
  code. No production changes; 535 / 535 tests stay green. Branch ships docs-only
  (ROADMAP.md updated to mark Step 3 as closed). Partial benchmark log archived as
  `NQueen.Benchmarking/baseline-unique-countonly-vs-materialize.log` for reference.
- **`perf/all-mode-iterative-search-bounds-elision` â€” "`Span<Frame>.get_Item`
  bounds-check elision in iterative `Search`" candidate (Step 2.4 of the perf execution
  queue, seeded from the Step 2.3 kill-check secondary discovery) closed as the **sixth
  profile-first negative finding in a row** (no production-code changes shipped).**
  Branch opened off freshly-merged `main` (post-PR #23, `f1552ac`) with the explicit
  scope of *deciding* whether replacing `stack[row - startRow]` reads/writes in
  `BitboardNQueenSolver.Search` (`NQueen.Kernel/Solvers/BitboardNQueenSolver.cs:199` and
  `:217`) with the canonical RyuJIT bounds-elision pattern â€” `ref Frame head = ref
  MemoryMarshal.GetReference(stack)` once + `Unsafe.Add(ref head, row - startRow)` for
  both the per-iteration backtrack-load and the push-store â€” would clear the > 1 %
  wall-clock decision gate at N = 18. Calibrated prior was **~50â€“70 % positive**
  (substantially higher than every previous candidate on this path) because the
  Step 2.3 (MRV heuristic) kill-check profile against
  `HalfBoardFlagAllModeTests.CountOnly_AllMode_FlagOn_MatchesExpected(n: 16)` had
  surfaced `Span<Frame>.get_Item` at **66.36 % Self [HOT]** â€” the **largest
  single-function Self attribution ever documented on this code path** and 2.6Ã— the
  entire `Search` body's combined Self. Branch baseline
  (`option-A-all-mode-baseline.md`) re-established same-session at
  N = 16 = 139.7 ms Â±0.40 %, N = 18 = 7,115.5 ms Â±1.01 % â€” within Â±1 % of the post-PR
  #20 iterative reference at both Ns. Decision gate fixed up front (mirroring PR #20):
  oracle parity at N âˆˆ [1, 14] across both `parallel: true` and `parallel: false` AND
  > 1 % wall-clock improvement at N = 18 with non-overlapping 99.9 % CIs AND
  non-regression at N = 16. **Variant A was implemented and measured** in this branch
  (~3 source lines: `using System.Runtime.InteropServices;` + the `MemoryMarshal.
  GetReference` ref + two `Unsafe.Add` rewrites). Oracle cleared cleanly: 535 / 535
  tests green including the 28 parity theories
  `BitboardNQueenSolverTests.CountSolutions_{Parallel,Sequential}_MatchesRecursive(n:
  1..14)`. **Same-session post-Variant-A measurement (same `AllCountOnlyParallelScaling
  Benchmark`, same job, same machine)**: N = 16 = 140.3 ms Â±0.52 % (Î” +0.43 %, post CI
  [139.57, 141.03] ms overlapping baseline CI [139.14, 140.26] ms by 0.69 ms â€” within
  noise, non-regression OK), N = 18 = 7,071.1 ms Â±0.47 % (Î” âˆ’0.62 %, post CI [7,037.90,
  7,104.30] ms overlapping baseline CI [7,043.89, 7,187.11] ms by 60.41 ms â€” **fails
  the > 1 % gate AND the non-overlapping-CI gate**). The point-estimate gain at N = 18
  (âˆ’44 ms) is smaller than the baseline run's own 99.9 % CI half-width (Â±71.6 ms), so
  it cannot be distinguished from run-to-run noise at the chosen confidence threshold.
  **Forensic disassembly evidence to settle *why* the gate failed**: captured the JIT-
  emitted assembly for `BitboardNQueenSolver.Search` in both forms via
  `DOTNET_JitDisasm=Search` on the same Release build, with tiered compilation off so
  only fully-optimized code emits. Baseline form (`stack[row - startRow]`) emits **two
  bounds-check sequences** in the inner loop â€” `cmp idx, length` + `jae G_M000_IG20` /
  `call CORINFO_HELP_RNGCHKFAIL` â€” one before the backtrack-load (`G_M000_IG08`,
  reading `frame.{Cols, D1, D2, Remaining}` from the stackalloc buffer) and one before
  the push-store (`G_M000_IG11`, writing the same fields). Variant A form
  (`Unsafe.Add(ref head, row - startRow)`) emits **zero bounds checks**: total `Search`
  body shrinks from 410 bytes to **383 bytes (âˆ’27 bytes, âˆ’6.6 %)**, the
  `CORINFO_HELP_RNGCHKFAIL` cold path block is eliminated entirely, and both inner-loop
  index computations drop directly into `shl idx, 5` + `add base` + the four `mov
  qword ptr` operations. **The bounds checks were real and Variant A successfully
  removed both** â€” yet the wall-clock did not move statistically. The structural lesson
  this closure ships: on this microarchitecture (Intel Core i7-14700K, X64 RyuJIT
  AVX2), the `cmp idx, length / jae cold` bounds-check pair is **essentially free at
  runtime**, despite costing instruction bytes â€” because the `jae` is virtually
  never-taken (out-of-bounds would be a bug), correctly-predicted by the static
  not-taken default; modern x86-64 cores fuse `cmp + jae` into a single front-end Âµop;
  and the pair runs in execution-port-parallel with the 4Ã—qword frame loads, never
  sitting on the latency-critical chain. The 66.36 % Self the profiler attributed to
  `Span<Frame>.get_Item` was the **frame-load itself** â€” the four `qword ptr [base + 0
  / 8 / 16 / 24]` reads from stackalloc memory â€” which the line-attribution model
  folded into the indexer's symbol along with the elidable check; the profiler's
  symbol-level Self attribution cannot distinguish "bounds check fired" from "memory
  load occurred" on a tight loop body. **Sixth profile-first negative finding** on the
  All count-only `BitboardNQueenSolver.Search` code path; the first one where the
  surfaced symbol-level signal was strong enough on paper (66.36 % Self) to justify a
  measure-and-decide pass and the JIT actually emitted the predicted code-shape change,
  yet the runtime cost of the eliminated work was below the measurement floor.
  **Candidate-evaluation bar permanently raised** for this code path: future candidates
  on `BitboardNQueenSolver.Search` now require either (a) `[DisassemblyDiagnoser]` /
  `DOTNET_JitDisasm` evidence of the proposed change's **dynamic** cost difference, not
  symbol-level Self alone, or (b) Âµarch reasoning explaining why the change reduces
  critical-path latency rather than instruction count. Production code reverted to its
  pre-experiment state on the same branch (matches `main` at `f1552ac` for
  `BitboardNQueenSolver.cs` content); branch ships docs-only matching PR #16 / #17 /
  #19 / #23 precedents. No production-code changes; no new benchmark (the existing
  `AllCountOnlyParallelScalingBenchmark` and `AllCountOnlyRecursiveVsIterativeBenchmark`
  from PR #15 / PR #20 served as the permanent regression guards). The branch baseline
  (`option-A-all-mode-baseline.md`) and the two JIT-disasm captures
  (`jit-disasm-baseline-search-only.txt`, `jit-disasm-variant-A-search-only.txt`) stay
  in tree under `NQueen.Benchmarking/BenchmarkDotNet.Artifacts/results/` as archived
  evidence (gitignored, but useful when bisecting future perf changes or evaluating
  bounds-elision-flavored candidates against the now-known noise floor). 535 / 535
  tests stay green (no production changes ship).
- **`perf/all-mode-mrv-heuristic` â€” "MRV (Minimum Remaining Values) heuristic for
  next-column branch ordering" candidate (from `Backlog â†’ Larger wins, scoped risk`;
  Step 2.3 of the execution queue) closed as the **fifth profile-first negative finding
  in a row** (no production-code changes shipped).** Branch opened off freshly-merged
  `main` (post-PR #22, `d4b26cc`) with the explicit scope of *deciding* whether the
  iterative `BitboardNQueenSolver.Search` (the production hot path after PR #20's swap)
  should be modified to pick the next column whose `available = ~(cols | d1 | d2) & mask`
  has the fewest set bits â€” the most-constrained variable, classical CSP fail-fast â€”
  rather than walking columns 0..N-1 in fixed order. Two structural shapes were on the
  table: Variant A (column reorder fixed at root, cheap per-iteration), Variant B
  (dynamic per-level recompute, more aggressive pruning at the cost of per-level popcount
  work). Branch baseline `branch-baseline-all-mode-mrv-heuristic.md` re-established at
  N = 16 = 140.4 ms Â±0.66 %, N = 18 = 7,043.0 ms Â±0.44 % â€” both within Â±1 % of the
  post-PR #20 iterative reference, confirming the prior session's environmental
  regression suspicion was a warm-up / scheduler artifact, not a code or toolchain
  regression. Decision gate established up front (mirroring the iterative-core branch):
  oracle parity at N âˆˆ [1, 14] across both `parallel: true` and `parallel: false` AND
  > 1 % wall-clock improvement at N = 18 with non-overlapping 99.9 % CIs AND
  non-regression at N = 16. Prior probability calibrated low (~10â€“20 % positive) because
  `Search` runs at register-tight bit-mask ops and MRV adds per-level popcount work
  *onto* the hot path. **The kill signal arrived from line-level CPU attribution before
  any production change** via `profile_unit_test` against
  `HalfBoardFlagAllModeTests.CountOnly_AllMode_FlagOn_MatchesExpected(n: 16)` â€” the
  production All-mode count-only dispatch (`BitmaskSolver.GetSimResultsAsync` â†’
  `EnumerateAllAdaptive(countOnly: true)` â†’ `BitboardNQueenSolver.CountSolutions` â†’
  `Parallel.ForEach` over depth-2 work items â†’ iterative `Search`). **Function-level
  rollup**: `BitboardNQueenSolver.Search` body 91.84 % Total / **25.48 % Self**, and
  `Span<Frame>.get_Item(int)` (the bounds-checked frame-load on backtrack) at **66.36 %
  Self [HOT]**. The 25.48 % `Search` body Self is the *combined* attribution for **all
  eight inline ops in the loop body** (`if (available == 0)` + backtrack pop, `bit =
  available & -available`, `available &= available - 1`, leaf-shortcut, frame push,
  diagonal-shift descend block, `row++`, and the per-row `available = ~(cols | d1 | d2)
  & mask` line MRV would manipulate). Eight inline ops sharing 25.48 % Self gives a
  per-op average around 3.2 % at most, with a heavily uneven actual distribution â€” and
  even on the most generous read, **no single inline op including the `available = â€¦`
  line plausibly clears 2â€“3 % Self attributable specifically to it**. The line folds
  into the bit-scan loop's per-iteration Self exactly the way the diagonal shifts
  `(d1 | bit) << 1` and `(d2 | bit) >> 1` did on `perf/cached-diagonal-shifts`
  (PR #16) â€” which is precisely the failure mode the kill criterion was written to
  detect. Beyond the line-attribution question, the dominant cost (`Span<Frame>.get_Item`
  at 66.36 % Self, **2.6Ã— the entire `Search` body's combined Self**) is cleanly outside
  MRV's lever entirely: MRV changes which column is branched next, but does not reduce
  the number of frames pushed onto the stack along the path to a solution (N queens
  still require N push/pop pairs along any successful branch). MRV would *add*
  per-level popcount work onto `Search`'s body â€” `(N - d)` popcount calls plus a
  min-reduction at depth `d`, 4â€“8 popcounts per descent at N = 16, each touching state
  that would otherwise stay in registers. The pruning savings would have to dominate
  that added ALU + register-pressure cost, but the line evidence above shows the
  bit-mask ops MRV's pruning would amortize against are *already* small â€” the dominant
  cost lives in the Span backtrack-load that MRV does not touch. The pattern reasserts:
  positives on this path require either *removing a per-leaf operation entirely*
  (PR #20's leaf-shortcut) or *re-targeting a structural inefficiency off the hot path*
  (PR #15's chunk-of-1 partitioner moved tail-imbalance work *off* `Search`); adding
  work *on* the hot path â€” even with plausible pruning upside â€” has now failed twice in
  identical fashion (this branch and PR #16). **Secondary discovery (out of scope but
  recorded for the perf backlog)**: `Span<Frame>.get_Item` at 66.36 % Self is a
  genuinely new signal on this code path. PR #20 swapped recursiveâ†’iterative and won
  âˆ’3.0 % at N = 18 / âˆ’3.1 % at N = 16; the post-PR #20 profile now shows the
  *replacement* mechanism (stackalloc Span<Frame> with bounds-checked indexing) is
  itself the dominant runtime cost, not an incidental one. A backlog entry seeding this
  hypothesis (likely `ref Frame f = ref MemoryMarshal.GetReference(stack)` +
  `Unsafe.Add` to elide the bounds check, with its own MEASURE-first correctness gates)
  is added to `docs/ROADMAP.md â†’ Backlog â†’ Kernel Performance â†’ Larger wins, scoped
  risk` so it can be picked up cleanly on a future branch. Acting on it inside this
  branch was deliberately not done â€” the kill criterion was written specifically to
  evaluate MRV; conflating two experiments would undermine the perf-discipline pattern
  (one branch = one MEASURE-first hypothesis). No production-code changes; no new
  benchmark (the existing `AllCountOnlyParallelScalingBenchmark` and
  `AllCountOnlyRecursiveVsIterativeBenchmark` from PR #15 / PR #20 already serve as
  permanent regression guards for this code path). The branch baseline
  (`branch-baseline-all-mode-mrv-heuristic.md`) and the kill-check evidence doc
  (`kill-check-mrv-heuristic.md`) both stay in tree under
  `NQueen.Benchmarking/BenchmarkDotNet.Artifacts/results/` as archived evidence
  (gitignored, but useful when bisecting future perf changes). 535 / 535 tests stay
  green (no production changes). Branch ships docs-only.
- **`perf/all-mode-symmetry-reduction` â€” "Symmetry reduction in All count-only path"
  candidate (from `Backlog â†’ Larger wins, scoped risk`) closed as the **fourth
  profile-first negative finding in a row** (no production-code changes shipped).**
  Branch opened off freshly-merged `main` (post-PR #18, `7d07a69`) with the explicit
  scope of *deciding* whether the remaining D4 factor of up to 4Ã— â€” beyond the existing
  half-board reflection captured by `BitboardNQueenSolver.CountSolutions` (`row0 âˆˆ
  [0, N/2)` + `count *= 2`, with center-row handling for odd N) â€” could be extracted via
  a port of the reflection-only forward-prefix prune `SearchHelpers.ShouldPrunePrefixFull`
  from the Unique path. Branch baseline `branch-baseline-all-mode-symmetry-reduction.md`
  re-established two cross-checking measurements on `7d07a69`:
  `AllCountOnlyN18Benchmark` N = 18 â‰ˆ 7,403 ms Â±0.67 %, and
  `AllCountOnlyParallelScalingBenchmark` N = 16 â‰ˆ 148.1 ms Â±0.78 %, N = 18 â‰ˆ 7,358.8 ms
  Â±0.77 % (cross-benchmark agreement at N = 18: 0.6 % apart, well inside run-to-run
  drift; N = 16 = 148.1 ms consistent with the post-PR-#15 expected band of 151.0 ms).
  Decision gate established up front: oracle gate (counts match
  `ExpectedSolutionCounts.AllSolutions` for all N âˆˆ [4, 18]) â€” non-negotiable; perf gate
  (Â±1 % wall-clock improvement at N = 18) + non-regression at N = 16 â€” must both clear
  to ship. **The kill signal arrived from code reading before any production change**:
  `SearchHelpers.ShouldPrunePrefixFull` (`SearchHelpers.cs:73-84`) is a stateless
  reflection-only forward-prefix prune that walks `for i in [0..depth]: if rows[i] >
  N-1-rows[i] return true; if rows[i] < N-1-rows[i] break`. The existing All count-only
  path already restricts row 0 to the top half (`BitboardNQueenSolver.cs:80`,
  `for (int row0 = 0; row0 < half; row0++)`); for any `row0 âˆˆ [0, N/2)` on **even N**,
  `row0 < N-1-row0` strictly â€” so the prune's loop hits `break` at `i = 0` and returns
  `false` for every node in the tree. The benchmark targets are N = 16 and N = 18 â€”
  both even â€” so porting the prune would fire **zero times** at the measured sizes.
  Added per-node work would be pure overhead with zero pruning benefit, guaranteeing
  regression at exactly the sizes the decision gate measures. The structural argument
  closes the entire candidate, not just the reflection-prune sub-design: the half-board
  restriction `row0 âˆˆ [0, N/2)` on even N already captures the maximal subgroup of the
  row-reflection prune; the remaining D4 factor of up to 4Ã— lives in the rotation
  symmetries (rot90, rot180, rot270), which are **not column-preserving** and therefore
  not amenable to forward-prefix pruning at all â€” they require leaf-level canonical-form
  checking, which on a path that runs at 99.99 % Self CPU on register-tight bit-mask
  operations (per the PR #17 trace evidence) is pure overhead. A quarter-board
  fundamental-domain enumeration with closed-form orbit weighting (Option B) would have
  bounded upside (â‰ˆ25-40 % wall-clock at best), non-trivial implementation
  (â‰ˆ200-300 lines + extensive correctness validation against the N â‰¤ 18 oracle), and
  a â‰ˆ75 % prior probability of becoming the negative finding regardless given the three
  preceding negatives â€” not pursued. No production-code changes; no new measurement
  artifact (the existing `AllCountOnlyN18Benchmark` and `AllCountOnlyParallelScalingBenchmark`
  established by PR #15 already serve as permanent regression guards for this code path).
  Branch ships docs-only.
- **`perf/all-mode-arraypool` â€” `ArrayPool<T>` for column / diagonal / row stacks on the
  All-mode materialize path (from `Backlog â†’ Larger wins, scoped risk`) profile-first
  investigation closed with a negative finding (no production-code changes shipped).**
  Third profile-first closure in a row, following the same pattern as queues #1
  (`perf/unique-iterative-core`) and #2 (`perf/cached-diagonal-shifts`). Branch opened
  off freshly-merged `main` (post-PR #16) with the explicit scope of *deciding* whether
  pooling the per-call `int[]` / `Frame[]` buffers in `BitmaskSearchEngine.CreateState`
  (`NQueen.Kernel/Solvers/BitmaskSearchEngine.cs:62-87`) and the per-solution `int[]`
  copies in `BitmaskSolver.All.cs` (the `new int[rowsFound.Length]` at line 48 of
  `RunAllUnified` and the `new int[N]` at line 119 of `CollectAllSampleSolutionsDFS`)
  via `ArrayPool<T>.Shared` would reduce GC pressure at N â‰¥ 18, **before** writing the
  pool plumbing. Three independent measurement attempts agreed on the negative branch:

  1. **`profile_unit_test` MEMORY at N = 14**
     (`BitmaskSolverAllModeTests.AllMode_Materialize_N14_RoutesThroughTwoPhasePath`) â€”
     the top-3 allocation types were all xUnit reflection plumbing
     (`System.String` 25,592 allocs / 2.20 MB, `System.Reflection.CustomAttributeType`
     23,955 allocs / 958 KB, `System.Reflection.CustomAttributeNamedParameter` 19,613
     allocs / 941 KB), with `createdBy` chains entirely in `System.Reflection.*` and
     `System.Text.StringBuilder`. **No user-code type cracked the top-3** â€” the All-mode
     materialize allocation surface was below the test-runner noise floor at N = 14.
     Trace preserved as `documentSessionId d27e4774-6318-4f84-8f46-4a8c486e775e`.
  2. **`run_benchmark` MEMORY against the existing
     `AllModeVariantsBenchmark.All_Sequential_Materialize`** at N = 12 and N = 15 â€”
     returned **timing-only output** (no `Gen0` / `Gen1` / `Gen2` / `Allocated` columns).
     The existing class does not carry `[MemoryDiagnoser]`, and per the established
     measurement-artifact-editing discipline (see
     `docs/ROADMAP.md â†’ Process (rule)`) production benchmarks are not retroactively
     decorated. Wall-clock at N = 15 was â‰ˆ 414 ms Â±1.4 % across all four
     (`SplitDepth` Ã— `EnablePruning`) cells â€” showing the materialize path is
     **insensitive** to the existing pruning / split-depth knobs, consistent with a
     workload dominated by the `MaxDisplayedCount`-capped phase-1 sample emission plus
     the phase-2 count-only DFS, not by search pruning.
  3. **`run_benchmark` MEMORY against a new purpose-built
     `AllModeMaterializeAllocationBenchmark`** â€” created on this branch with
     `[MemoryDiagnoser]`, `[Params(15, 18)]`, and the same job settings
     (3 warmups, 15 iterations) as `UniqueFastHalfBoardEvenOddBenchmark` and
     `AllCountOnlyParallelScalingBenchmark`. Measured **N = 15 â‰ˆ 82.40 ms Â±1.40 %,
     N = 18 â‰ˆ 7,420.97 ms Â±0.49 %** on the dev machine (i7-14700K, .NET 10.0.8),
     preserved as
     `NQueen.Benchmarking/BenchmarkDotNet.Artifacts/results/branch-baseline-all-mode-arraypool.md`.
     The `[MemoryDiagnoser]` **also emitted no allocation columns** at either size â€”
     when present, those columns are always reported, so their absence means per-op
     allocations are below BenchmarkDotNet's reporting threshold (typically < ~1 KB).
     The supplementary CPU trace included with the benchmark run
     (`documentSessionId 93efc046-ed82-4ac6-a8e0-a439f215d463`) was **decisive**:
     `BitboardNQueenSolver.Search(int, ulong, int, ulong, ulong, ulong)` at
     **99.99 % Total / 99.99 % Self**, with the recursion shape rising from 0.43 % Self
     at the outermost frame to 38.16 % / 28.11 % at depths 6â€“7. Source inspection
     confirmed `BitboardNQueenSolver.Search`
     (`NQueen.Kernel/Solvers/BitboardNQueenSolver.cs:95â€“122`) takes only `ulong` / `int`
     arguments, performs zero managed allocations, holds zero stack arrays, and uses
     zero `new` operators inside the recursion (the `// Allocation-free hot path`
     comment in the source is accurate).

  The decision gate established on the branch
  (`branch-baseline-all-mode-arraypool.md`: allocation hotspot must surface AND
  wall-clock A/B must clear Â±1 % at N = 18 â†’ ship; otherwise abandon) returned the
  **negative branch**. The phase-1 sample DFS (`CollectAllSampleSolutionsDFS`) does
  allocate a single `int[N]` per call and `int[N]` per solution copy at N > 25, but
  terminates within milliseconds (capped at `SimulationSettings.MaxDisplayedCount`
  samples) and is invisible against the 99.99 % Self of the phase-2 `Search`.
  Similarly, `BitmaskSearchEngine.CreateState` allocations (`int[N]` queen rows,
  `Frame[N]` stack, `int[N]` solution buffer) belong to `RunAllUnified`, which
  `EnumerateAllAdaptive(countOnly: false)` deliberately skips at N â‰¥ 14 â€” they are
  **never reached** on the path the ROADMAP candidate targets. **Outcome:** the
  `ArrayPool<T>` candidate is abandoned, `perf/all-mode-arraypool` ships docs-only plus
  the new `AllModeMaterializeAllocationBenchmark` as a **permanent regression guard**
  for the All-mode materialize allocation surface (durable irrespective of the
  experiment's outcome â€” it will catch any future regression on this path). The next
  perf branch picks from `docs/ROADMAP.md â†’ Backlog â†’ Kernel Performance â†’ Larger
  wins, scoped risk`; the remaining candidates are **Symmetry reduction in All
  count-only**, **Iterative core for All mode**, and **MRV heuristic**. Files changed:
  `docs/ROADMAP.md` (Next session, Active branch row, Recently shipped, Larger wins
  preamble + ArrayPool bullet struck through, the shipped depth-based work-stealing
  bullet removed per the document convention), `CHANGELOG.md` (this entry),
  `NQueen.Benchmarking/AllModeMaterializeAllocationBenchmark.cs` (new, ~50 lines), and
  `NQueen.Benchmarking/BenchmarkDotNet.Artifacts/results/branch-baseline-all-mode-arraypool.md`
  (new baseline document).
- **`perf/cached-diagonal-shifts` â€” Candidate queue #2 profile-first investigation closed
  with a negative finding (no production-code changes shipped).** Branch opened off
  freshly-merged `main` (post-PR #15) with the explicit scope of *deciding* whether
  `(d1|bit)<<1` / `(d2|bit)>>1` in `CountCanonicalDFS`
  (`NQueen.Kernel/Solvers/BitmaskSolver.CountUnique.cs:207`) should be replaced with a
  per-row cached shifted-mask table, **before** writing the cache. Re-ran
  `UniqueFastHalfBoardEvenOddBenchmark` under the full job (3 warmups, 15 iterations) on
  this `main` build to re-establish a baseline â€” **N = 16 â‰ˆ 195.7 ms Â±0.63 %, N = 17 â‰ˆ
  1,416.3 ms Â±0.53 %** on the dev machine (i7-14700K, .NET 10.0.8), preserved as
  `NQueen.Benchmarking/BenchmarkDotNet.Artifacts/results/branch-baseline-cached-diagonal-shifts.md`.
  Both values agree with the PR #15 post-merge measurement to within âˆ’0.05 % / âˆ’0.22 %,
  well inside the Â±1 % noise band. Line-level attribution was then collected via
  `profile_unit_test` against
  `BitmaskSolverCountUniqueTests.CountUniqueAdaptive_PreservesPruningFlags(n: 16, initialFlags: False)`
  (the N = 16 case routes through `CountUniqueFastHalfBoard` â†’ `CountCanonicalDFS`, the
  same hook that produced the queue-#1 negative finding on `perf/unique-iterative-core`).
  Result: **91.78 % Total inside the `Parallel.ForEach` body â†’ recursive
  `CountCanonicalDFS`**, with per-frame Self% peaking at 14.66 % (col 5), 13.85 %
  (col 6), 12.05 % (col 7) and tapering as the recursion unwinds (col 4 = 9.15 %, col 3
  = 4.87 %, col 2 = 1.96 %). The only non-trivial leaf in the trace was
  `BitOperations.TrailingZeroCount` at **5.17 % Self** (out-of-line despite its
  `[AggressiveInlining]` attribute, matching the queue-#1 trace). **The `(d1|bit)<<1`
  and `(d2|bit)>>1` expressions on `BitmaskSolver.CountUnique.cs:207` did NOT surface as
  a separate sample band** â€” they fold into the recursive `CountCanonicalDFS` per-frame
  Self% alongside the bit-scan loop body (`avail ^= bit`, `rows[col] = r`, the prune-gate
  branch). The decision gate established on the branch (â‰¥ 2â€“3 % Self attributable
  specifically to the shifts â†’ write the cache; < 1 % or folded into the bit-scan loop
  â†’ document negative finding and abandon) returned the **negative branch**. This
  empirically confirms the skeptical prior recorded in the original Candidate queue #2
  entry: because `bit = avail & -avail` is recomputed inside the loop and unique per
  iteration, a per-iteration "cache" of `(d1|bit)<<1` / `(d2|bit)>>1` cannot amortise
  across iterations â€” it would only rename two ALU ops that the JIT has already compiled
  into the bit-scan loop's per-frame Self time. **Outcome:** the per-row
  shifted-diagonal-mask table is abandoned, `perf/cached-diagonal-shifts` ships docs-only,
  and the next perf branch picks from `docs/ROADMAP.md â†’ Backlog â†’ Kernel Performance â†’
  Larger wins, scoped risk` (the original Candidate queue is now exhausted: queue #1
  abandoned, queue #2 abandoned, queue #3 shipped as PR #15). ROADMAP "Next session",
  "Candidate queue #2", "Current State â†’ Active branch", "Recently shipped", and the
  "Backlog â†’ Larger wins" preamble + bullet are updated to match.
- **`perf/all-work-stealing` opened off `main` (`f75c5ea`) â€” Candidate queue #3: depth-based work-stealing queue for All mode.** Branch targets the documented tail-imbalance at large N on >8 cores with the current root-only `Parallel.ForEach` scheduling (source: `docs/ignored/Archive/Potential All Mode Improvements.txt:1-20`). ROADMAP "Next session", "Candidate queue #3", and "Current State â†’ Active branch" updated to reflect the new active branch.
- **`perf/unique-iterative-core` â€” Option C profile-first investigation closed with a
  negative finding (no production-code changes shipped).** Branch was opened off
  freshly-merged `main` (`f75c5ea`) with the explicit scope of *deciding* whether
  `CountCanonicalDFS` (`NQueen.Kernel/Solvers/BitmaskSolver.CountUnique.cs:165-209`)
  should be ported to an iterative DFS, **before** writing the port. Re-ran
  `UniqueFastHalfBoardEvenOddBenchmark` under the full job (3 warmups, 15 iterations) on
  this `main` build to re-establish a baseline â€” **N=16 â‰ˆ 254.8 ms Â±1.25 %, N=17 â‰ˆ
  2,103.0 ms Â±0.93 %** on the dev machine (i7-14700K, .NET 10.0.8); the pre-event-migration
  reference of **244 ms / 2,042 ms** is retired in favour of these figures (the ~3â€“4 % delta
  is within natural cross-build drift). The same benchmark was re-run with
  `[CPUUsageDiagnoser]` to drop a CPU-sampling ETL at
  `NQueen.Benchmarking/BenchmarkDotNet.Artifacts/BenchmarkDotNet_UniqueFastHalfBoardEvenOddBenchmark_20260608_213732/1804E697-BC82-40D3-95F7-7D72D3B9E9D5/sc.user_aux.etl(x)`.
  `analyze_perf_trace` returned no findings against the raw ETL, so the line-level
  attribution was completed via `profile_unit_test` against
  `BitmaskSolverCountUniqueTests.CountUniqueAdaptive_PreservesPruningFlags(n: 16, â€¦)`.
  Result: ~90 % Total inside the `Parallel.ForEach` body â†’ `CountCanonicalDFS` recursion,
  with the deepest two frames (cols 13â€“14) carrying 16â€“19 % Self each, cols 10â€“12
  carrying 6â€“17 % Self each. **No call/ret/prologue/epilogue bucket appeared as a
  separate sample group** â€” the original â‰¥ 8 % gate cannot fire, so the iterative-DFS
  hypothesis is empirically refuted. The only non-trivial leaf in the trace was
  `BitOperations.TrailingZeroCount` at **5.01 % Self** (out-of-line despite its
  `[AggressiveInlining]` attribute); a one-line pre-experiment (Option C-2) routed it
  through a hand-inlined `Bmi1.X64.TrailingZeroCount` helper. The re-profile confirmed
  RyuJIT inlined the helper and the leaf physically vanished, but **wall-clock did not
  move** â€” N = 16 = 256.557 ms Â±1.11 % vs baseline 254.8 ms Â±1.25 % (+0.7 %, fully inside
  both noise bands). The 5 % attribution was sampling noise around the call site, not
  recoverable wall-clock work, so the C-2 change was reverted. **Outcome:** the
  iterative-DFS port is abandoned, `perf/unique-iterative-core` ships docs-only, and the
  next perf branch picks up Candidate queue #3 (**work-stealing for All mode**, source
  `docs/ignored/Archive/Potential All Mode Improvements.txt:1-20`). ROADMAP "Plan of
  work", "Current State â†’ Active branch", and "Candidate queue" are updated to match.
- **Stage 6 docs sweep â€” `README.md` Solver-Options preface and `docs/ROADMAP.md` backlog
  refreshed for the post-migration cancellation surface.** README "Solver Options" preface
  now points at the post-migration entry point â€” properties on `BitmaskSolver` are set before
  calling `GetSimResultsAsync(SimulationContext)` (not the legacy `Solve()`), with per-call
  sinks and a `CancellationToken` flowing through `SimulationContext`; the property table is
  unchanged. ROADMAP *Backlog â†’ Small wins, low risk* drops the stale "Throttle
  `IsSolverCanceled` reads" entry â€” the field was deleted in Stage 6 and the equivalent
  throttle on the cancellation-token poll (`(col & 0xF) == 0 && IsCancellationRequested` in
  `BitmaskSolver.CountUnique.cs::CountCanonicalDFS`) is already in place, so the subsection
  is now empty by intent rather than by oversight.
- **Post-event-migration sweep â€” `README.md` + `.github/copilot-instructions.md` updated.**
  Refreshed the now-stale terminology that referenced the deleted event surface: the project-tree
  caption in both files calls the Domain types `context records` (not `event-args`), the
  `copilot-instructions.md` types-bullet documents the three sink payload records
  (`ProgressInfo`, `SolutionFoundInfo`, `QueenPlacedInfo` in `NQueen.Domain.Context`) instead of
  the deleted `*EventArgs` types in the deleted `NQueen.Domain.EventArgs`, and the
  *Interface Conventions* block describes the post-Stage-6 surface â€” `ISolverFrontEnd` exposes
  only `DelayInMillisec` + `ProgressValue`; `ISolverBackEnd` exposes `UseCountOnlyAllMode` /
  `UseCountOnlyUniqueMode` / `GetSimResultsAsync(SimulationContext)`; notifications and
  cancellation flow per-call via `SimulationContext` (`IProgress<ProgressInfo>`,
  `IProgress<SolutionFoundInfo>` synchronous via `SynchronousProgress<T>`,
  `ChannelWriter<QueenPlacedInfo>` (conflating bounded channel with `DropOldest`), and a
  `CancellationToken`). Also fixed five U+FFFD replacement-character glyphs in
  `copilot-instructions.md` (left over from a prior bad encoding round-trip) â€” em-dashes and
  smart quotes are now the intended Unicode characters.
- **`docs/EVENT-MIGRATION-PLAN.md`** â€” new design document specifying a staged migration of the
  solver's `event` surface (`QueenPlaced` / `SolutionFound` / `ProgressValueChanged` +
  `SetSimulationToken` + `IsSolverCanceled`) to per-call push sinks (`IProgress<T>` + a conflating
  `Channel<T>` for the high-frequency animation stream + `CancellationToken`). Includes an as-built
  inventory, a behaviour-preserving **Stage 0** notification-seam extraction (which also resolves
  an `EnableEvents` gate inconsistency on the terminal 100% progress raises), a six-stage rollout,
  a risk table, a worth-it analysis, and a **Â§1a pre-work audit** to verify whether the existing
  manual leak mitigation (symmetric unsubscribe + nulling + `IDisposable`) removes the
  lapsed-listener leak correctly and completely before the migration begins.
- **`docs/ROADMAP.md`** â€” added a "Design docs awaiting execution" pointer under *Next session â€”
  start here* linking `EVENT-MIGRATION-PLAN.md`, noting it belongs on its own `refactor/solver-sinks`
  branch after the `test/suite-review` Factâ†’Theory consolidation merges.
- **Event migration Â§1a pre-work audit â€” finding: _preventive_, not corrective (no live leak).**
  Audited whether the existing manual lapsed-listener mitigation removes the leak correctly and
  completely (per `EVENT-MIGRATION-PLAN.md` Â§1a) before starting the migration. A workspace-wide
  search found **exactly six** subscription sites for the three solver events â€” all in
  `MainViewModel.Events.cs` (`+=` lines 38â€“40, matching `-=` lines 46â€“48) â€” and **zero lambda/
  `delegate` subscriptions** (the silent-leak pattern). The mitigation is sound on every axis:
  symmetric named-method subscribe/unsubscribe; an idempotent `SubscribeToSimulationEvents()` that
  unsubscribes first (cannot accumulate duplicates); a per-run subscribe/unsubscribe cycle driven
  by `ManageSimulationStatus(Started/Finished)`; and a disposal chain
  (`MainWindow.OnClosing` â†’ `MainViewModel.Dispose()` â†’ `UnsubscribeFromSimulationEvents()`). The
  DI lifetime graph (singleton `MainWindow` â†’ transient `MainViewModel` â†’ transient `ISolver`,
  each resolved exactly once) means the solver never outlives the VM, so the lapsed-listener
  condition is unreachable. **Conclusion:** the migration is *preventive* â€” its value is making the
  no-leak guarantee **structural** (impossible to reintroduce if DI lifetimes later change to
  per-run or multi-window), not fixing a live defect.

### Changed (NQueen.Kernel)
- **Event migration Stage 0 â€” notification-seam extraction (behaviour-preserving).** Collapsed the
  ~25 inlined solver event-raise sites scattered across `BitmaskSolver.Single.cs` / `.Unique.cs` /
  `.All.cs` / `.Materialize.cs` / `.cs` behind three private `[MethodImpl(AggressiveInlining)]`
  helpers on `BitmaskSolver` â€” `RaiseProgress(double)`, `RaiseQueenPlaced(Memory<int>, int)`,
  `RaiseSolutionFound(int[], int)` â€” so every notification now flows through a single chokepoint
  (the only three `event?.Invoke(...)` calls left in the kernel). This turns each later
  sink-migration stage into a one-helper-body change instead of a multi-file raise-site hunt.
- **Resolved the `EnableEvents` gate inconsistency (the one deliberate behaviour change).** The
  terminal `100.0` progress raises in `.Single.cs` / `.Unique.cs` / `.All.cs` / `.Materialize.cs`
  were previously **ungated** while the intermediate raises were gated, so a consumer with
  `EnableEvents = false` still received one final 100% callback. The gate now lives once in
  `RaiseProgress` and applies **uniformly**: a disabled progress sink reports nothing, terminal
  100% included. Harmless for current consumers (the GUI runs `EnableEvents = true` and finalises
  its progress bar via `ManageSimulationStatus(Finished)`; headless/count-only paths ignore
  progress), and verified by the full kernel + view-model suite (84 affected tests green,
  including the `*VisualizePath_FiresQueenPlacedAndSolutionFoundEvents` and progress-heartbeat
  tests).

### Changed (Event migration â€” Stage 1)
- **Progress â†’ `IProgress<ProgressInfo>`; the `Guid` simulation token is deleted.** The solver's
  `ProgressValueChanged` event and its run-correlation plumbing are replaced by a per-call push
  sink carried on `SimulationContext`:
  - **`NQueen.Domain`** â€” new `ProgressInfo(double Percent)` record struct (in
    `NQueen.Domain.Context`); `SimulationContext` gains an optional
    `IProgress<ProgressInfo>? OnProgress = null` parameter (null = "don't report", replacing the
    `EnableEvents = false` idiom for progress); `ISolverFrontEnd` drops
    `event ... ProgressValueChanged` and `SetSimulationToken(Guid)`; the now-orphaned
    `ProgressUpdateEventArgs` is removed.
  - **`NQueen.Kernel`** â€” `BitmaskSolver` captures `simContext.OnProgress` into a private
    `_onProgress` field in `GetSimResultsAsync`; `RaiseProgress` now forwards to
    `_onProgress?.Report(new ProgressInfo(percent))` (still gated by `EnableEvents`). The
    `_currentSimToken` field, `SetSimulationToken`, the event, and its `Dispose` null-out are
    gone. The dead `Guid SimulationToken` parameter is also removed from the internal
    `BitmaskSearchEngine.Request` record and its five construction sites (it was never read).
  - **`NQueen.GUI`** â€” `SimulateAsync` builds a fresh `new Progress<ProgressInfo>(OnProgressReported)`
    per run and passes it via `SimulationContext`; the `_currentSimulationToken` field, the
    `SetSimulationToken` call, the `Guid.Empty` completion guard, and the token reset in `Cancel`
    are deleted. The former `OnProgressValueChangedEvent` handler becomes `OnProgressReported`
    (the token guard disappears; the `IsSolverCanceled` guard and the Single+Visualize
    progress-visibility special-case are preserved).
- **Run correlation is structurally unnecessary now.** Because a new `Progress<T>` sink is created
  per `SimulateAsync` call, a previous run's callbacks can no longer reach the current view-model â€”
  the Guid token that the old `OnProgressValueChangedEvent` guard compared against is obsolete.
  Verified by the full suite (**513 / 513 green**), including the `ProgressBar_ShouldUpdate` test
  re-pointed to drive the `OnProgress` sink and the `ProgressRelayTests` heartbeat.

### Changed (Event migration â€” Stage 2)
- **Cancellation â†’ `CancellationToken` threaded through `SimulationContext`.** The view-model's
  `CancellationTokenSource` was previously vestigial (cancellation reached the kernel only via the
  `IsSolverCanceled` bool). It now carries a real signal end-to-end:
  - **`NQueen.Domain`** â€” `SimulationContext` gains an optional `CancellationToken Cancellation = default`
    parameter (a default token is never "cancellation requested", so direct `Solve()` callers and
    3-/4-arg construction sites are unaffected).
  - **`NQueen.Kernel`** â€” `BitmaskSolver` captures `simContext.Cancellation` into a private
    `_cancellation` field in `GetSimResultsAsync` and exposes a single internal
    `IsCancellationRequested => IsSolverCanceled || _cancellation.IsCancellationRequested`. Every
    hot-loop cancellation read and every engine `IsCanceled` callback in `.All.cs` / `.Single.cs` /
    `.Unique.cs` / `.CountUnique.cs` now reads through that one property (the `(col & 0xF) == 0`
    throttle on the count-unique read is preserved).
  - **`NQueen.GUI`** â€” `SimulateAsync` captures `CancellationTokenSource.Token` up front (so a
    `Cancel()` that disposes/recreates the CTS cannot swap the source mid-run) and passes it via
    `SimulationContext`.
- **`IsSolverCanceled` is kept as a thin shim this stage** (per the migration plan): the kernel
  honours both the bool and the token by OR-ing them, so the existing in-flight cancellation tests
  (which toggle the bool from event callbacks) stay green. The bool, the explicit
  `CancellationTokenSource` lifecycle, and the VM cancel guards collapse onto the
  `IAsyncRelayCommand` token as the single source of truth in **Stage 5**. Verified by the full
  suite (**513 / 513 green**).

### Changed (Event migration â€” Stage 3)
- **`SolutionFound` â†’ `IProgress<SolutionFoundInfo>` (synchronous, dual-emit).** The view-model now
  receives materialised solutions through a per-call sink on `SimulationContext` instead of the
  `SolutionFound` event:
  - **`NQueen.Domain`** â€” new `SolutionFoundInfo(Memory<int> Solution, int BoardSize, UInt128 PackedCanonical)`
    record struct (in `NQueen.Domain.Context`); `SimulationContext` gains an optional
    `IProgress<SolutionFoundInfo>? OnSolutionFound = null` parameter.
  - **`NQueen.GUI`** â€” new `SynchronousProgress<T>` adapter whose `Report` runs the handler
    **inline on the calling thread** (unlike `System.Progress<T>`, which posts asynchronously).
    This is required because the solver reports from a reused depth-first-search buffer that is
    overwritten as the search continues, so the handler must copy the payload (`Memory<int>.ToArray()`)
    before control returns to the solver â€” exactly the synchronous semantics the event had. The
    former `OnSolutionFoundEvent` becomes `OnSolutionFoundReported(SolutionFoundInfo)` with an
    identical body (synchronous batch add; `ObservableSolutions` mutations still marshalled through
    `IDispatcher`). `SimulateAsync` builds the sink and passes it via `SimulationContext`; the VM no
    longer subscribes to `SolutionFound`.
  - **`NQueen.Kernel`** â€” `BitmaskSolver` captures `simContext.OnSolutionFound` into a private
    `_onSolutionFound` field; `RaiseSolutionFound` now **dual-emits** â€” it still raises the
    `SolutionFound` event *and* reports to the sink, under the same
    `EnableEvents && !_eventsSuppressedAfterCap` gate.
- **The event is retained as a thin shim this stage** (per the migration plan): five kernel unit
  tests subscribe to `BitmaskSolver.SolutionFound` directly, so dual-emit keeps them green; the
  event and `SubscribeToSimulationEvents` plumbing are deleted in **Stage 5**.

### Changed (Event migration â€” Stage 4)
- **`QueenPlaced` â†’ conflating `Channel<QueenPlacedInfo>` (drop-oldest, dual-emit).** The
  high-frequency partial-prefix stream that drives board animation now flows through a bounded,
  keep-latest channel drained by the existing visualization `DispatcherTimer`, instead of the
  `QueenPlaced` event. At large N with zero delay the solver can fire this notification extremely
  fast; an `IProgress<T>.Report` per placement would `Post` to the dispatcher on every call and
  flood it, so this one stream is modelled as a channel while progress and solutions stay on
  `IProgress<T>`:
  - **`NQueen.Domain`** â€” new `QueenPlacedInfo(Memory<int> Solution, int BoardSize, UInt128 PackedCanonical)`
    record struct (in `NQueen.Domain.Context`); `SimulationContext` gains an optional
    `ChannelWriter<QueenPlacedInfo>? OnQueenPlaced = null` parameter (null = "don't animate", used by
    Hide / count-only runs). `System.Threading.Channels` is added to the Domain/Kernel/GUI global
    usings (it is not part of implicit usings).
  - **`NQueen.Kernel`** â€” `BitmaskSolver` captures `simContext.OnQueenPlaced` into a private
    `_onQueenPlaced` field; `RaiseQueenPlaced` now **dual-emits** â€” it still raises the `QueenPlaced`
    event *and* `TryWrite`s a `QueenPlacedInfo` to the channel, under the same
    `EnableEvents && !_eventsSuppressedAfterCap` gate. Because the channel drain is deferred to the
    UI timer, the prefix is **copied** (`rows.ToArray()`) before the write; the `_onQueenPlaced?.`
    null-conditional short-circuits that copy entirely when no channel is wired (Hide / benchmark /
    headless), so those paths pay zero extra cost.
  - **`NQueen.GUI`** â€” `SimulateAsync` creates the channel only in Visualize mode via
    `Channel.CreateBounded<QueenPlacedInfo>(new BoundedChannelOptions(1) { FullMode = BoundedChannelFullMode.DropOldest })`,
    passes `channel.Writer` through `SimulationContext`, starts the drain (`StartQueenPlacedDrain`),
    and completes the writer in `finally`. The former `OnQueenPlacedEvent` handler is replaced by
    `DrainQueenPlacedChannel`, invoked from each `VisualizationTimer_Tick` on the UI thread: it reads
    to the most recent prefix (keep-latest), stages it into `_pendingPrefixRows`/`_pendingDepth`, and
    the render logic preserves both animation paths â€” **one column per tick** when a delay is set and
    the **full latest prefix** at zero delay (the timer throttles to ~1 ms). The VM no longer
    subscribes to `QueenPlaced`; `_uiDispatcher.Invoke` marshalling is no longer needed since the
    drain already runs on the dispatcher.
- **The event is retained as a thin shim this stage** (per the migration plan): three kernel/
  view-model tests subscribe to `BitmaskSolver.QueenPlaced` directly, so dual-emit keeps them green;
  the event and the visualization-timer subscription plumbing are deleted in **Stage 5**.

### Changed (Event migration â€” Stage 5)
- **The solver event scaffolding is removed.** With every consumer migrated to push sinks in
  Stages 1â€“4, the two remaining notification `event`s and their payload types are deleted:
  - **`NQueen.Domain`** â€” `ISolverFrontEnd` drops `event ... QueenPlaced` and
    `event ... SolutionFound` (it now exposes only `DelayInMillisec` / `ProgressValue`); the
    `QueenPlacedEventArgs` and `SolutionFoundEventArgs` types are deleted along with the now-dead
    `global using NQueen.Domain.EventArgs;` in Domain / Kernel / GUI / ViewModelTests. The
    `QueenPlacedInfo` / `SolutionFoundInfo` XML docs drop their "mirrors the legacy EventArgs /
    retained until Stage 5" notes.
  - **`NQueen.Kernel`** â€” `BitmaskSolver` removes both `event` declarations; `RaiseQueenPlaced` and
    `RaiseSolutionFound` become **sink-only** (`_onQueenPlaced?.TryWrite(...)` /
    `_onSolutionFound?.Report(...)`) under the same `EnableEvents && !_eventsSuppressedAfterCap`
    gate, and `Dispose` no longer nulls the events. `EnableEvents` is retained as the notification
    master-switch (it now gates the sinks rather than events).
  - **`NQueen.GUI`** â€” the vestigial `SubscribeToSimulationEvents` / `UnsubscribeFromSimulationEvents`
    methods (no-ops after Stage 4) and all seven call sites are deleted from `MainViewModel` and its
    `Commands` / `Validation` partials; the `_hasProgressTick` reset they performed is already done
    by `ResetProgress()` at simulation start.
- **Tests migrated off the events.** A shared synchronous `SynchronousProgress<T>` and a
  `CallbackChannelWriter<T>` are added to `NQueen.TestShared` so kernel/view-model tests observe the
  `OnSolutionFound` and `OnQueenPlaced` sinks deterministically on the producing thread. Six tests in
  `BitmaskSolverSingleModeTests`, `BitmaskSolverUniqueTests`, `BitmaskSolverAllModeTests`, and
  `SolverTests` are rewritten to pass the sinks via `SimulationContext` (the in-flight cancellation
  cases now flip `IsSolverCanceled` from the first sink callback); the `Fires*Events` names become
  `Pushes*Notifications`.
- **`IsSolverCanceled` is retained this stage** as the cancellation shim (it still backs the
  in-flight-cancellation tests and the Console / Benchmarks call sites); collapsing it onto the
  `CancellationToken` is a separate follow-up.

### Fixed (Event migration â€” Stage 4 follow-up: Visualize animation regressions)
- **Build-up animation halted after the first solution in Visualize mode** (most visible for
  N = 5 Unique, but it affected every Visualize run). Symptom: the queen-placement animation
  played until the first solution was found, then froze â€” subsequent solutions still streamed into
  the list, but the board never moved again. The `SelectedSolution` setter
  (`MainViewModel.Commands.cs`) unconditionally calls `StopVisualizationTimer()`, which since
  Stage 4 also **nulls `_queenPlacedReader`** and disposes the `DispatcherTimer`. Because
  `OnSolutionFoundReported` auto-selects every solution it finds (`SelectedSolution = sol`), the
  first solution tore down the animation pipeline; the keep-latest channel drain then short-circuited
  (`reader == null`) for the rest of the run. Pre-Stage-4 this was masked because the old
  `QueenPlaced` **event** re-rendered directly on the next placement; the channel drain has no such
  re-arm. **Fix:** the `SelectedSolution` setter now leaves the board to the animation timer while a
  Visualize run is live (`IsSimulating && DisplayMode == Visualize`) â€” it still tracks the selection
  but no longer stops the timer or statically repaints mid-run. The final solution is rendered at
  end-of-run by `ManageSimulationStatus(Finished)` exactly as before.
- **`SimulationCompleted` now fires *after* the final board render.** The completion event was
  raised before the end-of-run `ChessboardVm.PlaceQueens(first.Positions)` paint, so subscribers
  (and tests awaiting completion) could observe an unrendered board. Moving the
  `SimulationCompleted?.Invoke(...)` to the end of the `Finished` transition makes the fully-painted
  final state observable on completion â€” this latent ordering bug was surfaced (not caused) by the
  animation fix above. Full fast suite stays green: 424 unit + 89 view-model tests pass.
- **All-mode Visualize never animated (all solutions appeared at once).** Unlike Unique mode â€”
  which `HandleModeCommon` routes to `EnumerateUniqueVisualizeAdaptive()` when
  `DisplayMode == Visualize` â€” All mode always went through `EnumerateAllAdaptive(countOnly: false)`
  â†’ `RunAllUnified()`, which **hardcodes** `DisplayMode.Hide`, `DelayInMillisec: 0`, and a **no-op
  `OnQueenPlaced`**, so it never streamed queen placements to the animation channel; only the
  `SolutionFound` sink fired, dumping every sample into the list instantly. **Fix:** added
  `EnumerateAllVisualizeAdaptive()` (in `BitmaskSolver.All.cs`), a two-phase path mirroring the
  Unique one â€” **Phase 1** runs the animated full-board DFS (streams `QueenPlaced` /
  `SolutionFound`, collects up to `MaxDisplayedCount` samples, then stops early at the
  cap); **Phase 2** computes the exact total via the fast half-board
  `BitboardNQueenSolver.CountSolutions`. `HandleModeCommon` now routes All+Visualize to it. Stopping
  Phase 1 at the cap is required because the engine sleeps `DelayInMillisec` between every placement
  while visualizing; visualization is capped at `MaxVisualizeBoardSize` (N â‰¤ 10) so the silent
  Phase-2 count is effectively instant. Full fast suite stays green: 424 unit + 89 view-model tests
  pass.
- **All-mode list selection rendered the wrong board for every non-first solution.** After an
  All-mode run finished, `SimulateAsync` rebuilds the list via `ExtractCorrectNoOfSols()`, which
  clears `ObservableSolutions` (the distinct boards streamed during the run) and repopulates it from
  `SimulationResults.Solutions`. Those come from `BuildResults`, which unpacks whatever key the
  solver stored in `_solutions`. All-mode stored `SymmetryHelper.GetCanonicalKey(rowsFound)` â€” the
  **canonical** (lexicographically-minimal) symmetry transform â€” at all three All-mode materialize
  sites (`RunAllUnified`, `EnumerateAllVisualizeAdaptive`, `CollectAllSampleSolutionsDFS`). Because
  All mode surfaces *every* variant, multiple distinct boards collapse onto the same canonical key,
  so clicking any list entry after the first re-rendered an identical placement. (Unique mode is
  unaffected: it pre-filters to `IsIdentityCanonical` boards, so each stored key already *is* the
  distinct board.) **Fix:** the three All-mode sites now store the **actual** board via
  `SymmetryHelper.PackRows(rowsFound)` (the exact inverse of `Solution.Unpack`), so each list entry
  renders its own placement. Full fast suite stays green: 424 unit + 89 view-model tests pass,
  including the All-mode distinctness regression guards.

### Changed (Event migration â€” Stage 6)
- **`IsSolverCanceled` collapsed onto the `CancellationToken`.** With every consumer now threading
  a real token through `SimulationContext.Cancellation` (Stages 1â€“5), the legacy `IsSolverCanceled`
  bool is removed as a redundant second source of truth for cancellation:
  - **`NQueen.Domain`** â€” `ISolverBackEnd` no longer exposes `IsSolverCanceled` (`UseCountOnlyAllMode`,
    `UseCountOnlyUniqueMode`, and `GetSimResultsAsync` are the only members that remain).
  - **`NQueen.Kernel`** â€” `BitmaskSolver` deletes the `IsSolverCanceled` field; the internal
    `IsCancellationRequested` property now reads `_cancellation.IsCancellationRequested` directly
    (no longer OR-ed with the bool). Every hot-loop check and every `BitmaskSearchEngine`
    `IsCanceled` callback in `.All.cs` / `.Single.cs` / `.Unique.cs` / `.CountUnique.cs` reads
    through that single property (the `(col & 0xF) == 0` throttle on the count-unique read is
    preserved).
  - **`NQueen.GUI`** â€” `SimulateAsync` continues to capture `CancellationTokenSource.Token` up front
    so a `Cancel()` that disposes/recreates the CTS cannot swap the source mid-run; the post-await
    guard, the catch-block guard, and the `finally`-block guard now read the captured local. The two
    `_solver.IsSolverCanceled = â€¦` write sites in `Commands.cs` and the four `_solver.IsSolverCanceled`
    reads in `Events.cs` / `Progress.cs` are gone (the latter now read
    `CancellationTokenSource?.IsCancellationRequested == true`).
  - **Headless callers** â€” the dead `IsSolverCanceled = false` initialiser lines are removed from
    `NQueen.Console/Program.cs`, `NQueen.Console/Commands/DispatchCommands.cs` (three branches), and
    `NQueen.Benchmarking/ConsolePruningImpactBenchmarks.cs` (four benchmarks). With the flag gone
    they had no purpose â€” a default `CancellationToken` is never cancelled.
- **Tests migrated.** Five tests are rewritten to drive cancellation through a local
  `CancellationTokenSource` instead of toggling the deleted bool:
  - `BitmaskSolverSingleModeTests.SingleMode_VisualizePath_HonorsInFlightCancellation` â€”
    `cts.Cancel()` from the first `QueenPlaced` sink callback.
  - `BitmaskSolverUniqueTests.UniqueMode_VisualizePath_HonorsInFlightCancellation` â€” same pattern
    (N=8, Unique).
  - `BitmaskSolverAllModeTests.AllMode_Materialize_HonorsInFlightCancellation` â€” `cts.Cancel()` from
    the first `SolutionFound` sink callback.
  - `BitmaskSolverModeTests.GetSimResults_CancelledBeforeRun_ReturnsEmptyOrZero` â€” pre-cancelled
    token; the redundant `try/finally` reset is gone.
  - `SolverTests.BitmaskSolver_SingleMode_ShouldIgnorePreSetCancellationFlag` is **rewritten and
    renamed** to `BitmaskSolver_SingleMode_HonorsPreCancelledToken_ReturnsWithoutThrowing`,
    switching from synchronous `solver.Solve()` to `await solver.GetSimResultsAsync(ctx)` so the
    token actually reaches the kernel; the impossible-under-the-new-model
    `IsSolverCanceled.Should().BeFalse()` assertion is dropped.
- Verified by build (0 errors / 0 warnings) and the fast suite (**489 / 489 green** â€” 400 unit +
  89 view-model). The post-migration docs sweep (`README.md` Solver-Options preface,
  `.github/copilot-instructions.md` event-args note, `docs/ROADMAP.md` stale backlog bullet) ships
  alongside this entry â€” see *Docs* above.

### Changed (NQueen.Kernel)
- **Unified the two Visualize materialize paths into one method.**
  (`BitmaskSolver.All.cs`) and `EnumerateUniqueVisualizeAdaptive` (`BitmaskSolver.Unique.cs`) were
  byte-for-byte identical except for two mode-specific points, so they are now a single
  `EnumerateVisualizeAdaptive(bool isUnique)` in `BitmaskSolver.cs`. The two real differences are
  parameterised: Phase 1 applies the `IsIdentityCanonical` filter only when `isUnique` (All keeps
  every variant), and Phase 2 counts via `CountUniqueAdaptive` for Unique vs the symmetry-reduced
  `BitboardNQueenSolver.CountSolutions` for All. Sample storage is now uniformly
  `SymmetryHelper.PackRows` â€” correct for both modes because a Unique sample has already passed
  `IsIdentityCanonical`, so its raw packing equals its canonical key. This also dropped the
  unreachable `> 25` packed/raw branch from the old Unique path (Visualize is capped at
  `MaxVisualizeBoardSize` = 10). `HandleModeCommon` now routes both modes' Visualize runs to the
  shared method. Behaviour-preserving: full suite stays green (424 unit + 89 view-model).

### Changed (NQueen.UnitTests)
- **Factâ†’Theory test consolidation (coverage-preserving)** â€” merged near-identical `[Fact]`
  methods (and `[Fact]` methods that looped internally over inputs) into parameterised
  `[Theory]` + `[InlineData]` cases across six files, reducing test-method count while keeping
  every input scenario as a visible, individually-reported case:
  - `DomainUtilityTests.cs` â€” `IntArrayStructuralComparer.Equals` (3â†’1), `MemoryIntArrayComparer.Compare`
    (4â†’1 via `Math.Sign`, plus a literal duplicate removed), `GetAllFast`/`GetUniqueFast` count lookups (Theory-merged).
  - `SymmetryHelperExtendedTests.cs` â€” `ApplyAdvancedSymmetryPruning` "mask unchanged" (2â†’1) and
    "Column 0 cuts to half" (2â†’1).
  - `SearchHelpersTests.cs` â€” `ShouldPrunePrefixFull` (4â†’1; rotate-180 regression guard kept separate).
  - `BitmaskSolverAllModeTests.cs` â€” folded the internal `foreach {2,3}` zero-solution Fact into the
    existing `AllMode_CountOnly_SmallN` Theory.
  - `BitmaskSolverUniqueTests.cs` â€” `UniqueMode_NoSolutionExists` internal-`foreach` Fact â†’ Theory(2,3).
  - `BitmaskSolverCountUniqueTests.cs` â€” three `PreservesPruningFlags` Facts â†’ one Theory.
  - `SolutionFormatterTests.cs` â€” zero-/one-based formatting (2â†’1).
  - `BitboardNQueenSolverTests.cs` â€” out-of-range throw cases (2â†’1).
  - Heterogeneous-assertion and distinct-routing-branch Facts were intentionally left as Facts.
    Fast suite stays green: 424 unit + 89 view-model tests pass.

### Added (NQueen.GUI)
- **`AppStyles.xaml` `PanelCardStyle`** â€” a re-templated `GroupBox` that replaces the Win32
  etched frame with a flat, square card: a bold header band (with a 1px bottom separator)
  over a content row, content padding owned by the template (`Padding` setter =
  `PanelContentMargin`), and predictable sizing (no header notch). It stays a `GroupBox` so
  the `Header` still labels the group for UI Automation / screen readers. A small brush
  palette (`PanelBackgroundBrush`, `PanelBorderBrush`, `AccentBrush`, `ProgressBrush`,
  `SliderTrackBrush`) was added as the single source of truth for colour, and the existing
  `ButtonStyle` / `ProgressBarStyle` / `SliderStyle` were wired to it (appearance-neutral).
- **`NumericUtils.FormatWithSpaceSeparator(ulong)`** â€” a `ulong` overload mirroring the
  existing `long` one, so the (unsigned) solution count can be formatted with space
  thousands-separators without a lossy cast.
- **`AppStyles.xaml` colour/typography tokens** â€” the brush palette gained `SurfaceBrush`
  (White), `TextPrimaryBrush` (Black), `TextMutedBrush` (Gray), `TextSubtleBrush`
  (DarkSlateGray), `SelectionForegroundBrush` (Crimson), and the error trio
  `ErrorBorderBrush` / `ErrorBackgroundBrush` / `ErrorForegroundBrush` (the exact literals
  previously inlined in `LabelErrorStyle`), plus a `CaptionFontSize` (`sys:Double` = 11)
  typography token. These are now the single source of truth for the per-view colours and
  caption sizes that used to be hard-coded.

### Changed (NQueen.GUI)
- **XAML magic-constant cleanup (appearance-neutral)** â€” every literal colour and caption
  `FontSize` across the seven view XAMLs was routed through the new `AppStyles.xaml`
  brushes / `CaptionFontSize` token (e.g. `Background="White"` â†’ `{StaticResource
  SurfaceBrush}`, `Foreground="Black"` â†’ `{StaticResource TextPrimaryBrush}`, the list
  selection `Crimson` â†’ `{StaticResource SelectionForegroundBrush}`, the two `FontSize="11"`
  captions â†’ `{StaticResource CaptionFontSize}`), and `LabelErrorStyle` was rewired onto the
  error brushes. All values are byte-identical, so rendering is unchanged.
- **Panel rollout to `PanelCardStyle`** â€” `InputPanelUserControl`, `OutputPanelUserControl`,
  `SimulationPanelUserControl`, `AdvancedSettingsPanel` and the `ActiveSolutionUserControl`
  header all moved from inline GroupBox chrome (`Background`/`BorderBrush`/`BorderThickness`/
  `Padding` literals + an inner `Grid Margin`) to the shared card style. `ActiveSolution`
  keeps its White/Gray look via local instance values; the now-redundant rounded
  `WhiteSmoke` header `Border` in `MainWindow.xaml` was made layout-only. `AdvancedSettingsPanel`
  was also normalised to the `LabelCellMargin` / `InputCellMargin` spacing tokens.
- **Solution-count formatting** â€” the three `NoOfSolutions` assignment sites
  (`MainViewModel.Commands.cs` Ã—2, `MainViewModel.cs`) now use
  `NumericUtils.FormatWithSpaceSeparator` (space groups) instead of `:N0` (culture comma),
  matching `MemoryConsumption`.
- **`OutputPanelUserControl.xaml` (Solution Summary)** â€” both the descriptive labels and
  their values are now right-justified: the label column stretches (`*`, right-aligned) so
  each caption sits directly left of its value, and the value column is `Auto`/right-aligned
  flush to the panel edge. A hidden width-sizer `Label` holding the largest representable
  count (`18 446 744 073 709 551 615`) pins the value column wide enough that no count clips,
  even for All-mode at high N.
- **`MainWindow.xaml` right control column** â€” widened from `300` to `420` (design canvas
  `1140` â†’ `1260`) so the Solution Summary no longer clips at high N. The four panels share
  one grid column, so they expand together with right edges aligned. The column was
  restructured into a space-between grid (`Auto` panel rows separated by `*` gap rows) and
  `MainWindow.xaml.cs` `ApplyDesignLayout` now sets `controlColumn.MinHeight` to
  `DesignBoardSize` (mirroring `solutionList.Height`), so the panels plus the inter-panel
  gaps total at least the chessboard height with tops and bottoms aligned, and the column
  grows rather than clipping when content overflows.

### Fixed (NQueen.GUI)
- **`MainWindow.xaml` header overflow at high N** â€” for long selected-solution strings
  (e.g. N > 25 in Single mode) the header `GroupBox` used to stretch and clip every panel.
  The header (`ActiveSolutionUserControl`) previously sat in row 0 spanning all five body
  columns (`Grid.ColumnSpan="5"`), so its content's desired width inflated the shared `Auto`
  board / solution-list columns. The layout is now an outer two-row grid: the header alone in
  row 0 at the fixed canvas width, and the five-column body nested in row 1 â€” so the header
  can no longer affect the body columns.
- **`ActiveSolutionUserControl.xaml` long-detail scrolling** â€” with the header width now
  fixed, a solution string wider than the header surfaces a horizontal scrollbar at the
  bottom of the card (the `ScrollViewer` is `HorizontalScrollBarVisibility="Auto"` over
  `NoWrap` text, switched to `VerticalAlignment="Stretch"` so the bar sits at the bottom
  edge) instead of widening the window.
- **`SimulationPanelUserControl.xaml` / Solver Settings clipping** â€” the Simulation card's
  `MinHeight="100"` forced it taller than its content (the progress bar is hidden when idle),
  which starved the Solver Settings card below it and clipped its bottom. Removing the
  `MinHeight` lets the Simulation card shrink to its content; the control column's
  space-between `*` rows redistribute the freed height so Solver Settings is no longer clipped.
- **Solver Settings clipping (true root cause) + reclaimed Simulation height** â€” two issues
  the `MinHeight` removal above did not fully resolve. (1) `ApplyDesignLayout` pinned
  `controlColumn.Height` to an **exact** `DesignBoardSize` (640), so when the four panels'
  natural height exceeded 640 â€” most notably when the over-max board-size error label
  appears â€” the bottom Solver Settings card was clipped, and because the `Viewbox` merely
  scales whatever it is given, maximizing/resizing could not recover the clipped content.
  The pin is now `controlColumn.MinHeight = DesignBoardSize`, so the column **grows** to fit
  its content (still bottom-aligning to the board when it fits, via the `*` gap rows) and the
  `Viewbox` scales the full, unclipped composition. (2) The Simulation card was still taller
  than its visible content because the progress bar/label bound to `Visibility.Hidden` when
  idle, which **reserves** layout space. All idle-state assignments of `ProgressVisibility` /
  `ProgressLabelVisibility` (their defaults in `MainViewModel.Properties.cs` plus the sites in
  `MainViewModel.Commands.cs`, `MainViewModel.cs`, and `MainViewModel.Events.cs`) were
  switched from `Hidden` to `Collapsed`, so the progress row consumes no height when idle and
  the freed space is given to Solver Settings (the active-run `Visible` state is unchanged).
- **`ListOfSolutionsUserControl.xaml` / `MainWindow.xaml`** â€” the solution-list frame no
  longer "jumps" from a collapsed height to its full height as the first ~5 results arrive.
  The grouping `Border` previously sized to its content (with the inner `ListBox` capped at
  `MaxHeight="130"`); it now stretches (`VerticalAlignment="Stretch"`) to fill the
  board-height area the control is already allocated, and the `ListBox` fills that fixed
  frame, so the height is stable from the first result. Spacing was moved inside the frame
  (Border `Padding` token = 4, outer `Margin="0"`). The list also hugs its content width
  (`HorizontalAlignment="Left"`, `MaxHeight` and `MinWidth` removed) and the left grid
  column is now `Width="Auto"`, so it no longer reserves surplus horizontal space. The
  `Border` and `ListBox` widths are
  now capped (`MaxWidth`) to a hidden sizer `TextBlock` measuring the widest item
  (`Solution No. 00`) in the selected-item weight (Bold), so the frame is exactly as wide as
  the solution name â€” font/DPI-robust, with no hard-coded pixel width.
- **`MainWindow.xaml` constant right-column gaps during simulation** â€” the four right-column
  cards previously used `*` (space-between) spacer rows that distributed surplus into even
  gaps when idle but collapsed to zero while simulating (the panels grew to fill the column),
  so the cards touched with no gap during a run. The three spacers are now fixed `8px` rows
  (matching the app's standard spacing unit), so each card keeps its natural `Auto` height
  plus a constant gap at all times; the column's `MinHeight` still lets it grow when content
  overflows.

### Removed (NQueen.GUI)
- **Dead code purge** â€” deleted five never-referenced types (`Utils/LayoutUtils.cs`, the
  custom `Converters/BooleanToVisibilityConverter.cs`, `EnumDescriptionConverter.cs`,
  `FirstValidationErrorConverter.cs`, `RatioConverter.cs`), each verified unused solution-wide
  including XAML `{StaticResource}` usage and the test projects. The three live converters
  (`DisplayModeToEnabledConverter`, `NullImageConverter`, `StringNotEmptyToVisibilityConverter`)
  are retained.
- **Legacy messaging folders** â€” removed the build-excluded `Messaging/` and `MessagePruning/`
  folders (6 stale `.cs` files) and the now-orphaned `<Compile Remove="â€¦/**/*.cs" />` item
  group from `NQueen.GUI.csproj`.
- **`App.xaml`** â€” dropped the dead `BooleanToVisibilityConverter` resource (its
  `StaticResource` key was never consumed; the entry resolved to the built-in WPF type) and
  the now-unused `xmlns:converters` namespace declaration.
- **`AppStyles.xaml`** â€” removed the unused `PanelStackGap` spacing token (defined but never
  referenced).

### Fixed (NQueen.Kernel â€” duplicate lookup-materialize samples for All & Unique, N >= 21)
- For N >= 21 in **All** or **Unique** mode with **Materialize** storage, the total count was
  correctly served from the `ExpectedSolutionCounts` lookup table, but the displayed sample
  solutions were wrong. `SampleMaterializeUsingLookup` unconditionally routed N >= 21 (always
  >= `ConstructiveSampleThresholdN` = 20) into `ConstructiveSampleSolutions`, which built a
  single base placement plus its rotations/reflections. In **All** mode those symmetry
  variants share one canonical key, so `GetCanonicalKey` collapsed them to **5 identical
  boards**; in **Unique** mode the variants were all orientations of the **same fundamental
  solution**. The dead `else` branch below the constructive guard (a capped
  `BitmaskSearchEngine.Run`) was unreachable because `LookupThresholdN` (21) >
  `ConstructiveSampleThresholdN` (20).
- `SampleMaterializeUsingLookup` now runs an **early-exit DFS** that collects up to the
  display cap of *genuinely distinct* solutions then stops â€” exactly the requested behaviour:
  search until the cap is reached, save those samples, stop, and report the total via the
  lookup table. It reuses the proven collectors already used on the N = 14..20 materialize
  paths: `CollectAllSampleSolutionsDFS` (All) and the canonical `CollectUniqueSamplesDFS`
  (Unique). The now-dead `ConstructiveSampleSolutions` and `GenerateSymmetryVariants` helpers
  were removed (`GenerateConstructiveSolution` is kept â€” Single mode still uses it).
- `CollectUniqueSamplesDFS` now stores raw rows in `_largeBoardRawSolutions` for N > 25
  (mirroring `CollectAllSampleSolutionsDFS`); previously it only stored a packed canonical key,
  which is 0 for N > 25 and is skipped by `BuildResults`, so Unique samples for N = 26..29
  would not surface.
- Tests: `BitmaskSolverMaterializeTests.Materialize_DistinctSamples_AreReturned` was widened to
  a `[Theory]` asserting distinct samples for **both** All and Unique at N = 21 (it previously
  exercised only Unique and documented the All-mode collapse as expected). All
  `BitmaskSolverMaterializeTests` (8) and the high-board / large-board count suites pass.
- Tests (correctness guard): added rigorous Unique-mode coverage. A new
  `UniqueMode_Materialize_SamplesAreCanonicalAndFundamentallyDistinct` `[Theory]` (N = 21..25,
  the whole GUI Unique range) asserts every sample is a canonical representative
  (`SymmetryHelper.IsIdentityCanonical`) **and** that no two samples share a canonical
  signature (`GetCanonicalForm`) â€” i.e. they are genuinely different fundamental solutions, not
  rotations/reflections of one another (the precise failure mode of the old sampler).
  `Materialize_DistinctSamples_AreReturned(Unique)` now also checks canonical-distinctness, and
  the All-mode test guards against the 5-identical-boards regression. Suite grew from 8 to 13
  cases, all green.

### Changed (NQueen.GUI)
- **`MainWindow.xaml` / `MainWindow.xaml.cs`** â€” the main window is now user-resizable.
  The root layout is wrapped in a `Viewbox` (`Stretch="Uniform"`) and the window switched
  from `ResizeMode="NoResize"` + `SizeToContent="WidthAndHeight"` to `ResizeMode="CanResize"`
  with a base size of `1200x780` and a `820x560` floor. The whole UI now scales uniformly
  (the chessboard stays square; panels keep their proportions) and the window letterboxes
  when its aspect ratio differs from the design ratio.
  The code-behind shrank from 227 to ~107 lines: the monitor-fit board arithmetic, the
  `OnDpiChanged`/`LocationChanged` re-layout plumbing, and the `user32` P/Invoke
  (`MonitorFromWindow`/`GetMonitorInfo`) were removed in favour of a single one-time
  `ApplyDesignLayout` at a fixed `DesignBoardSize` (the Viewbox handles on-screen and DPI
  scaling). This also removed a latent crash: with `Content` now the `Viewbox`, the former
  `(Grid)Content` cast would have thrown.
- **`app.manifest`** â€” added an application manifest declaring Per-Monitor V2 DPI awareness
  (`dpiAwareness` = `PerMonitorV2, PerMonitor`, with the legacy `dpiAware` = `true/pm`
  fallback) and wired it via `<ApplicationManifest>` in `NQueen.GUI.csproj`. The window now
  re-renders crisply when dragged between monitors with different scale factors (e.g. 100%
  laptop to 150% external) instead of relying on WPF's System-aware default, which
  bitmap-stretches on the secondary monitor. Complements the `Viewbox` layout scaling, which
  is independent of DPI awareness.
- **Spacing system** â€” introduced a single source of truth for layout spacing on a 4px grid
  (`AppStyles.xaml` `Thickness` tokens: `PanelContentMargin` 8, `FramePadding` 4,
  `ButtonMargin` 8, `PanelStackGap` 0,8,0,0, `FieldRowMargin` 0,4, `LabelCellMargin` 0,4,8,4,
  `InputCellMargin` 0,4,0,4). The Input, Output, Simulation, Active-solution, Solver-settings
  and solutions-list panels now reference these tokens instead of ad-hoc literals
  (previously a mix of 2/3/5/6/8/10). The `MainWindow` right-hand control column was
  simplified from a 7-row layout with hard-coded 2px spacer rows to a 4-row stack using a
  consistent `PanelStackGap`.
- **Right control column width** â€” narrowed the `MainWindow` control column from `400` to
  `300` and reduced the Viewbox design canvas from `1240` to `1140` to absorb the freed space
  (no empty right band; the Simulate-resize fix is preserved). The Input, Output and
  Solver-settings panels switched their input/value columns from `*` (stretch) to `Auto`, so
  controls now sit one standard `LabelCellMargin` gap after their labels instead of being
  pushed to the far panel edge. The `ProgressBarStyle` lost its hard-coded `Width="310"` and
  now stretches to the (narrower) panel. All four GroupBoxes remain equal width.

### Fixed (NQueen.GUI)
- **`MainWindow.xaml` / `ActiveSolutionUserControl.xaml`** â€” clicking **Simulate** no longer
  appears to resize the window. A `Viewbox` measures its child at infinite size, so the root
  `Grid`'s content-driven natural size determined the uniform scale: when Simulate populated
  the "Selected Solution" locations text, the canvas grew and the whole UI zoomed (which
  looks identical to a resize, though the OS window bounds never changed). The Viewbox child
  now has a fixed design `Width="1240"`, and the header details `TextBlock` uses
  `TextWrapping="NoWrap"` so long location strings scroll horizontally inside the existing
  `ScrollViewer` instead of changing the canvas size. The scale is now constant regardless of
  content.
- **`MainWindow.xaml` / `ChessboardUserControl.xaml`** â€” the three middle-row columns
  (solution list, chessboard, control panels) now align at the top, and the gaps on the left
  and right of the chessboard are equal. The chessboard `Border` carried a `Margin="2"` that
  pushed its top/sides 2px in relative to the neighbouring frames, and the right-hand control
  column carried an extra `Margin="8,0,0,0"` on top of the grid's 10px gap column (making the
  right gap ~8px wider than the left). Both stray offsets were removed; the grid's two 10px
  gap columns are now the sole source of horizontal spacing.

### Removed (NQueen.GUI)
- **`AppStyles.xaml`** â€” deleted the unused `GroupBoxStyle` (every `GroupBox` set its
  properties inline, so the style â€” including a stale `Margin="5,0,0,0"` â€” never applied).

### Performance (NQueen.Kernel)
- **`BitmaskSolver.CountUnique.cs`** â€” tightened the prefix-prune gate in the
  `CountCanonicalDFS` hot loop so `SearchHelpers.ShouldPrunePrefixFull` is only invoked when
  reflection pruning is enabled. The loop-invariant `reflectionEnabled` flag is now tested
  first (`reflectionEnabled && col >= pruneDepthGate && â€¦`), short-circuiting the call
  entirely on the reflection-off path and making the gate self-documenting. Behaviour is
  unchanged when reflection pruning is on (the production/benchmark configuration), so the
  unique count-only path is provably identical â€” verified by the existing exact-count tests
  (e.g. N=16 = 1 846 955). Measured on an isolated N=16/N=17 CPU benchmark the change is
  within run-to-run noise (no regression; the hot path remains ~97 % self-CPU in
  `CountCanonicalDFS`), so this is adopted as a correctness-neutral, low-risk cleanup rather
  than a speedup.

### Added (NQueen.Benchmarking)
- **`UniqueFastHalfBoardEvenOddBenchmark`** â€” isolated CPU benchmark pinned to N=16 (even)
  and N=17 (odd) that drives the Unique count-only `CountUniqueFastHalfBoard` â†’
  `CountCanonicalDFS` hot path directly. Added because the existing
  `UniqueFastHalfBoardBenchmark` `[Params(15, 16, 17)]` case aborts on N=15 (which routes
  through the separate `BitmaskParallelEngine.RunUnique` path, not the half-board DFS),
  producing `NA` and no usable baseline. This harness is the reusable measurement artifact
  for future kernel hot-loop work on this path.

### Fixed (NQueen.ViewModelTests)
- **`ProgressRelayTests.Heartbeat_ShouldSyntheticAdvance_WhenNoRealProgress`** â€” replaced a
  fixed `await Task.Delay(150)` with `TestHelpers.WaitForConditionAsync(() => vm.IsSimulating, â€¦)`.
  The hard-coded delay raced with the async `SimulateCommand` start on slow CI runners,
  intermittently asserting `IsSimulating == true` before the simulation had begun
  (observed failing the PR gate while passing locally). Polling the actual condition makes
  the test deterministic.

### Added (Tooling)
- **`Fast.runsettings`** â€” opt-in test run settings that exclude the
  `[Trait("Category", "Slow")]` enumeration tests (N=13â€“15 full counts), letting the
  fast suite (~390 tests) run in a few seconds locally. Select it via *Test â†’ Configure
  Run Settings* in Visual Studio or `dotnet test --settings Fast.runsettings`. Does not
  affect CI or unfiltered runs. README updated with usage.

### Fixed (CI)
- **`.github/workflows/ci.yml`** â€” split CI into two jobs so pull requests are no longer
  blocked by slow coverage instrumentation. Coverlet's line instrumentation over the
  recursive solver hot paths inflated an ~8s test suite to ~45 min on the 2-core runner,
  so PR checks were timing out in practice. Now a fast **`build-test`** gate builds and
  runs the non-Slow tests **without coverage** (PRs go green in a couple of minutes, with a
  `timeout-minutes: 15` safety net), while a separate, non-blocking **`coverage`** job
  (runs only on push to `main` or manual `workflow_dispatch`, `continue-on-error: true`)
  produces the Cobertura + HTML report and uploads the artifact.
- Earlier fix retained: the coverage step uses the `coverlet.collector` driver
  (`--collect:"XPlat Code Coverage"` + cobertura via `DataCollectionRunSettings`) instead
  of the unsupported coverlet.msbuild `/p:` flags, so `coverage.cobertura.xml` is actually
  produced and ReportGenerator finds it.

### Fixed (NQueen.GUI)
- **`MainWindow.xaml`** â€” changed `SizeToContent` from `Width` to `WidthAndHeight` and
  the main content `RowDefinition` from `Height="*"` to `Height="Auto"` so WPF measures
  the full content height at startup; bottom panels (Simulation, Solver Settings) are no
  longer clipped regardless of board size or display mode. Removed the interim `MinHeight`
  workaround.
- **`ListOfSolutionsUserControl.xaml`** â€” added `MaxHeight="130"` to the `ListBox` to
  cap the solution list at ~5 visible items (scrollbar appears when needed); corrected
  `Border` and inner `Grid` from `VerticalAlignment="Stretch"` to `VerticalAlignment="Top"`
  so the list stays top-aligned after the layout change.

### Refactored (NQueen.Kernel)
- **`BitmaskSolver.cs`** â€” split two cohesive method groups out into new partial-class files,
  reducing the file from 710 lines to 268 lines:
  - **`BitmaskSolver.CountUnique.cs`** â€” `CountUniqueAdaptive` and `CountUniqueFastHalfBoard`;
    the two unique count-only algorithms now live together in one focused file.
  - **`BitmaskSolver.Materialize.cs`** â€” `SampleMaterializeUsingLookup`,
    `ConstructiveSampleSolutions`, `GenerateConstructiveSolution`, `GenerateSymmetryVariants`;
    all sample-materialisation helpers grouped in one place.
  - `BitmaskSolver.cs` retains constructors, public API, `Solve`, `HandleModeCommon`,
    private fields, `ResetForSolve`, `BuildResults`, `ValidateRows`, `Dispose`, `EnsureMinThreads`.
  No behaviour changes; 430/430 tests pass.

### Added (NQueen.ViewModelTests)
- **`MainViewModelPositiveTests.cs`** â€” added `SaveSimulationResultsCommand_ShouldWriteContentViaService`:
  verifies that executing `SaveCommand` with a ready view-model invokes `ISaveFileDialogService`,
  writes non-empty content, and includes the board size and solution mode in the saved text.
  Uses the existing `MockSaveFileDialogService`; closes the long-standing TODO comment.

### Added (NQueen.UnitTests)
- **`BitmaskSolverCountUniqueTests.cs`** â€” 14 fast tests targeting the previously
  thinly-covered `BitmaskSolver.CountUnique.cs` (15 % line / 3 % branch baseline).
  Drives `CountUniqueAdaptive` through the public `ISolverBackEnd.GetSimResultsAsync`
  API with `SolutionMode.Unique` + count-only storage, covering the
  `BitmaskParallelEngine.RunUnique` branch (N = 1..9), the `CountUniqueFastHalfBoard`
  branch (N = 16, pruning-flag preservation), the save/restore semantics for
  `EnablePrefixMinimalityPruning` and `EnablePartialReflectionPruning`, and the
  `UniqueStorageMode = CountOnly` path. Full class runs in ~1.1 s.
- **`BitmaskSolverSingleModeTests.cs`** â€” 17 fast tests targeting
  `BitmaskSolver.Single.cs` (41 % line / 25 % branch baseline). Covers each routing
  branch in `SolveSingleMode`: curated fast path (N = 1, 4, 5, 8, 11, 13),
  empty-curated fall-through to fallback enumeration (N = 2, 3 â€” no solution),
  fallback enumeration for small N below `LargeBoardIntermediateStartSize`
  (N = 14), constructive path for N â‰¥ `LargeBoardIntermediateStartSize`
  (N = 15, 16, 17), engine-backed visualize branch with events, in-flight
  cancellation via the `IsSolverCanceled` flag, packed-storage materialisation
  (N â‰¤ 25), solver-state reset across consecutive runs, and the `enableCap=false`
  constructor overload. Full class runs in ~0.6 s.
- **`BitmaskSolverAllModeTests.cs`** â€” 17 fast tests (12 declarations + 5 Theory
  expansions) targeting `BitmaskSolver.All.cs`. Drives `RunAllUnified`,
  `EnumerateAllAdaptive`, `CollectAllSamplesAndCountParallel`, and
  `CollectAllSampleSolutionsDFS` through the public `ISolverBackEnd.GetSimResultsAsync`
  API, covering each routing branch: count-only small-N path through
  `BitboardNQueenSolver.CountSolutions` (N = 1, 4, 5, 6, 7, 8, 9; plus zero-solution
  N = 2, 3), small-N materialize path through `RunAllUnified` (N = 8),
  two-phase materialize path through `CollectAllSamplesAndCountParallel` at
  `N = ParallelAllMaterializeAutoEnableThresholdN` (= 14), count-only at N = 14,
  `CollectAllSampleSolutionsDFS` cap-stop semantics, event emission with post-cap
  suppression, in-flight cancellation via the `IsSolverCanceled` flag,
  `AllStorageMode = CountOnly` equivalence with `UseCountOnlyAllMode`,
  solver-state reset across consecutive runs, and the `enableCap=false`
  constructor overload. Full class runs in ~0.75 s.
- **`BitmaskSolverUniqueTests.cs`** â€” 15 fast tests (11 declarations + 4 Theory
  expansions) targeting the materialize path of `BitmaskSolver.Unique.cs`. Drives
  `ExecuteUniqueModeUnified` and `EnumerateUniqueVisualizeAdaptive` through the
  public `ISolverBackEnd.GetSimResultsAsync` API, covering each routing branch:
  small-N branch (N = 1, 4, 5, 6, 7, 8, 9 â€” `BitmaskSearchEngine.Run` with
  `RestrictFirstCol: true` and `IsIdentityCanonical` filter), zero-solution
  N = 2, 3, mid-N branch at `N = LargeBoardSymmetryPruningThreshold` (= 15) routing
  through `Engines.SymmetryPrunedUniqueCounter.Count`, large-N two-phase branch at
  `N = UniqueCountOnlyParallelThresholdN` (= 16) using `CollectUniqueSamplesDFS`
  + `CountUniqueFastHalfBoard` (asserting the exact OEIS A002562 count of
  1 846 955), `CollectUniqueSamplesDFS` cap-stop semantics,
  visualize-path event emission, in-flight cancellation, solver-state reset
  across consecutive runs, and the `enableCap=false` constructor overload. Full
  class runs in ~1.6 s. Count-only Unique routing remains covered by
  `BitmaskSolverCountUniqueTests`.
- **`SearchHelpersTests.cs`** â€” 5 new tests for the stateless reflection-only
  `SearchHelpers.ShouldPrunePrefixFull` helper: reflection-disabled no-op,
  prune-when-reflection-smaller, no-prune-when-identity-wins, negative-row guard,
  and an explicit regression guard asserting the helper does **not** apply the
  unsound rotate-180 minimality prune that caused the N >= 16 under-count.
- **`BitmaskSolverMaterializeTests.cs`** â€” 7 fast tests (10 with Theory expansions)
  targeting `BitmaskSolver.Materialize.cs`, the last `BitmaskSolver.*.cs` partial
  without a dedicated class. Drives `SampleMaterializeUsingLookup`,
  `ConstructiveSampleSolutions`, `GenerateConstructiveSolution`, and
  `GenerateSymmetryVariants` through the public `ISolverBackEnd.GetSimResultsAsync`
  API at `N >= LookupThresholdN` (21), where the count is served from the lookup
  table and samples are built constructively (no DFS). Covers both constructive
  special-case branches â€” N = 21 (`n % 6 == 3`) and N = 26 (`n % 6 == 2`) â€” in All
  and Unique modes, asserting the curated count and that every materialised sample
  is a conflict-free placement; the display cap (default and explicit) is honoured;
  Unique-mode samples are distinct (raw `int[]` storage exercises
  `GenerateSymmetryVariants`); and solver state resets across consecutive runs.

### Fixed (NQueen.Kernel â€” invalid constructive placement for n % 6 âˆˆ {2, 3})
- **`BitmaskSolver.Materialize.cs`** â€” rewrote `GenerateConstructiveSolution` to the
  canonical closed-form explicit construction keyed on `n mod 6`. The previous
  `n % 6 == 2` and `n % 6 == 3` special-case branches both emitted placements with a
  diagonal conflict (e.g. N = 15 and N = 20 placed two queens on a shared
  anti-diagonal). Because `ValidateRows` only checks row-array length â€” not diagonal
  legality â€” the invalid boards were surfaced silently through the constructive
  Single-mode path (N = 15, 21, 27) and the lookup-materialize sample path
  (N = 21, 26, 27). The corrected algorithm lists the even rows then the odd rows,
  moving `2` to the end of the evens and `1, 3` to the end of the odds for
  `n % 6 == 3`, and swapping `1`/`3` then moving `5` to the end of the odds for
  `n % 6 == 2`; output for every other remainder is unchanged ("evens then odds").
  Verified conflict-free for N = 8, 9, 14, 15, 20 and through the public API by the
  now-strict `SingleMode_ConstructivePath_ReturnsValidSolutionWithoutEnumeration`
  (N = 15, 16, 17) and the new `BitmaskSolverMaterializeTests` (N = 21, 26).

### Fixed (NQueen.Kernel â€” Unique mode count under-report at N >= 16)
- **`BitmaskSolver.CountUnique.cs` / `Engines/SearchHelpers.cs`** â€” corrected a
  silent under-count in `CountUniqueFastHalfBoard` that returned 692 857 instead
  of the OEIS A002562 value of 1 846 955 for N = 16 (and was wrong for N = 17..20).
  Root cause: the shared forward-prefix prune applied a rotate-180 "minimality"
  test that compares `rows[i]` against `N-1-rows[depth-i]` â€” i.e. against columns
  not yet fixed at the current depth â€” which is unsound as a forward-prefix prune
  and discarded branches that still extend to valid canonical solutions. The
  defect was previously invisible because the only other consumer
  (`SymmetryPrunedUniqueCounter`) runs with an effectively disabled prune gate at
  its sole reachable size (N = 15), and no N >= 16 test asserted the exact count.
  Fix: `SearchHelpers.ShouldPrunePrefixFull` is now reflection-only (horizontal
  reflection is the only sound forward-prefix prune; full canonicality across all
  eight symmetries is still enforced exactly by `IsIdentityCanonical` at the leaf).
  Both consumers were updated and the dead minimality parameter removed. Verified
  by the now-exact `UniqueMode_Materialize_N16_RoutesThroughTwoPhasePath`
  assertion and new `SearchHelpersTests` coverage.

### Performance (NQueen.Kernel â€” Unique count-only depth-2 parallelisation)
- **`BitmaskSolver.CountUnique.cs`** â€” replaced the coarse root-row partitioning in
  `CountUniqueFastHalfBoard` (which produced only ~(N+1)/2 uneven `Partitioner` ranges,
  â‰ˆ 8â€“10 work items, leaving cores idle on tail imbalance) with **depth-2 work items**:
  one item per valid (column-0, column-1) queen pair, with column 0 restricted to the
  top half. For N = 20 this yields ~180 fine-grained items instead of ~10, giving far
  better core saturation and load-balancing. The former closure DFS is extracted to a
  reusable `CountCanonicalDFS` method driven by `Parallel.ForEach` with
  `localInit`/`localFinally` per-thread `rows`/`scratch` buffers (rented from
  `ArrayPool<int>`). The visited leaf set and the `IsIdentityCanonical` leaf filter are
  unchanged, so the canonical count is provably identical â€” verified by the exact-count
  tests at N = 16/17/18 (1 846 955 / 11 977 939 / 83 263 591). Measured wall-clock on a
  multi-core dev box: N = 16 446 â†’ 271 ms (1.65Ã—), N = 17 3058 â†’ 2152 ms (1.42Ã—),
  N = 18 20 983 â†’ 13 725 ms (1.53Ã—). Addresses the "CPU utilisation drop at N = 19
  Unique CountOnly" tail-imbalance investigation in `docs/ROADMAP.md`.

### Docs
- **`README.md`** â€” replaced the single-line placeholder with a full README covering:
  features, algorithm overview, project structure, prerequisites, build & run instructions
  (Console interactive + non-interactive flag reference, WPF GUI), solver options table,
  known solution counts (OEIS A000170 / A002562), benchmark results, contributing guide,
  and licence.
- **`docs/ROADMAP.md`** â€” new persistent roadmap document. Records current project
  state (release, branch, test count, coverage snapshot), the active kernel
  test-coverage track (per `BitmaskSolver.*.cs` partial), and the consolidated
  backlog (kernel performance items from `Code Analysis - 02-02.2026.txt` and
  `Potential All Mode Improvements.txt`, four known GUI issues, and the N = 15
  `n % 6 == 3` constructive-placement defect surfaced by
  `BitmaskSolverSingleModeTests`). Includes a workflow rule that ties roadmap
  updates to `CHANGELOG.md` entries so the two documents stay in sync.
- **`.github/copilot-instructions.md`** â€” added a `### Roadmap` section pointing
  every new Copilot session at `docs/ROADMAP.md` so the roadmap is auto-loaded as
  context. Also updated the partial-file list under `### Solver Conventions` to
  include the two newly extracted partials (`BitmaskSolver.CountUnique.cs`,
  `BitmaskSolver.Materialize.cs`).

### Fixed (NQueen.Kernel â€” Unique Visualize path)
- **`BitmaskSolver.Unique.cs`** â€” `EnumerateUniqueVisualizeAdaptive` was visiting ~2Ã—
  more nodes than necessary: a single full-board pass was used for both GUI animation
  and solution counting. Replaced with a two-phase approach matching the established
  `CollectAllSamplesAndCountParallel` pattern in All mode:
  - **Phase 1** â€” full-board animation DFS (`RestrictFirstCol: false`) so the GUI
    shows queens placed on any row in column 0; stops as soon as `cap` canonical
    samples are stored. Uses `IsIdentityCanonical` filter instead of the previous
    `HashSet<UInt128>` dedup, eliminating per-solution hash allocations.
  - **Phase 2** â€” `CountUniqueAdaptive` for the exact solution count via the
    half-board algorithm (~2Ã— fewer nodes than the old full-board pass).
  Solution counts are unchanged; verified across N = 8â€“16.

### Performance (NQueen.Kernel)
- **`BitmaskSearchEngine.cs`** â€” replaced 18-line De Bruijn 64-bit lookup table with
  `BitOperations.TrailingZeroCount` JIT intrinsic (`TZCNT` on x64), eliminating a
  multiply + shift + array-index on every queen-placement candidate in the hot DFS loop.
  Also removes the 64-byte static `_deBruijnIndex64` array from the type's static state.
- **`BitmaskSearchEngine.cs`** â€” converted `SearchState` from `sealed class` to `struct`.
  All call sites already passed it via `ref`; the change eliminates one heap allocation
  per `Run()` call and improves cache locality of the DFS state machine fields.
- **`BitmaskSolver.cs`** â€” introduced `EnsureMinThreads()` with an `Interlocked`
  one-shot guard. `ThreadPool.SetMinThreads` was previously called on every large-board
  parallel solve (a permanent process-wide write); it now executes at most once per
  process lifetime.

### Fixed (NQueen.Kernel)
- **`BitmaskSolver.cs`** â€” removed redundant outer `lock (_sync)` in `GetSimResultsAsync`;
  `Solve()` already acquires the same lock, making the outer acquire a no-op reentrant
  acquisition.
- **`BitmaskSolver.cs`** â€” replaced `_scratchBuffer ?? new int[rows.Length * 8]` in
  `ConstructiveSampleSolutions` with `_scratchBuffer!`; the buffer is guaranteed non-null
  after `ResetForSolve()`, so the fallback allocation was unnecessary.

### Refactored (NQueen.Kernel)
- **`Usings.cs`** â€” removed `global using System;`, `global using System.Collections.Generic;`,
  and `global using System.Threading.Tasks;`; all three are already injected by
  `<ImplicitUsings>enable</ImplicitUsings>`.

---

### Added (NQueen.Benchmarking)
- **`ConsolePruningImpactBenchmarks.cs`** â€” two new benchmark classes
  (`ConsolePruningImpactAllBenchmark`, `ConsolePruningImpactUniqueBenchmark`) that measure
  the performance difference between the old Console solver configuration (no pruning,
  events on) and the new one (pruning on, events off, adaptive depth) across N = 12, 14, 16.
  Measured results on Intel i7-14700K / .NET 10.0.8 (5 iterations, 2 warmup):
  - Unique N=12: **âˆ’12%** (836 Âµs vs 955 Âµs)
  - Unique N=14: **âˆ’7%** (12.9 ms vs 13.8 ms)
  - Unique N=16: flat (220 ms vs 226 ms, +2.4% within error â€” both configs take the
    same `CountUniqueFastHalfBoard` path; `CountUniqueAdaptive` forces pruning flags on
    regardless of input settings, so `UseAdaptiveDepth` and external flag values are
    irrelevant here; observed spread is thermal/TurboBoost variance)
  - All N=12: flat (355 Âµs vs 360 Âµs)
  - All N=14: flat (4.66 ms vs 4.72 ms)
  - All N=16: flat (197 ms vs 188 ms, within noise)
- **`Program.cs`** â€” default run updated to `ConsolePruningImpactAllBenchmark` +
  `ConsolePruningImpactUniqueBenchmark`.

### Fixed (NQueen.Console)
- **`DispatchCommands.cs`** â€” interactive solver branches now set `EnableEvents = false`
  (eliminates wasted event firing with no subscribers), `IsSolverCanceled = false` (prevents
  stale cancellation state on repeated runs), `EnablePrefixMinimalityPruning = true`,
  `EnablePartialReflectionPruning = true`, and `UseAdaptiveDepth = boardSize >= 14` â€”
  matching the GUI's kernel configuration for equivalent performance.
  Also switched bare `var solver` to `using var solver` to fix a resource leak.
- **`DispatchCommands.cs`** â€” All-mode interactive path now sets
  `EnableHalfBoardRestriction = boardSize >= 15`, consistent with the non-interactive path
  and the GUI.
- **`Program.cs`** â€” non-interactive solver block extended with `IsSolverCanceled = false`,
  `EnablePrefixMinimalityPruning = true`, `EnablePartialReflectionPruning = true`, and
  `UseAdaptiveDepth = size >= 14` to match the GUI's optimisation settings.

### Refactored (NQueen.Benchmarking)
- **File consolidation** â€” reduced 14 benchmark source files to 7 thematic files for
  improved readability and SRP compliance:
  - `SymmetryBenchmarks.cs` â€” merges `SymmetryHelperCanonicalFormBenchmark`,
    `SymmetryHelperCanonicalKeyBenchmark`, `SymmetryPackedBenchmarks`,
    `SymmetryPrunedUniqueCounterBenchmark` (4 old files â†’ 1).
  - `UniqueModeBenchmarks.cs` â€” merges `UniqueSolutionCounterPackedBenchmark`,
    `CountUniqueFastHalfBoardBenchmark`, `CountUniqueHalfBoardBenchmarks`,
    `UniqueCountOnlyHighNBenchmark` (4 old files â†’ 1).
  - `AllModeBenchmarks.cs` â€” merges `AllCountOnlyN18Benchmark`,
    `CombinedSolverBenchmarks` (All-mode half), `MediumPrefixPruningParallelBenchmark`
    (3 old files â†’ 1); `AllPrefixPruningBenchmark` replaces
    `MediumPrefixPruningParallelBenchmark` with cleaner parameterised design.
  - `UniqueModeVariantsBenchmark.cs` â€” carries the Unique-mode half of
    `CombinedSolverBenchmarks` as a standalone file.
- **11 style/correctness issues resolved** across all benchmark files:
  - Fixed 3 misaligned closing braces (`SymmetryPackedBenchmarks.cs`,
    `CountUniqueHalfBoardBenchmarks.cs`, `UniqueCountOnlyHighNBenchmark.cs`).
  - Fixed `BitmaskSolver` resource leak in `SymmetryAddIfUniquePackedBenchmark`
    (`GlobalSetup` now uses `using var solver`).
  - Extracted `NoopFormatter` and replaced 12 `new SolutionFormatter()` instances in
    count-only benchmarks.
  - Removed all `SetSimulationToken` calls (redundant when `EnableEvents = false`).
  - Converted constructor-style solver init to object-initialiser style throughout.
  - Replaced `new int[â€¦]` scratch allocations with `GetScratchBufferSize()`.
  - Changed `private int[] field = null!;` declarations to auto-properties.
  - Renamed `N` â†’ `BoardSize` in `NQueenBench` for naming consistency.
  - Removed redundant `global using System` and `global using System.Linq` from
    `Usings.cs` (covered by `<ImplicitUsings>enable</ImplicitUsings>`).
- **`Program.cs`** â€” updated default `BenchmarkRunner.Run<>` reference from removed
  `UniqueCountOnlyHighNBenchmark` to consolidated `UniqueHighNBenchmark`.

---

## [1.0.0] â€” 2026-05-29  _(branch `refactor/consolidate` merged to `main`)_

### Fixed (NQueen.Console)
- **`Program.cs`** â€” `--halfboard` CLI flag no longer silently does nothing when `--mode`
  is not `all`. A yellow warning is now printed and the flag is cleared before the solver
  runs, making the ignored intent explicit to the user.

### Added (NQueen.Kernel â€” XML documentation)
- **`BitmaskSolver.cs`** â€” added `<summary>` XML doc comments to all 11 previously
  undocumented public configuration properties:
  `EnableEvents`, `AllStorageMode`, `UniqueStorageMode`, `UseCountOnlyUniqueMode`,
  `UseCountOnlyAllMode`, `UseParallel`, `ParallelRootSplitDepth`, `UseAdaptiveDepth`,
  `EnablePrefixMinimalityPruning`, `EnablePartialReflectionPruning`,
  `EnableHalfBoardRestriction`.
  Each comment describes the property's effect, default value, and any interactions with
  related properties or mode constraints.

### Fixed (CI)
- **`.github/workflows/ci.yml`** â€” rewrote the existing workflow to fix several bugs and
  improve reliability:
  - Added missing `: ` separators in `env:` values (`DOTNET_CLI_TELEMETRY_OPTOUT` and
    `DOTNET_SKIP_FIRST_TIME_EXPERIENCE` were silently ignored before).
  - Removed `dotnet-quality: 'preview'` â€” .NET 10 is GA; the flag caused unnecessary
    pre-release SDK resolution.
  - Added explicit `dotnet build --configuration Release` step before test so
    `--no-build` in the test step is valid and faster.
  - Added `--no-build` and `--configuration Release` to `dotnet test`.
  - Excluded `NQueen.Benchmarking` from coverage collection (it is an exe, not a test
    assembly, and caused the test runner to fail trying to discover tests in it).
  - Extended `push` branch triggers to also cover `refactor/**`, `feature/**`, `fix/**`
    so CI runs on all active development branches, not just `main`.
  - Added `pull_request: branches: [main]` filter so PRs into other branches do not
    trigger unnecessary runs.
  - Added `retention-days: 14` to the coverage artifact upload.
  - Renamed workflow from `ci` to `CI` for display clarity.

### Fixed (project configuration)
- **`NQueen.ConsoleApp.csproj`** â€” changed `TargetFramework` from `net10.0-windows` to
  `net10.0`; the Console project has no Windows-specific dependencies (no WPF, no WinForms,
  no P/Invoke), so the `-windows` suffix was unnecessary and restricted portability.

### Removed (NQueen.Benchmarking dead template artefacts)
- **`Properties\Resources.resx`** and **`Properties\Resources.Designer.cs`** â€” deleted;
  these were left over from the project template and are never referenced by any benchmark.
- **`NQueen.Benchmarking.csproj`** â€” removed the dead `<EmbeddedResource>` entry that
  pointed to the now-deleted `Resources.resx`.

### Removed (NQueen.Benchmarking dead code)
- **`Usings.cs`** â€” removed dead `global using NQueen.Kernel;`; the root namespace has no
  public types after `BitboardNQueenSolver` moved to `NQueen.Kernel.Solvers`.
- **`AllCountOnlyN18Benchmark.cs`**, **`CountUniqueFastHalfBoardBenchmark.cs`**,
  **`CountUniqueHalfBoardBenchmarks.cs`** â€” removed three identical copy-pasted private
  `NoopFormatter` nested classes, replaced by a single shared top-level class.

### Added (NQueen.Benchmarking)
- **`NoopFormatter.cs`** â€” new shared `internal sealed class NoopFormatter` consolidating
  the three previously duplicated nested formatters.
- **`NQueenBench.cs`** â€” extracted `NQueenBench` benchmark class out of `Program.cs` into
  its own file; each benchmark class now lives in its own file.

### Fixed (NQueen.Benchmarking)
- **`Program.cs`** â€” removed `NQueenBench` class (moved to `NQueenBench.cs`); fixed
  corrupted `â€¦` ellipsis character in the startup console message.
- **`UniqueSolutionCounterPackedBenchmark.cs`** â€” added `using var` to `BitmaskSolver`
  for consistent deterministic disposal, matching every other benchmark.
- **`SymmetryHelperCanonicalKeyBenchmark.cs`** â€” changed `int[]?` fields to `int[] = null!`
  and removed the unreachable null-guard inside `[Benchmark]` (`[GlobalSetup]` always runs
  before `[Benchmark]` in BenchmarkDotNet).
- **`CombinedSolverBenchmarks.cs`** â€” reduced `AllModeVariantsBenchmark` parameter space
  from 144 combinations (3Ã—3Ã—2Ã—2Ã—4) to 32 (2Ã—2Ã—2Ã—4) by collapsing the two independent
  pruning booleans into a single `EnablePruning` flag and trimming the size/depth ranges to
  the two most representative values each.

### Removed (NQueen.Console dead code)
- **`CommandConstants.cs`** â€” entire file deleted; every constant was only referenced from
  `CommandProcessor` or `HelpCommands`, both of which are also removed.
- **`ConsoleUtils.cs`** â€” entire file deleted; `WriteLineColored` was only called from
  the dead `HelpCommands` class.
- **`HelpCommands.cs`** â€” entire file deleted; all members (`ShowHelp`, `ShowExitError`,
  `DumpAllHelp`, `DumpHelpText`, `Valid_Commands`, `Command_Example`, `NQueen_Help_Board_Size`,
  `NQueen_Solution_Mode`, `NQUEEN_BOARDSIZE`, `Bitmask_Help`, `Banner`) had zero live call sites.
- **`ICommandProcessor.cs`** â€” interface deleted; never resolved from DI at runtime.
- **`CommandProcessor.cs`** â€” class deleted; all three methods were deprecation-message stubs
  with no live callers.
- **`DispatchUtils.cs`** â€” entire file deleted; `ParseInput`, `CreateChessBoard`, and
  `LaunchConsoleMonitor` all had zero call sites.
- **`DispatchCommands`** â€” removed dead `RegexSpaces()`, `genRegEx()`, and `_whiteSpacesRegex`;
  `partial` modifier removed now that no source-generated partial members remain.
- **`App.cs`** â€” removed dead `DispatchCommands dispatchCommands` constructor parameter and the
  `_dispatchCommands` field; `RunInteractiveMenu` is `static` so the instance was never used.
- **`Program.cs`** â€” removed stale dotnet-counters installation comment and dead DI
  registrations for `DispatchCommands` (transient) and `ICommandProcessor`/`CommandProcessor`.
- **`Using.cs`** â€” removed three dead global usings: `NQueen.ConsoleApp.Interfaces`,
  `System.Diagnostics`, `System.Text.RegularExpressions`.

### Renamed
- **`DispachCommands.cs` â†’ `DispatchCommands.cs`** â€” corrected long-standing filename typo
  (missing `t`). Class name was already correct; only the filename was misspelled.

### Fixed (accessibility)
- **`ChessboardUserControl.xaml`** â€” added `AutomationProperties.Name="Chessboard"` to the
  outer `Border` to satisfy the *NameNotNull* rule (Accessibility Checker error at line 16).
- **`ChessboardUserControl.xaml`** â€” bound `Width` and `Height` from `SquareViewModel` and
  added `AutomationProperties.Name="{Binding}"` to each DataTemplate `Border`, giving every
  chess square a concrete bounding rectangle and resolving the *BoundingRectangleNotNull* rule
  (Accessibility Checker error at line 36).
- **`ChessboardUserControl.xaml.cs`** â€” removed the now-resolved TODO comment block that
  tracked both accessibility errors.

### Removed (dead code)
- **`SimulationSettings`** â€” deleted 7 unused members:
  `ParallelAllAutoEnableThresholdN`, `LargeBoardProgressThrottleThreshold`,
  `DynamicRootSplitLimitN`, `AdaptiveRootMultiplier`, `RootBranchThreshold`,
  `WeightLookaheadDepth`, `CalculateSplitDepth`.
- **`BoardSettings`** â€” deleted 6 unused constants:
  `RelativeFactor`, `ExtraSmallSizeForUniqueMode`, `SmallSizeForUniqueMode`,
  `MediumSizeForUniqueMode`, `RelativeLargeSizeForUniqueMode`, `DefaultQueenImagePath`.
- **`MainViewModel.Properties.cs`** â€” removed unreachable private method `UpdateProgress(double, string)`.
- **`MainViewModel.Properties.cs`** â€” removed no-op `OnIsSingleRunningChanged` partial callback
  (the CommunityToolkit source generator already fires `PropertyChanged` automatically).
- **`LazyPositionList.cs`** â€” removed stale TODO comment; the class is already in use.
- **`HelpCommands.cs`** â€” removed dead `ProcessHelpCommand` method (zero call sites) and its
  two associated TODO comments; also removed orphaned `case` blocks left by the method removal.
- **`DispatchUtils.cs`** â€” removed two stale TODO comments (`"Change the order of indices"` and
  `"Find a better data structu"`) â€” the board rendering and variable naming are both correct.
- **`InputViewModel.cs`** â€” removed stale bug TODO; the described chessboard-reset issue is
  already resolved by `UpdateUiState()` calling `ChessboardVm?.CreateSquares(boardSize)` before
  every simulation.
- **`UiMessages.cs`** â€” removed stale TODO to move constants; the referenced constants are
  already present in `CommandConst`.

### Clarified
- **`ISolverBackEnd`** â€” replaced stale "moved from ISolver" inline comment with a clear
  description of `UseCountOnlyAllMode`/`UseCountOnlyUniqueMode` and their relationship to
  the solver's `ResultStorageMode` properties.

### Refactored
- **`BitboardNQueenSolver` relocated** â€” moved from `NQueen.Kernel/BitboardNQueenSolver.cs`
  (namespace `NQueen.Kernel`) to `NQueen.Kernel/Solvers/BitboardNQueenSolver.cs`
  (namespace `NQueen.Kernel.Solvers`), co-locating it with `BitmaskSolver` and all other
  solver infrastructure. No call-site changes required; the existing
  `global using NQueen.Kernel.Solvers;` in `NQueen.Kernel/Usings.cs` already covers all callers.
- **`ISolverFrontEnd` TODO removed** â€” deleted the stale five-line TODO comment block from
  `NQueen.Domain/Interfaces/ISolverFrontEnd.cs`. The described work (migrate event-arg types
  to `Memory<int>` and add a `Guid`-bearing progress event) had already been fully implemented
  in `QueenPlacedEventArgs`, `SolutionFoundEventArgs`, and `ProgressUpdateEventArgs`.

### Verified
- Build: âœ… 0 errors, 0 warnings
- Tests: âœ… 304/304 passing
