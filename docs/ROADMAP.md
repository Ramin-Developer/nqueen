# NQueen — Roadmap

A single canonical document for *where the project is* and *what's next*.
Update this file whenever a tracked item completes or a new one is added,
in the same change that touches `CHANGELOG.md`.

> **Convention.** `CHANGELOG.md` records what shipped. This file records what is
> in flight, planned, or being weighed up. When an item ships it is moved out of
> here into the appropriate `[Unreleased]` block in `CHANGELOG.md`.

---

## Next session — start here

> **Current handoff (2026-10-03).** The solver-mode parity track is **complete** (through PR #58):
> Console and GUI route every mode through `BitmaskSolverRunConfigurator` → `BitmaskSolver`;
> Unique and All counts use the shared symmetry-class (Takaken) counter (N=17/18 ≈ `426 / 3,050 ms`,
> 2.3–3.1x faster than before); All/Unique Materialize use a two-phase early-exit sample + fast
> counter for every N; Single (Hide) returns a validated board for N=1..37 in ≤5 ms; Visualize is
> intentionally delay-bound (N≤10). Remaining kernel ideas (iterative DFS, SIMD) are expected to
> give <10%.
>
> **Keep in mind.** N=20 Unique CountOnly stays a real simulation path; verify displayed counts
> against the canonical value (`4,878,666,808`) before using a run as perf evidence.
>
> **GPU status.** The opt-in CUDA backend supports All or Unique / Hide / CountOnly for N=4–21; CPU remains the default. The GUI distinguishes result storage from compute device and displays the GPU requirements. The user reported GPU All GUI times of 1.4/9.2/75 s for N=18/19/20; solution counts were not reported. The Release All solver independently returned the canonical N=20 count in 72.58 s including initialization. Static CPU/GPU splits were slower than GPU-only at N=18–20; device errors are reported without a silent CPU fallback, and cancellation is observed between batches.
>
> **Latest GUI result.** The user reported correct N=21 GPU / CountOnly / Hide counts: All in 354.2 s / 780 MB and Unique in 355.4 s / 1,570 MB. N=21 used the unchanged static stack; these single observations are not matched benchmarks, and the memory measurement type and environment were not specified.
>
> **Unique GPU verification.** The user reported GUI times of 0.4/1.4/9.6/73.8 s for N=17/18/19/20; counts were not reported. The actual CUDA Unique solver with ILGPU 1.5.3 matched canonical counts for N=4–20, with N=20 taking 73.14 s including initialization. Exploratory ILGPU 1.5.1 CPU-first runs measured N=18 at 1.33 s GPU vs 3.22 s CPU and N=19 at 9.55 s GPU vs 23.65 s CPU; these are not controlled benchmarks.
>
> **N=21 GPU follow-up.** Earlier, the user confirmed the Unique GUI count of 39,333,324,973 in 600.1 s on the RTX 4060. A shared-stack spike returned the same count in 405.649 s, excluding initialization, with an 8.959 s maximum host-observed batch. A subsequent production-counter spike returned the canonical All count of 314,666,222,712 in 398.127 s, excluding initialization; measured memory and an 8.592 s maximum host-observed batch are recorded in `NQueen.GpuSpike/README.md`. These batches are not watchdog measurements. An end-to-end full-solver run also returned the canonical All count in 394.799 s including initialization. Later GUI counts for both modes were reported correct, as above; cancellation responsiveness and display-driver safety remain open. CPU CountOnly retains known-count lookup at N≥21.
>
> **Shared-board follow-up.** The RTX 4060 shared-board path returned canonical N=21 All and Unique counts in counter runs. Simulated resource limits exercised CUDA fallback; actual insufficient-capability hardware remains untested. The CUDA-configured unit suite passed 685/685. Retain 32,768-task batches: an 8,192-task N=21 run and an earlier 32,768-task run were not matched. The user later reported correct N=21 GUI counts for both modes; cancellation latency and display-driver watchdog safety are not bounded. See `NQueen.GpuSpike/README.md`.
>
> **Compact-board investigation.** A byte-index shared-board candidate was 5–6% slower at N=18/19 All and Unique in small matched RTX 4060 comparisons, despite higher occupancy in two Nsight replay samples. Counts matched, but no causal mechanism was established; it was discarded. N=20/21 and other accelerator paths were not tested. See `NQueen.GpuSpike/README.md`.
>
> **48-thread GPU investigation.** A 48-thread RTX 4060 candidate matched N=18/19 All and Unique counts but averaged 10–12% slower than 32 threads in six matched repetitions. One production 32-thread Nsight capture showed low active lanes and occupancy; this does not establish a bottleneck or a gain. Production remains unchanged; see `NQueen.GpuSpike/README.md`.
>
> **Tail-stack follow-up.** The full-width tail-only shared stack is integrated for RTX 4060 All / Unique at N=4–20 after matched counts and timing checks. Two N=21 pairs per mode at 8,192 tasks per batch returned canonical counts but candidate means were 0.16% / 1.04% higher for All / Unique; N=21 retains the static path. The default 32,768-task batch was not compared, so a gain there is not ruled out. Four integrated N=19 All/Unique replay captures showed roughly 10.5 active lanes and 29.69–31.65% scheduler cycles without an eligible warp; separate counts matched. A CPU-only pair-domain predictor reduced a held-out N=19 task-lifetime model by 9.28%, versus 2.31% for the prior predictor; this is not a GPU speedup. Regenerated task and CPU mapping checks passed, but the original GPU trace lacks captured task states. The user confirmed the display idle; per-process compute attribution remained unavailable. CPU-only controller simulations passed, but the GPU pilot remains locked and no GPU work ran. GUI responsiveness, latency bounds, watchdog safety and other physical devices remain unverified. See `NQueen.GpuSpike/README.md`.
>
> **Work partitioning.** A block-cooperative 64-task queue showed no speedup in small matched N=18/19 samples. Capping its grid at four blocks per SM was substantially slower; eight blocks per SM showed no convincing gain in six matched repetitions. A separate coarser reverse-border / per-thread queue pilot matched fixed per-task outputs through N=16, but its N=18 fixed batch exceeded the conservative escalation gate; the N=18 queue and N=19 GPU pilot were not run. No speedup or watchdog bound was established. Production is unchanged. See `NQueen.GpuSpike/README.md`.
>
> **All traversal follow-up.** A limited adjacent-row swap preserving the side-pruning boundary matched small-board, N=18 and N=19 All counts but averaged 24.17% slower in three matched N=19 pairs. It was discarded; other row orders and genuinely different traversals remain open. Unique and N=20/21 were not tested; production is unchanged. See `NQueen.GpuSpike/README.md`.
>
> **Prefix granularity follow-up.** Selective splitting at eight children averaged 2.45–2.64% faster than pristine production at N=19 in six All/Unique repetitions per mode, but batches reached 1.147 s. Halving only its depth-5 batch size shortened observed maxima by 28–29% in a later six-repeat comparison, but was 3.17–3.27% slower than production. Bounded N=19 counter cancellation trials of the original selective prototype observed longer responses under one schedule. GPU instruction overlap, GUI response, watchdog safety, latency bounds and N=20/21 remain unverified; production stays at depth 6. See `NQueen.GpuSpike/README.md` for conditions and limitations.
>
> **GPU performance follow-up.** An All-only adaptive border-orientation heuristic matched tested counts but was 5.6% slower than fixed reverse at N=19; it was discarded. A Burnside prototype combining reflection GPU All and CPU rotation counting matched tested counts but took 2.57 times production Unique at N=19; a different All traversal remains untested. A device-reduction prototype matched tested counts but demonstrated no N=19 gain. An independent All-only border prototype matched tested counts; reverse traversal averaged 31% faster than forward at N=19 but was 2.53 times slower than production, so it was discarded. Unique was verified only in a separate small-board CPU orbit check, not in the prototype. An earlier All-only mirror prototype was also slower. A shared-memory stack reduced matched N=19 All and Unique timings by about 27% on the RTX 4060; integrated N=20 results matched known counts in single runs near 49 s. A 64-thread group was 3–5% faster than 128 in earlier repeated N=19/20 All and Unique runs; production now selects 32 only for the exact `NVIDIA GeForce RTX 4060` name and retains 128 otherwise. The 32-thread candidate averaged 3.19% / 3.03% faster in two N=21 All/Unique pairs; counts matched. N=19 All/Unique timing runs on the prior path matched counts and showed synchronized batches at about 95% of elapsed time. Two later elevated Nsight captures of the actual 64-thread kernel showed about 10.4–10.5 active lanes per warp and 40–42% scheduler cycles without an eligible warp; the separately run All count matched. These two replayed batches suggest divergence or latency as investigation leads, not a confirmed root cause or performance gain. A packed shared-stack backtracking candidate was slower at N=19 and discarded. Compact prefix storage reduced measured N=20 peak host working set and allocations in a single comparison. Depth 5 reduced elapsed time but greatly increased observed batch duration; depth 6 remains the default. Other accelerators retain the local stack. Packed-local-stack, workload-grouping and per-thread queue experiments were discarded; 32,768-task batches remain the default. The production-All plus CPU-rotation Burnside candidate reproduced N=19 Unique, but its separately timed estimate was 0.6% slower than production Unique; an integrated implementation was not built, and no gain was established. A genuinely different All traversal and other symmetry decompositions remain potential experiments; measure independently before adoption. See `NQueen.GpuSpike/README.md` for scope and limitations.

>
> Earlier CPU-kernel work (iterative DFS, SIMD, `Backtrack2` bounds elision and penultimate-row inlining) measured within noise. Q27-style border pre-placement was correct for N=4..18 but 1.7x slower at N=18 (5,170 vs 3,108 ms All CountOnly); reverted. .NET 11 GA versus .NET 10 measurements are recorded in `docs/BASELINE-RESULTS.md`; gains were small and workload-dependent.

Historical shipped work lives under **Recently shipped** and **Backlog — Kernel Performance** below.
Keep this top section short: current state, next task, and only the warnings needed for the next session.

---

## In-flight diagnostic preparation (2026-12-23)

The committed diagnostic remains locked. Three separately user-authorized temporary runs each released one fixed 32-thread kernel and returned the expected readback. The first missed its post-completion handshake at the 15-second deadline; the second completed sampling and supervisor-observed cleanup after the process/protocol limits were raised to 45/40 seconds. The third completed the handshake and cleanup and captured raw PDH values. All three remain **INCONCLUSIVE** for CUDA attribution because utilization intervals and kernel overlap are unverified.

- User responsiveness observations (2027-01-02): unprofiled GPU All / CountOnly / Hide runs returned correct N=19, N=20 and N=21 counts; the user reported no responsiveness issues. Edge open and Visual Studio closed were requested for N=20 and N=21, but not explicitly confirmed. These subjective observations do not establish a fix or explain the intermittent blockage. See `NQueen.GpuSpike/README.md` for reported times and memory.
- Trace finalization preparation (2027-01-02): the invocation-bound CPU-only Nsight lifecycle stopped while an inert worker was alive, verified Job cleanup, finalized the matching deferred collection, and found two worker-PID thread records in the export; the final session list was empty. An opt-in observer now exposes the borrowed exact Job handle for separately retained descendant membership checks, with inert-process tests. Target-controlled capture, retained target identity and report-finalization ordering remain unimplemented. This does not establish exclusive ownership against concurrent sessions, CUDA tracing or GPU cleanup. Nsight documents concurrent sessions; neither snapshots nor locks followed only by this tooling exclude independent profilers. Before the live control, resolve and independently review session concurrency, actual single-launch CUDA integration and failure cleanup. Existing CUDA and streaming locks remain unchanged; no new CUDA control ran. Profiler metadata may include GPU identity. See `NQueen.GpuSpike/README.md`.
- GPU timeline control (2027-01-02): Nsight Systems 2026.6.1 captured a correlated `cuLaunchKernel` and 32-thread `Kernel_Write` from one approved supervised control; expected readback and supervisor-observed job cleanup succeeded. Nsight warned that forced termination may have left CUDA trace data incomplete, despite its zero-lost-events summary. This is not an N=19 solver or desktop-responsiveness measurement; the blockage cause remains unknown. Review safe trace finalization before any further experiment, without weakening supervision; keep evidence local and locks intact. See `NQueen.GpuSpike/README.md`.
- N=10 identity/readback preparation: the locked offline pilot now has a follow-up patch comparing selected CUDA UUID/LUID with independent NVIDIA/DXGI observations before CUDA setup, after accelerator setup, before the first launch and after final synchronization. Create-new adapter snapshots record UTC and monotonic timestamps; CPU-only checks cover identity mismatch. The observer's executable/path and environment are not sealed, and it has not been run; actual GPU I/O, trusted provenance, interval coverage and attribution remain unverified. No GPU work ran; see `NQueen.GpuSpike/README.md`.
- N=10 scope preparation: offline patches restrict the controller to four N=10 stages and the independently locked GPU method to N=10. A fresh copy layered the prior deadline and bounded-health fixes; its locked Release build and 23 Python tests passed, including four CPU-synthetic stages and both locks. This is not a live implementation review or authorization; strict telemetry, trusted provenance, selected-device identity, actual GPU I/O and cleanup remain unresolved. See `NQueen.GpuSpike/README.md` for reproduction and limits. No GPU work ran.
- Offline evidence review: the native PDH collector stores local collection FILETIME and uninterpreted raw fields but does not retrieve the counter type or provider-defined utilization window; these records cannot establish overlap with kernel execution. Retained data also omits selected-adapter-wide raw details and cannot exclude competing work. Treat existing attribution as **INCONCLUSIVE**, not idle/busy. A future experiment should use app-aware CUDA kernel timestamps (e.g. Nsight Systems) and, only if desktop responsiveness is the target, pair with bounded GPU/presentation ETW while validating clock correlation and event loss. Profiler overhead, system-wide competing-work coverage, and ETW packet-vs-kernel meaning remain limitations. Pilot locks remain; any live work requires separate review and explicit fresh approval. See `NQueen.GpuSpike/README.md`.
- One separately approved desktop-observation N=19 All/Hide/CountOnly run returned `4,968,057,848` in 12.666 seconds. The 10.827-second final collection exceeded the former 10-second limit and completed acknowledgement, hold and supervisor-observed job cleanup, exercising the interval fix live. The user reported no desktop lag or freezing; this is subjective and no objective desktop measurement or trace was collected. GPU attribution and native cleanup remain unverified. No retry occurred; locks were restored, Release rebuilt locked (0 warnings/errors), and 34 focused Python tests passed. Evidence remains local at `Results\desktop-responsive-n19-20261223-1444`; further live work requires separately reviewed scope and approval.
- One separately approved post-fix N=19 All/Hide/CountOnly run returned `4,968,057,848` in 12.398 seconds and completed the collection acknowledgement, hold and supervisor-observed job cleanup. The cumulative final snapshot spanned 9.744 seconds, below the prior 10-second limit: the over-limit fix was validated synthetically, not by this live run. PDH attribution and native GPU cleanup remain unverified. No retry occurred; locks were restored, Release rebuilt locked (0 warnings/errors), and 34 focused Python tests passed. Evidence is retained locally at `Results\solver-interval-check-20261223-1436`; further live work requires a separately reviewed scope and fresh approval.
- Offline review of the retained N=19 ETL linked 36 worker queue-packet pairs to the matching NVIDIA adapter. One 77.44 ms desktop-present event gap overlapped the longest packet; an uncontrolled pre-dispatch window also contained a 200.50 ms gap. Neither event gaps nor packet lifetimes establish displayed-frame latency, kernel duration, GPU contention or causation. The earlier failed supervision outcome and unverified PDH intervals are unchanged; see `NQueen.GpuSpike/README.md` for timing, loss and clock limitations. Next, consider a separately reviewed controlled observation with display/input correlation only if it answers a specific question; any live work requires fresh approval.
- A separately approved N=19 All/Hide/CountOnly run with a system-wide WPR GPU/desktop trace returned the canonical `4,968,057,848` in 13.56 seconds, but the final 11.46-second sample span exceeded the supervisor's then-current 10-second maximum, preventing acknowledgement and success-path cleanup evidence. The worker PID was absent at a later check. The analyzed relogged ETL reports zero lost events/buffers, not an independent original-recording loss measurement; it contains lost-event records for another logger and unresolved-provider events. Owner-PID GPU queue events and desktop composition events occurred during the host dispatch window; kernel attribution, PDH intervals and desktop responsiveness remain unverified. Evidence is local at `Results\solver-etw-20261223-1347`; no retry occurred. Locks were restored, the Release worker rebuilt locked (0 warnings/errors), and 4 executable-lock and 19 coordinator tests passed. The subsequent offline protocol fix bounds cumulative final snapshots by the existing session timeouts, retains the initial baseline limit and continuity/freshness checks, and exercises an 11-second synthetic Python/C# exchange; it cannot change the prior failed outcome. Further live work requires a separately reviewed scope and fresh approval.
- One user-approved N=19 production `BitmaskSolver` All/Hide/CountOnly run returned `4,968,057,848` in 11.83 seconds including initialization, with 1,158,842 GPU tasks across 36 synchronized batches and a 5.545-second host dispatch window. CUDA/adapter identity matched before setup, after warm-up and after dispatch; the supervisor recorded job cleanup. All 18 samples had 416 selected-adapter and 13 owner-PID instances with valid statuses. Ten positive 3D readings (57.38–100%) were timestamped inside the host dispatch window and one 44.19% sample afterward, but PDH measurement intervals are unverified: the result remains **INCONCLUSIVE** for overlap and causal attribution. Evidence: `Results\supervised-solver-n19-20261223-132327` (run `e4df3a0f-7ea6-4cca-b9cc-de931951b160`). No retry occurred; locks were restored and Release rebuilt locked (0 warnings/errors). The 120/110-second limits are best effort; warm-up/setup preceded baseline collection.
- Live observations: the first two runs each returned 377 selected-adapter instances and 13 owner-PID engine instances, with positive 3D samples of 0.7545% and 2.6398%. The third returned 416 selected-adapter instances and 13 owner instances in each of nine samples; one 3D sample was 0.156894%. All three returned the 32 expected values. The first lacked completion/cleanup evidence; the second and third completed the handshake and supervisor-observed job cleanup. The third raw FILETIME, interpreted as local wall time, was within about 5 ms of the collector log in eight of nine samples, with one sample about 88 ms earlier. The positive reading was sampled after synchronization, and this timestamp/raw-value evidence still does not determine the utilization interval or establish kernel overlap/causation. Evidence is retained in `Results\live-cuda-diagnostic-20261223-1223`, `Results\live-cuda-diagnostic-20261223-retry1`, and `Results\live-cuda-diagnostic-20261223-1305-raw-pdh`. Locks were restored and the Release executable rebuilt locked after each run; any further attempt requires fresh approval.
- An independently locked protected streaming entry point shares the existing directory preflight; tests can substitute the streaming lock to reach only the still-locked worker. Existing unprotected entry points remain available. This does not seal evidence or establish live readiness.
- The coverage job excludes `NQueen.Gpu` from instrumentation to avoid ILGPU compilation failures and separates per-project reports to prevent overwrites; the published report already excludes that assembly, and the fast gate still runs its tests. CUDA locks and live blockers are unchanged.
- An opt-in locked-run entry point invokes the protected-directory preflight before starting its worker; other supervisor entry points do not require it. PowerShell resolution and inherited environment are unsealed; parent access, path races, privileged access and retention remain unresolved.
- A standalone Windows preflight can create and verify a new evidence directory with a protected current-user/SYSTEM ACL; tests cover synthetic files and the locked worker. The supervisor does not require this directory, and parent access, path races, privileged access and retention remain unresolved.
- CUDA supervisor cleanup now retains original and evidence errors alongside pipe and journal close failures, and attempts both closes. This does not guarantee job, native or GPU cleanup.
- The locked CUDA supervisor passes protocol configuration through an explicit Unicode child environment without modifying or restoring its process-wide environment. Other inherited values are copied, not sanitized or sealed.
- Adapter-observer termination now checks whether its process exited and retains both observation and cleanup errors if termination cannot be confirmed. This is not a guarantee of descendant or GPU cleanup.
- An offline, non-authorizing inventory can record and compare selected scripts, including the protected-directory helper, and top-level Release binaries without starting a worker or querying the GPU. Inventories made before the helper was added will not match. It does not establish trusted provenance, seal a launch or evidence access, cover external runtimes/environment, or prevent file races; those remain live blockers.
- The Python streaming coordinator and C# bootstrap have a combined Windows pipe/job test with a separate synthetic worker, adapter and counters. It checks completion hold, evidence correlation, worker termination and identity-mismatch rejection before release; it does not validate actual CUDA or native GPU cleanup.
- The streaming coordinator is wired to the fixed CUDA worker and job supervisor behind a separate unconditional lock, with a completion-hold handshake. Three separately authorized temporary runs exercised it; the second and third completed the handshake and supervisor-observed cleanup. The permanent locks remain unchanged and none of the outcomes establishes counter-interval attribution. See the live observations above.
- The committed CUDA executable connects to the job supervisor and rejects at its existing lock, with retained-owner/pipe-peer checks and run-bound evidence. The three separately authorized temporary live attempts described above bypassed the locks only for one controlled kernel each; committed locks remain unchanged.
- Bounded worker/collector protocol is connected to the existing host; actual CPU bootstrap binds the pipe peer to its retained job-owned process handle at startup/release/completion. Native PDH interop reads bounded raw and formatted arrays with matching instance sets; owner evidence includes raw status, local FILETIME collection timestamp and raw values. In the third live run, local FILETIME closely tracked collector log time in eight of nine samples, but the positive 3D reading occurred after synchronization and the measurement interval remains unknown. This does not establish overlap, repeatability or kernel attribution.
- Parent reserves and flushes worker/outcome evidence before pipe/child startup; child claims are exclusive and run-bound. Worker hold-send intent/entry/failures are journaled; neither returned worker output nor protocol completion alone proves job cleanup.
- Startup is **identity validation → preparation → fresh selected-device/adapter reads and verification → baseline request → single release → launch**. Setup may itself cause GPU activity before release. Missing owner counters after setup remain inconclusive and prevent release; preparation failure/cancellation prevents a baseline request, and initial identity mismatch prevents setup.
- Post-setup identity freshness: re-read actual selected-device identity and adapter after preparation, compare both with pre-setup identities before readiness/baseline/release, and preserve available refresh observations in outcome evidence. Fake mismatch/read-error/cancellation cases verify no baseline/launch and backend disposal. This boundary check is not atomic identity continuity through native dispatch.
- Latest post-run validation: the Release diagnostic rebuilt with both solver locks restored and **0 warnings/errors**. Focused checks passed: **19/19** solver/streaming coordinator, **4/4** locked executable, **9/9** owned-CUDA bootstrap, **2/2** synthetic pipe/job, **15/15** GPU symmetry counter, and **20/20** solver routing tests. The single bounded N=19 run and its limits are recorded above; no retry occurred. Full unfiltered suite was not rerun. Earlier, **1,099** fast-subset tests passed with coverage on CPU (861 unit and 238 ViewModel), producing separate project reports and a merged report for Domain, Kernel and Shared; `NQueen.Gpu` was not instrumented. Historical live/read-only observations below are separate.
- Next blockers: validate the 45/40-second budgets and cleanup behavior beyond the two successful protocol completions; determine what raw PDH values represent for GPU utilization and establish measurement intervals/overlap before any attribution; review executable/dependency provenance, evidence access and configuration sealing. Native calls, filesystem flush and cleanup are best effort, not hard guarantees. The pair-domain pilot remains locked; any further live attempt requires a separately reviewed plan and fresh approval.

## Current State

| Item | Value |
|---|---|
| Latest release | **1.0.0** — 2026-05-29 (merged from `refactor/consolidate`) |
| Active track | **In-flight diagnostic preparation (see above); the latest N=19 run returned the canonical count and completed the supervisor handshake and cleanup with a 10.827-second final collection, exercising the corrected over-10-second case. The user reported no desktop lag or freezing; attribution remains inconclusive. Solver locks are restored and the Release executable rebuilt locked; no further run is authorized by this result.** GPU performance — `Get-Counter` can miss instances created after wildcard expansion; a native PDH raw wildcard-array control observed a CPU child appear and disappear. A fixed CPU rate counter returned invalid formatting until a baseline was collected; raw timestamps are documented as local time, not UTC. Eight fresh read-only GPU queries showed no returned-path changes, so natural GPU churn and PDH GPU discovery remain unvalidated; stop this validation path rather than manufacture GPU activity. GPU rate baselines, identity continuity, measurement boundaries, selected-device CUDA coverage and competing-workload attribution remain unverified. The pilot remains locked; a CUDA control requires a separately reviewed plan and explicit current approval. Process creation, cleanup and pipes are not hard-bounded. A weaker observational policy cannot establish GPU idleness or authorize a launch; any change requires live implementation review and explicit risk acceptance. Re-seal and validate the actual runner, job behavior, device identity, orchestration, cancellation and input/output before a staged pair-domain pilot. Shorter batches are also required before further coarser-border queue trials. N=21 remains on the static path; GUI responsiveness/watchdog safety remain open. |
| Target framework | .NET 11 / C# 15 (`net11.0` / `net11.0-windows` for GUI) |
| Test count | Latest post-live validation: **34 / 34** focused Python lock and coordinator tests passed after rebuilding the locked Release diagnostic; these tests did not query the GPU or launch CUDA. Earlier offline interval-fix validation: **87 / 87** focused tests passed (51 C# and 36 Python), including synthetic cross-language pipe/job and locked-worker checks; no GPU query or workload ran. Previous post-trace validation: **23 / 23** Python executable-lock and coordinator tests passed after rebuilding the locked Release diagnostic; these tests did not query the GPU or launch CUDA. Earlier post-live validation: **59 / 59** focused tests passed (32 Python owned-CUDA/PDH/streaming plus 27 .NET CUDA host/protocol) after rebuilding the locked Release diagnostic. The tests themselves did not query GPU or launch CUDA; the separate one-kernel live run is documented above. Prior locked-diagnostic subset: **34 / 34** protected-directory, locked-worker and synthetic streaming tests passed. Latest fast coverage subset: **1,099 / 1,099** passed (861 unit + 238 ViewModel), CPU configuration; `NQueen.Gpu` was excluded from instrumentation. Earlier diagnostic subsets: 18 Python tests including a real CPU-counter control, 19 Python tests, 32 Python tests, 22 Python tests, 41 Python tests, 24 Visual Studio and 6 Python tests, 22 Visual Studio and 19 Python tests, and 50 Visual Studio and 42 Python tests passed. Full unfiltered suite not rerun locally. Historical results: Focused CPU cancellation, solver modes, mocked GPU routing, run-context, benchmark and GUI tests: **128 / 128** passed (735 unit tests discovered). User reported **936 / 936** tests passing after Test Explorer discovery was repaired (configuration unspecified). Latest tail-stack focused Release tests: **86 / 86** each in CUDA-configured and CPU configurations (launches, counts, prefix storage and solver routing). Earlier isolated CUDA-configured full unit suite: **685 / 685**. Last full unfiltered Debug run: **866 / 866** (Unit 639 + ViewModel 227); updated ViewModel suite: **238 / 238**. Historical fast coverage: **773 / 773** (Unit 566 + ViewModel 207, Release). Earlier runs labeled non-Slow used an incorrect `Category!=Slow` filter. |
| Code coverage | Historical: **94.4 % line / 82.6 % branch** (merged Cobertura report including TestShared, 773 fast-subset tests, Release, 2026-12-02). GUI: **94.2 % line / 79.8 % branch**. The previous 93.9 % / 82.9 % measurement used an ineffective `Category!=Slow` filter and is not directly comparable. For current runs use `--filter "Speed!=Slow&Speed!=Heavy&SkipInCI!=true" --results-directory-layout per-module --coverage --coverage-settings IlgpuCoverage.settings.xml --coverage-output-format cobertura` and merge the two project reports with `reportgenerator`. `NQueen.Gpu` is excluded from instrumentation. |
| Build status | Diagnostic preparation: CUDA diagnostic project build succeeded. Previously targeted Release unit-test build and CPU diagnostic build succeeded. Historical status: Latest targeted Release build (unit tests and references) succeeded; changed-file style verification passed. Earlier full solution build: 0 errors / 0 reported warnings; style analyzers (IDE0028/0290/0300/0305, CA1829, IDE1006) clean after PR #54. |

### Recently shipped (see `CHANGELOG.md` `[Unreleased]` for full detail)
- **Locked diagnostic evidence wiring**: the private CUDA prototype references the existing outcome runner behind its unconditional lock; the executable cannot reach it, and real evidence, identity and CUDA execution remain unverified.
- **Locked diagnostic telemetry**: the read-only collector observed the actual supervisor-owned locked diagnostic using a retained process handle; no GPU work ran, and CUDA attribution, binary provenance and hard deadlines remain unverified.
- **Owned CPU telemetry**: the read-only collector observed a supervisor-owned inert CPU process using a retained process handle and creation time; CPU-only integration passed, but CUDA attribution and hard deadlines remain unverified.
- **Supervised read-only collector**: the existing CPU-child collector ran under a Windows job; three samples returned 416 selected-adapter instances without observed churn. CUDA observation and dynamic discovery remain unverified.
- **Locked CUDA diagnostic executable**: the separate executable reaches the existing unconditional lock and is tested directly and under a Windows job; live identity collection, telemetry and CUDA launch remain unimplemented or unverified.
- **Fixed CPU job supervisor**: a no-argument wrapper runs and validates the real CPU diagnostic under the job prototype; executable provenance, CUDA supervision and telemetry remain unverified.
- **Process-supervision prototype**: an unconnected generic Windows job and capped-output primitive passed CPU worker and inert process tests; arbitrary commands are not restricted, cleanup is not guaranteed and CUDA supervision remains unverified.
- **CUDA identity recheck**: metadata-only CUDA and NVIDIA/DXGI UUID and LUID matched; no kernel ran and ILGPU selection and attribution remain unverified.
- **Read-only telemetry control**: three CPU-child samples returned 403 selected-adapter instances with no returned-path churn; CUDA visibility and dynamic discovery remain unverified.
- **Diagnostic outcome evidence**: an unconnected fake-backend runner reserves a new file before execution and records outcomes, bounded readback and available device identity observations, including mismatches; incomplete or missing evidence remains inconclusive and cannot authorize GPU work.
- **Diagnostic validation evidence**: fake-backend host snapshots distinguish readback and final identity verification boundaries; incomplete phases and completed checks do not authorize a live run or establish overall success.
- **Locked CUDA host sketch**: CPU-only fake-backend tests cover single-use ordering, fail-stop boundaries and a create-new host phase snapshot; real backend and entry-point locks remain unconditional. Identity collection, complete durable evidence, supervision, real CUDA behavior and live authorization remain incomplete or unverified.
- **CPU timeout control**: a substituted inert child was observed started and terminated on timeout without retry; actual worker timeout, descendants and GPU cleanup remain unverified.
- **CPU diagnostic supervision**: a separate CPU-only worker and fixed-command supervisor validate the real output; worker failures are simulated. The actual CUDA supervisor, binding, attribution and live authorization remain unimplemented or unverified.
- **Adapter identity comparison**: synthetic tests compare supplied adapter-probe-shaped observations with selected CUDA identity values; collection, freshness, actual device matching and GPU coverage remain unverified.
- **Selected CUDA identity reader**: unconnected device-handle reader has fake-API tests; native interop, independent identity matching and live use remain unverified.
- **CPU diagnostic host**: a single-use CPU-only host executes the fixed kernel and verifies readback; CUDA control, identity, supervision and live authorization remain unimplemented or unverified.
- **One-launch diagnostic kernel**: the 32-lane ILGPU write kernel passed a CPU-backend test; CUDA dispatch remains unverified.
- **CUDA identity validation**: the metadata probe rejects malformed or nil UUIDs, malformed or zero LUIDs and invalid node-mask or filter metadata; tested with synthetic inputs only, without rerunning the driver.
- **ILGPU identity investigation**: source review identified a possible same-process CUDA device-handle binding and enumeration pitfalls; actual binding, device continuity and GPU coverage remain unverified.
- **Synthetic CUDA control protocol**: CPU-only model checks supplied identities, single-launch ordering, output and fail-stop behavior; no live control or authorization is implemented.
- **GPU diagnostic proposal**: review a one-launch CUDA control as a possible departure from the natural-churn stop condition; implementation, review of actual code and explicit risk acceptance remain prerequisites. Neither pilot lock changed.
- **CUDA device identity control**: one CUDA device's UUID and LUID matched NVIDIA/DXGI metadata; ILGPU selection, GPU activity and attribution remain unverified.
- **CPU and GPU investigation**: a small-board one-worker control was inconclusive; CUDA release guidance does not establish compatibility of the bundled CUPTI DLLs with driver 610.88. No optimization or GPU attribution was established.
- **CUPTI local inventory**: Nsight Compute contains CUPTI DLLs; standalone compatibility, device attribution and GPU telemetry remain unverified.
- **CUDA timing source assessment**: CUPTI activity records may provide owned-kernel timing, but require validation and do not resolve competing-work attribution; no trace ran.
- **CPU PDH query timing**: a fixed-counter query timestamp differed from host UTC by approximately the local offset; per-instance GPU intervals remain unverified.
- **CPU-only telemetry consistency**: reject owner churn exceeding returned selected-adapter churn; GPU discovery and attribution remain unverified.
- **All-mode sample cap**: CPU materialization below the lookup threshold honors the configured positive cap for samples and notifications.
- **Result snapshot protection**: expose retained solution references through a read-only collection.
- **Result snapshot consistency**: infer solution totals from the retained snapshot without re-enumerating lazy sequences.
- **CPU in-flight cancellation**: canceled sample and visualization phases skip final counting, preserve retained samples with an inferred count when needed, and do not report completion afterward.
- **CPU pre-cancellation**: canceled calls return empty without notifications at dispatch, including fast and lookup paths; validation and GPU routing remain unchanged.
- **CPU cancellation controls**: pre-canceled N=18 All/Unique and solver reuse are tested; six dedicated-thread observations returned partial counts but do not explain the prior failure or establish a cancellation bound.
- **CPU depth-specialization experiment**: six matched N=18 pairs established no speedup; the candidate was not merged. A timer-based baseline cancellation check was inconclusive; see `NQueen.Benchmarking/README.md`.
- **Benchmark discovery**: a local solution and benchmark-directory launch avoid duplicate projects in preserved repository-level artifacts; root-directory launches can still fail.
- **CPU benchmark count validation**: check the focused All CountOnly configuration against its canonical count before timing.
- **CPU benchmark investigation**: recorded a short in-process N=18 baseline and duplicate-project workaround; no solver speedup was established.
- **CPU late-instance rate control**: observed an invalid first rate and a valid second rate for a new process; GPU rate baselines remain unverified.
- **CPU-only telemetry timing**: added a conservative UTC-to-arrival consistency check; this does not establish GPU measurement intervals.
- **CPU-only PDH rate control**: verified a baseline-dependent fixed CPU counter and documented local raw timestamps; GPU timing remains unverified.
- **Fresh GPU path observations**: eight read-only snapshots showed no returned-path changes, leaving natural churn and PDH GPU discovery unverified.
- **CPU-only PDH raw-array control**: observed a newly started CPU child and its exit; GPU counter discovery and rate baselines remain unverified.
- **CPU-only wildcard control**: demonstrated that an ongoing `Get-Counter` query missed a new CPU-process instance; GPU coverage remains unverified.
- **CPU-only telemetry diagnostic**: synthetic controls passed; read-only returned paths cannot establish dynamic discovery or CUDA coverage.
- **RTX 4060 tail-only stack, N=4–20**: integrate dynamic shared storage after repeated N=19 / matched N=20 All/Unique counts and cancellation/fallback controls; N=21 retains its static kernel pending separate validation.
- **RTX 4060 32-thread group**: select 32 threads only for the exact RTX 4060 CUDA name; two matched N=21 pairs per mode returned canonical counts and averaged about 3% faster. Focused CUDA/CPU tests passed; other physical devices and the N=21 GUI remain untested.
- **RTX 4060 GPU shared board**: use shared board storage for the RTX 4060; simulated resource-limited CUDA fallback and N=21 counter counts were verified. GUI N=21 and other physical devices remain untested.
- **Test parameterization review**: consolidated matching null-image converter cases; retained separate tests where merging would obscure behavior or independent expectations.
- **Fast-subset coverage refresh**: recorded coverage after correcting the test filter; historical figures are not directly comparable.
- **Fast test filtering**: CI and coverage commands exclude the actual Slow, Heavy and SkipInCI traits; earlier incorrectly labeled runs are identified.
- **Completed-run progress isolation**: ignore progress from completed runs, including after a subsequent run starts.
- **Simulation failure handling**: report solver failures without signaling completion or leaving stale results, and allow retry after cleanup.
- **Solver run-context cleanup**: clear per-call cancellation, callbacks and pause gate when asynchronous calls finish or fail, preventing stale state in later direct solves.
- **Solver call isolation**: serialize context assignment and solving for concurrent calls on one solver instance; configuration and disposal remain caller-managed.
- **Canceled-run isolation**: wait for a canceled solver to exit before allowing input changes or another simulation; retain run-owned cancellation and pause resources until cleanup.
- **Framework and documentation refresh**: updated the GUI title and GitHub About description to .NET 11 / C# 15, corrected README details, and labeled historical documents.
- **Canceled-run progress**: ignore progress callbacks from canceled simulations, including after a subsequent run starts.
- **IDE suggestion cleanup**: migrated chessboard observable properties, tightened a read-only span, and simplified single-size benchmarks and test syntax.
- **Cancel simulation on disposal**: signal cancellation and release a paused solver; defer run-owned cleanup until the task exits and ignore late callbacks.
- **Canceled window close lifecycle**: retain the MainViewModel if a `Closing` handler cancels closure; regression-tested canceled then successful close.
- **Chessboard lookup investigation**: direct scanning saved allocations but no user-visible gain was established; production lookup unchanged. See `NQueen.Benchmarking/README.md` for measurements and limitations.
- **GUI startup diagnostics**: preserve original startup exceptions instead of mislabeling all failures as dependency registration.
- **Chessboard cleanup**: removed an unused dispatcher dependency and unreachable visualization render branch.
- **Centralized C# language version**: one shared setting in `Directory.Build.props`; project target frameworks remain explicit.
- **Visualization timer cleanup**: consolidated delay clamping and rendering conditions; preserved delayed and no-delay channel behavior.
- **Benchmark path documentation**: corrected current solver routing descriptions without renaming benchmarks or their result labels.
- **Benchmark documentation**: linked the post-upgrade comparison from the benchmark guide and labeled pre-upgrade profile results as historical.
- **GUI coverage follow-up**: square property notifications and window lifecycle/error-path tests; refreshed coverage after the .NET 11 upgrade.
- **.NET 10 / .NET 11 GA comparison**: N=16–18 Unique/All and a repeated N=17 All run are recorded in `docs/BASELINE-RESULTS.md`.
- **.NET 11 / C# 15 upgrade** (`upgrade/dotnet11-csharp15`), including CI and Microsoft.Extensions packages.
- **NativeAOT publish profile for Console** (`ci/console-nativeaot-profile`). `dotnet publish NQueen.Console -p:PublishProfile=NativeAot-win-x64`; 0 AOT/trim warnings.

- **Penultimate-row inlining in `Backtrack2`, negative** (`perf/backtrack2-penultimate-row`).
  N=16/17/18 61.28 / 419.59 / 2,992.7 vs 60.75 / 426.74 / 3,013.9 ms (within noise); reverted.

- **N=20 + tuning evidence** (`docs/n20-perf-evidence`). N=20 Unique CountOnly 192.3 s (count
  verified, 27.2/28 cores). `Backtrack2` bounds elision and extra parallelism: negative. NativeAOT
  Console: startup 87 -> 19 ms, N=18 ~-3 % (candidate for a publish profile).

- **Console vs GUI parity check** (`perf/console-gui-parity`, 2026-10-03). Same kernel path;
  time/allocations match at N=8..16; GUI adds a fixed ~3-13 us async/sink overhead.
- **Materialize sample collection** (PR #57, 2026-10-03). All Materialize N<14 now two-phase
  (N=12 `5.6 -> 0.4 ms`, N=13 `30 -> 1.1 ms`); samples validated distinct + legal for N=4..18.
- **Single mode audit** (PR #56, 2026-10-03). Docs-only; no change needed.
- **Symmetry-class counter tuning + All routing** (PRs #52, #55, 2026-10-02). Unique/All counts
  via shared Takaken counter; N=17/18 ≈ `426 / 3,050 ms`.
- **Code-style cleanup** (PR #54, 2026-10-02). Collection expressions, primary ctors, CA1829.
- **Unique CountOnly DFS optimization** (`perf/solver-optimization-pass`). Superseded by the
  symmetry-class counter above.
- **Private-field naming analyzer cleanup** (`chore/warning-cleanup`). Aligned `.editorconfig`
  naming rules and removed IDE1006 findings.

- **Benchmark docs / N=20 validation follow-up** (`chore/benchmark-docs-n20-validation`, 2026-10-01). Refreshes benchmark baseline docs with the cleaner low-load rerun and clarifies N=20 Unique CountOnly validation.

- **CountOnly summary label** (`fix/countonly-summary-label`, 2026-10-01). Shows `Solutions`
  for CountOnly All/Unique runs and reserves `Solutions (Max: 5)` for Materialize mode.

- **CountOnly progress completion** (`fix/progress-completion-accuracy`, 2026-10-01). Keeps
  terminal 100% progress reporting active for All/Unique count-only runs while avoiding
  per-solution event overhead.

- **Fresh benchmark baseline** (`perf/fresh-benchmark-baseline`, 2026-10-01). Captured current
  `unique` and `all` BenchmarkDotNet profile results on the local i7-14700K/.NET 10 machine and
  fixed named profiles to run non-interactively.

- **Benchmark harness cleanup** (`chore/benchmarking-harness-cleanup`, 2026-10-01). Added
  named benchmark profiles and usage documentation so future solver-performance work starts from
  the canonical BenchmarkDotNet evidence set rather than stale default runs.

- **NuGet maintenance refresh** (`upgrade-nuget-modernize`, 2026-10-01). Updated central
  package versions for Microsoft.Extensions, Microsoft.NET.Test.Sdk, Microsoft.Testing coverage,
  Moq, and xUnit v3 assert/core packages; removed the unused `xunit.runner.console` central
  version entry. Restore/build passed and the full local suite remains green at 702/702.

- **GUI/Console solver setup consolidation and benchmark** (PR #16,
  `perf/benchmark-gui-console-unique-countonly`, 2026-08-31). Added shared
  `BitmaskSolverRunConfigurator` in Kernel and wired GUI, Console interactive,
  Console non-interactive, and `FrontEndInvocationPathBenchmark` through it for
  comparable `DisplayMode.Hide` paths. Validated that same-process GUI-style vs
  Console-style invocation has no meaningful gap across representative paths;
  manual N=19 timing spread is likely process/runtime scheduling or measurement noise.
- **Copilot progress-update preference** (PR #17, 2026-08-31). Added concise
  progress-update guidance to `.github/copilot-instructions.md`.
- **NuGet/xUnit/MTP maintenance and cleanup** (PRs #12–#13, 2026-08-28). Updated
  central NuGet packages including xUnit v4, migrated tests to Microsoft.Testing.Platform,
  and removed redundant coverlet packages after MTP-native coverage was enabled.
- **Tracked documentation spreadsheet restored** (PR #14, 2026-08-28). Restored
  `Documentation/Elapsed Times.xlsm` to source control while keeping future local edits
  ignored via per-clone `git update-index --skip-worktree`.

- **Stop/Resume pause for Visualized Single mode (N ≤ 8)** (`feat/visualize-single-pause`).
  New toggle button pauses/resumes the live queen-placement animation, freezing placed
  queens and resuming exactly where the DFS stopped. Cooperative pause gate
  (`ManualResetEventSlim`) threaded `SimulationContext` → `BitmaskSolver` →
  `BitmaskSearchEngine.Request.WaitIfPaused`, invoked only on the `s._Visualize` path so
  the perf-critical count/parallel loops are untouched. Button visible only for
  `Visualize` + `Single` within `MaxVisualizeSingleBoardSize` (= 8). 10 new
  `MainViewModelPauseTests`; ViewModelTests 135/135, build clean.
- **`.editorconfig` consolidation** (`chore/editorconfig-consolidation`, 2026-07-21).
  Deleted dead `.editconfig`; merged `trim_trailing_whitespace`, IDE0065/IDE0161
  warnings, and `:warning` severity for namespace/using-directive rules into
  `.editorconfig`. Build clean, 651/651 tests passing.
- **Codecov coverage badge + no-regression ratchet** (PR #5, `ci/coverage-badge-ratchet`,
  2026-07-21). Extended the non-blocking `coverage` job to run on PRs; added
  `Cobertura` report type + `codecov/codecov-action@v5` upload; created
  `.github/codecov.yml` (auto ratchet, informational patch gate); added badge to
  `README.md`. CI triggers broadened to `docs/**`, `test/**`, `ci/**`. Docs-only
  except `ci.yml` and `codecov.yml` — 651/651 tests passing, build clean.
- **README legacy-rename fix** (PRs #1–#2, squash-merged, 2026-07-21).
  stale `SearchComparisonNet` README (left over from the pre-rename repository) with
  correct NQueen content: solver modes, feature table, solution layout, CI badge, and
  build/test/run commands. ROADMAP updated in the same pair of commits. Docs-only —
  651/651 tests passing, build clean.
- **Test-suite reorganization + consolidation** (shipped on `test/coverage-domain-settings-context`, PR #38 series).
  Restructured `NQueen.UnitTests` into behavior-based folders
  `Shared/`, `Registration/`) and unified `[Trait]` usage on two orthogonal axes
  (`Category` for behavior, `Speed` for `Slow`/`Heavy`), enabling fast-subset
  filtering. Folded the redundant `UniqueCountingAccuracyTests` into
  `SolverSolutionCountTests` and dropped the `ExpectedSolutions` count-wrapper
  indirection in that file. Test-only, history-preserving (`git mv`) — **651/651
  unchanged**, build clean. See the `## Test Organization & Trait Convention`
  section below for the taxonomy.
- **Test-coverage expansion series** (PRs #35–#38, squash-merged). Grew the suite from 535 to 651
  tests across four themed passes: validation & GUI-converter edge cases
  (`BoardSizeValidatorTests`, `ConverterTests`), Kernel solver edge cases
  (`BitmaskSolverConfigTests`, `ProgressReporterTests`), Console runner
  service-registration (`ConsoleServiceRegistrationTests`), and Domain
  `Settings`/`Context` coverage (`SettingsAndContextTests`). Test-only — build
  clean, no production-code changes.
- `migrate/fluentassertions-to-shouldly` — **test-assertion library migration** (PR #33, squash-merged).
  Replaced `FluentAssertions` 8.10.0 with `Shouldly` 4.3.0 to drop the commercial-license
  dependency, converting every assertion call site across the three test projects
  (`x.Should().Be(y)` → `x.ShouldBe(y)`, `Should.Throw<T>(...)`, `ShouldHaveSingleItem()`,
  `.Count().ShouldBe(n)`, etc.). Test-only — 535/535 tests unchanged, build clean.
- `fix/gui-issues` — **GUI layout consolidation** (PR #31, squash-merged). Standardized all
  WPF view names to a suffix-free, role-based scheme (`InputPanel`, `SolutionSummaryPanel`,
  `SimulationPanel`, `ChessboardView`, `SelectedSolutionBar`, `SolutionListPanel`); no
  `UserControl` suffix remains. Optimized the master layout (window default 1200px → 1105px,
  min 820px → 745px; ~40px vertical spacing reclaimed; 120px right-aligned controls; `Viewbox`
  + fixed 1195px design canvas) and tokenized the last spacing literals (added `ButtonInlineMargin`,
  applied the previously unused `FieldRowMargin`) for 100% spacing-token utilization. Produced
  `docs/GUI-LAYOUT-AUDIT-REPORT.md` (layout health 9.7/10). Layout/naming only — 535/535 tests
  unchanged, no production solver-code changes.
- `perf/all-mode-iterative-search-bounds-elision` — "`Span<Frame>.get_Item`
  bounds-check elision in iterative `Search`" candidate (Step 2.4 of the perf
  execution queue, seeded from the Step 2.3 kill-check secondary discovery) closed as
  the **sixth profile-first negative finding in a row** (docs-only branch, no
  production-code changes shipped). Opened off freshly-merged `main` (post-PR #23,
  `f1552ac`) to *decide* whether replacing `stack[row - startRow]` reads/writes in
  `BitboardNQueenSolver.Search` with the canonical RyuJIT bounds-elision pattern
  (`MemoryMarshal.GetReference(stack)` + `Unsafe.Add(ref head, row - startRow)`)
  would clear the > 1 % wall-clock gate at N = 18. Calibrated prior **~50–70 %
  positive** because the Step 2.3 profile had surfaced `Span<Frame>.get_Item` at
  **66.36 % Self** — the largest single-function Self attribution ever documented on
  this code path. Branch baseline (`option-A-all-mode-baseline.md`) re-established
  same-session at N = 16 = 139.7 ms ±0.40 %, N = 18 = 7,115.5 ms ±1.01 %. **Variant A
  was implemented and measured** (~3 source lines: `using
  System.Runtime.InteropServices;` + the `MemoryMarshal.GetReference` ref + two
  `Unsafe.Add` rewrites). Oracle gate cleared cleanly: 535 / 535 tests green
  including the 28 parity theories
  `BitboardNQueenSolverTests.CountSolutions_{Parallel,Sequential}_MatchesRecursive(n:
  1..14)`. Same-session post-Variant-A: N = 18 = 7,071.1 ms ±0.47 % (Δ −0.62 %, post
  CI [7,037.90, 7,104.30] ms overlapping baseline CI [7,043.89, 7,187.11] ms by
  60.41 ms — fails both the > 1 % gate and the non-overlapping-CI gate); N = 16 =
  140.3 ms (Δ +0.43 %, within noise, non-regression OK). The point-estimate gain at
  N = 18 (−44 ms) is **smaller than the baseline run's own 99.9 % CI half-width**
  (±71.6 ms) — cannot be distinguished from run-to-run noise. **Forensic disassembly
  via `DOTNET_JitDisasm=Search`** confirmed both forms emitted as predicted: baseline
  has two `cmp idx, length / jae G_M000_IG20` → `call CORINFO_HELP_RNGCHKFAIL`
  sequences (one per stack access); Variant A emits zero, total `Search` body
  shrinks 410 → 383 bytes (−27 bytes, −6.6 %), `RNGCHKFAIL` cold-path block
  eliminated. **The bounds checks were real and Variant A successfully removed both
  — yet the wall-clock didn't move statistically.** Structural lesson on this
  microarchitecture (Intel i7-14700K, X64 RyuJIT AVX2): the `cmp/jae` bounds-check
  pair is essentially free at runtime despite costing instruction bytes —
  correctly-predicted never-taken branch + front-end µop fusion + execution-port-
  parallel issue with the surrounding 4×qword frame loads. The 66.36 % Self the
  profiler attributed to `Span<Frame>.get_Item` was the **frame-load itself** (four
  `qword ptr` reads from stackalloc memory), not the bounds check; line-attribution
  folded the load and the elidable check into the same symbol. **Most informative of
  the six negatives on this code path.** Candidate-evaluation bar permanently raised:
  future candidates on `BitboardNQueenSolver.Search` now require either
  `[DisassemblyDiagnoser]` / `DOTNET_JitDisasm` evidence of *dynamic* cost
  difference, not symbol-level Self alone, or µarch reasoning explaining critical-
  path latency reduction rather than instruction-count reduction. Production code
  reverted to its pre-experiment state on this branch (matches `main` at `f1552ac`).
  No production-code changes ship; no new benchmark (the existing
  `AllCountOnlyParallelScalingBenchmark` and
  `AllCountOnlyRecursiveVsIterativeBenchmark` from PR #15 / PR #20 served as the
  permanent regression guards). Branch baseline + the two JIT-disasm captures stay
  in tree under `NQueen.Benchmarking/BenchmarkDotNet.Artifacts/results/` (gitignored)
  as archived evidence. 535 / 535 tests stay green. Branch ships docs-only.
- `perf/all-mode-mrv-heuristic` — "MRV (Minimum Remaining Values) heuristic for
  next-column branch ordering" candidate (from `Backlog → Larger wins, scoped risk`;
  Step 2.3 of the execution queue) closed as the **fifth profile-first negative finding
  in a row** (docs-only branch, no production-code changes). Opened off freshly-merged
  `main` (post-PR #22, `d4b26cc`) to *decide* whether the iterative
  `BitboardNQueenSolver.Search` should pick the next column whose
  `available = ~(cols | d1 | d2) & mask` has the fewest set bits — classical CSP
  fail-fast — rather than walking columns 0..N-1 in fixed order. Two structural shapes
  on the table: Variant A (column reorder fixed at root, cheap per-iteration), Variant B
  (dynamic per-level recompute). Branch baseline
  `branch-baseline-all-mode-mrv-heuristic.md` re-established at N = 16 = 140.4 ms
  ±0.66 %, N = 18 = 7,043.0 ms ±0.44 % (both within ±1 % of the post-PR #20 iterative
  reference; the prior session's environmental-regression suspicion confirmed an
  artifact, not a code regression). **The kill signal arrived from line-level CPU
  attribution before any production change** via `profile_unit_test` against
  `HalfBoardFlagAllModeTests.CountOnly_AllMode_FlagOn_MatchesExpected(n: 16)` — the
  production All-mode count-only dispatch end-to-end. Function-level rollup:
  `BitboardNQueenSolver.Search` body 91.84 % Total / **25.48 % Self** combined across
  all eight inline ops in the loop body (the `if (available == 0)` backtrack pop, LSB
  extraction, bit-clear, leaf-shortcut, frame push, diagonal-shift descend block,
  `row++`, and the per-row `available = ~(cols | d1 | d2) & mask` line MRV would
  manipulate); `Span<Frame>.get_Item(int)` at **66.36 % Self** [HOT]. Eight inline ops
  sharing 25.48 % Self gives a per-op average around 3.2 % at most, with a heavily
  uneven actual distribution — and even on the most generous read, **no single inline
  op including the `available = …` line plausibly clears 2–3 % Self attributable
  specifically to it**. The line folds into the bit-scan loop's per-iteration Self
  exactly the way the diagonal shifts `(d1|bit)<<1` and `(d2|bit)>>1` did on
  `perf/cached-diagonal-shifts` (PR #16) — the failure mode the kill criterion was
  written to detect. Beyond line attribution, the dominant cost (`Span<Frame>.get_Item`
  at 66.36 % Self, **2.6× the entire `Search` body's combined Self**) is cleanly
  outside MRV's lever entirely: MRV changes which column is branched next but does not
  reduce frames pushed onto the stack, and would *add* per-level popcount work onto
  `Search`'s body — `(N - d)` popcount calls plus a min-reduction at depth `d`,
  4–8 popcounts per descent at N = 16 — each touching state that would otherwise stay
  in registers. Pattern reasserts: positives on this path require either *removing a
  per-leaf operation entirely* (PR #20's leaf-shortcut) or *re-targeting a structural
  inefficiency off the hot path* (PR #15's chunk-of-1 partitioner moved tail-imbalance
  work *off* `Search`); adding work *on* the hot path — even with plausible pruning
  upside — has now failed twice in identical fashion (this branch and PR #16).
  **Secondary discovery (deliberately out of scope but recorded for the perf backlog):**
  `Span<Frame>.get_Item` at 66.36 % Self is the **largest single-function Self
  attribution ever documented on this code path** — for comparison the strongest prior
  signal was `BitOperations.TrailingZeroCount` at 5.17 % Self on
  `perf/cached-diagonal-shifts`. Seeds Step 2.4 (`Span<Frame>.get_Item` bounds-check
  elision) as the next active perf candidate; full brief in *Next session — start
  here*. No production-code changes; no new benchmark (the existing
  `AllCountOnlyParallelScalingBenchmark` and `AllCountOnlyRecursiveVsIterativeBenchmark`
  from PR #15 / PR #20 already serve as permanent regression guards). Branch baseline
  doc and kill-check evidence doc both stay in tree under
  `NQueen.Benchmarking/BenchmarkDotNet.Artifacts/results/` (gitignored) as archived
  evidence. 535 / 535 tests stay green. Branch ships docs-only.
- `perf/all-mode-iterative-core` (PR #20, squash `9352187`) — "Iterative core for All
  mode" candidate (from `Backlog → Larger wins, scoped risk`) shipped as the **first
  positive profile-driven finding after four consecutive negatives** (production-changing
  branch). Opened off freshly-merged `main` (post-PR #19, `0582c13`) to *measure*
  whether porting `BitboardNQueenSolver.Search` from the recursive bit-mask DFS to an
  allocation-free iterative form (modelled on `BitmaskSearchEngine.MainLoopCountOnly`'s
  pattern) would clear the ±1 % wall-clock decision gate at N = 18.
  `branch-baseline-all-mode-iterative-core.md` on `3cd7162`: `AllCountOnlyParallelScalingBenchmark`
  N = 16 ≈ 147.2 ms ±0.6 %, N = 18 ≈ 7,359.4 ms ±1.02 %. New A/B harness
  `AllCountOnlyRecursiveVsIterativeBenchmark` (both cells in the same 3-warmup /
  15-iteration job, recursive `Baseline = true` so BDN reports the iterative ratio
  directly): **N = 16 = 143.8 → 139.3 ms (-3.1 %, ratio 0.97)**, CIs 99.9 % [142.6, 145.0]
  vs [138.5, 140.1] non-overlapping by 2.5 ms; **N = 18 = 7,314.9 → 7,098.5 ms (-3.0 %,
  ratio 0.97)**, CIs 99.9 % [7,258.2, 7,371.6] vs [7,075.0, 7,122.0] non-overlapping by
  136.2 ms. All three decision gates clear: (1) oracle parity via 20 new parity tests at
  N ∈ [1, 14] across both `parallel: true` and `parallel: false`; (2) > 1 % wall-clock
  improvement at N = 18 with non-overlapping CIs; (3) non-regression at N = 16 — in fact
  a 3.1 % improvement. The iterative form replaces the recursive call stack with
  `Span<Frame> stack = stackalloc Frame[n - startRow]` (max 32 × 32 B = 1 KB on the stack,
  comfortably below default thread-stack reservations) and adds a leaf-shortcut
  (`if (row + 1 == n) { count++; continue; }`) that skips the frame push for terminal
  rows. Plausible structural reason for the win: the contiguous Span keeps the working
  set L1/L2-friendly versus RyuJIT's recursive frame, and the leaf-shortcut saves one
  frame push / pop per leaf solution — at N = 18 (~91 G nodes after half-board reduction)
  that's a meaningful amortised reduction. Production swap implemented as a **rename**:
  iterative `SearchIterative` → `Search` (production hot path under its original name),
  recursive `Search` → `SearchRecursive` (kept `internal` so the new A/B benchmark and
  the parity tests can reach it via `InternalsVisibleTo NQueen.Benchmarking` +
  `NQueen.UnitTests`). All four production call sites of `CountSolutions` were
  untouched. The new `AllCountOnlyRecursiveVsIterativeBenchmark` + `CountSolutionsRecursive`
  internal mirror stay as permanent regression guards: any future change that
  re-introduces recursion (or otherwise inverts the ratio) shows up here against the
  in-tree reference baseline. 535 / 535 tests green across `NQueen.UnitTests` +
  `NQueen.ViewModelTests`. Files changed: `NQueen.Kernel/Solvers/BitboardNQueenSolver.cs`
  (the rename + iterative `Search` body + `Frame` record-struct + internal
  `CountSolutionsRecursive` mirror), `NQueen.Kernel/NQueen.Kernel.csproj` (added
  `InternalsVisibleTo NQueen.Benchmarking`), `NQueen.Benchmarking/AllModeBenchmarks.cs`
  (new `AllCountOnlyRecursiveVsIterativeBenchmark`),
  `NQueen.UnitTests/Tests/Kernel/BitboardNQueenSolverTests.cs` (the +20 new parity-test
  theories).
- `perf/all-mode-symmetry-reduction` (PR #19) — "Symmetry reduction in All count-only path"
  candidate (from `Backlog → Larger wins, scoped risk`) closed as the **fourth
  profile-first negative finding in a row** (docs-only branch, no production-code
  changes). Opened off freshly-merged `main` (post-PR #18, `7d07a69`) to *decide*
  whether the remaining D4 factor of up to 4× — beyond the existing half-board
  reflection captured by `BitboardNQueenSolver.CountSolutions` (`row0 ∈ [0, N/2)` +
  `count *= 2`) — could be extracted via a port of the reflection-only forward-prefix
  prune `SearchHelpers.ShouldPrunePrefixFull` from the Unique path ("Experiment A1").
  Branch baseline cross-checked on two existing harnesses on `7d07a69`:
  `AllCountOnlyN18Benchmark` N = 18 ≈ 7,403 ms ±0.67 %, and
  `AllCountOnlyParallelScalingBenchmark` N = 16 ≈ 148.1 ms ±0.78 %, N = 18 ≈ 7,358.8 ms
  ±0.77 % (cross-benchmark agreement at N = 18: 0.6 % apart). **The kill signal arrived
  from code reading before any production change**: `SearchHelpers.ShouldPrunePrefixFull`
  (`SearchHelpers.cs:73-84`) walks `for i in [0..depth]: if rows[i] > N-1-rows[i] return
  true; if rows[i] < N-1-rows[i] break`. The existing All count-only path already
  restricts row 0 to the top half (`BitboardNQueenSolver.cs:80`, `for (int row0 = 0;
  row0 < half; row0++)`); for any `row0 ∈ [0, N/2)` on **even N**, `row0 < N-1-row0`
  strictly — so the prune's loop hits `break` at `i = 0` and returns `false` for every
  node in the tree. The benchmark targets are N = 16 and N = 18 — both even — so the
  port would fire **zero times** at the measured sizes, adding per-node overhead for
  zero pruning benefit and guaranteeing regression. The structural argument closes the
  entire candidate, not just Experiment A1: the half-board restriction already captures
  the maximal subgroup of the row-reflection prune on even N; the remaining D4 factor
  of up to 4× lives in the rotation symmetries (rot90, rot180, rot270), which are
  **not column-preserving** and therefore not amenable to forward-prefix pruning at all
  — they require leaf-level canonical-form checking, which on a path that runs at
  99.99 % Self CPU on register-tight bit-mask operations (per the PR #17 trace evidence)
  is pure overhead. A quarter-board fundamental-domain enumeration with closed-form
  orbit weighting (Option B) would have bounded upside (≈25-40 % wall-clock at best),
  non-trivial implementation (≈200-300 lines + extensive correctness validation against
  the N ≤ 18 oracle), and ≈75 % prior probability of becoming the negative finding
  regardless given the three preceding negatives — not pursued. No production-code
  changes; no new measurement artifact (the existing `AllCountOnlyN18Benchmark` and
  `AllCountOnlyParallelScalingBenchmark` from PR #15 already serve as permanent
  regression guards for this code path). Branch ships docs-only.
- `perf/all-mode-arraypool` (PR #17, squash `b0fcb4c`) — `ArrayPool<T>` for column /
  diagonal / row stacks on the All-mode materialize path (from `Backlog → Larger wins,
  scoped risk`) closed as the **third profile-first negative finding in a row**
  (docs-only branch, no production-code changes). Opened off freshly-merged `main`
  (post-PR #16) to decide whether pooling the per-call `int[]` / `Frame[]` buffers in
  `BitmaskSearchEngine.CreateState` and the per-solution `int[]` copies in
  `BitmaskSolver.All.cs` via `ArrayPool<T>.Shared` would reduce GC pressure at N ≥ 18.
  N = 14 unit-test MEMORY trace (`profile_unit_test` against
  `AllMode_Materialize_N14_RoutesThroughTwoPhasePath`) had the top-3 allocation types
  dominated by xUnit reflection plumbing (`System.String`, `CustomAttributeType`,
  `CustomAttributeNamedParameter`) with no user-code types in the top hits; (2) running
  the existing `AllModeVariantsBenchmark.All_Sequential_Materialize` in MEMORY mode
  returned timing-only output (the class lacks `[MemoryDiagnoser]`); (3) a new
  purpose-built `AllModeMaterializeAllocationBenchmark` with `[MemoryDiagnoser]` and
  `[Params(15, 18)]` likewise emitted no allocation columns (per-op allocations below
  BenchmarkDotNet's reporting threshold), AND the supplementary CPU trace pinned
  **99.99 % Self on `BitboardNQueenSolver.Search`** — the explicitly allocation-free
  static DFS that phase 2 of `CollectAllSamplesAndCountParallel` calls. Source
  inspection confirmed `BitboardNQueenSolver.Search` takes only `ulong`/`int` arguments
  with zero `new` operators in the recursion (the `// Allocation-free hot path` comment
  is accurate). The decision gate (allocation hotspot must surface AND wall-clock A/B
  must clear ±1 % at N = 18 → ship; otherwise abandon) returned the negative branch.
  The phase-1 sample DFS (`CollectAllSampleSolutionsDFS`) does allocate a single
  `int[N]` per call and `int[N]` per solution copy at N > 25, but terminates within
  milliseconds (capped at `MaxDisplayedCount` samples) and is invisible against the
  99.99 % Self of `Search`. The new `AllModeMaterializeAllocationBenchmark` stays as a
  permanent regression guard for the All-mode materialize allocation surface,
  irrespective of the experiment's outcome. Branch ships docs-only.
- `perf/cached-diagonal-shifts` (PR #16) — Candidate queue #2 closed as a profile-first
  negative finding (docs-only branch, no production-code changes). Opened off
  freshly-merged `main` (post-PR #15) to decide whether `(d1|bit)<<1` / `(d2|bit)>>1` in
  `CountCanonicalDFS` (`BitmaskSolver.CountUnique.cs:207`) should be replaced with a
  per-row cached shifted-mask table.
  N = 16 ≈ 195.7 ms ±0.63 %, N = 17 ≈ 1,416.3 ms ±0.53 %. Line-level CPU attribution via
  `profile_unit_test` against
  `BitmaskSolverCountUniqueTests.CountUniqueAdaptive_PreservesPruningFlags(n: 16, …)`:
  **91.78 % Total inside the `Parallel.ForEach` body → recursive `CountCanonicalDFS`**,
  with per-frame Self% peaking at 14.66 % (col 5), 13.85 % (col 6), 12.05 % (col 7). The
  only non-trivial leaf was `BitOperations.TrailingZeroCount` at 5.17 % Self. **The
  diagonal shifts did not surface as a separate sample band** — they fold into the
  bit-scan loop's per-frame Self alongside `avail ^= bit`, `rows[col] = r`, and the
  prune-gate branch. Decision gate (≥ 2–3 % Self attributable specifically to the shifts
  → write the cache; < 1 % or folded → abandon) returned the negative branch. The
  skeptical prior in the original Candidate queue #2 entry is now empirically confirmed:
  because `bit = avail & -avail` is recomputed and unique per iteration, a per-iteration
  "cache" can only rename the two ALU ops, not amortise them. Branch ships docs-only.
- Unique-mode parallel count-only partitioner swap (`perf/all-work-stealing`, same commit
  as the All-mode entry below): apply the identical chunk-of-1
  `Partitioner.Create(items, NoBuffering)` swap to the depth-2 dispatch in
  `BitmaskSolver.CountUniqueFastHalfBoard` (`BitmaskSolver.CountUnique.cs:90`). A/B under
  `UniqueFastHalfBoardEvenOddBenchmark` (full job, 3 warmups / 15 iterations): N = 16
  -21.3 % (248.9 -> 195.8 ms), N = 17 -31.1 % (2,059.2 -> 1,419.5 ms), CIs non-overlapping at
  both Ns. The N = 17 delta is in fact *larger* than the All-mode N = 18 delta because
  fewer total items relative to 28 logical cores makes the static-partitioner imbalance
  worse to start with. 513 / 513 tests green across `NQueen.UnitTests` + `NQueen.ViewModelTests`.
  Code change: ~3 lines + a comment in `BitmaskSolver.CountUnique.cs`. The companion
  engine-path `Parallel.ForEach` in `BitmaskParallelEngine.Unique.cs` is deliberately
  untouched (only reachable for N < 16 count-only or for materialize/visualize paths).
- All-mode parallel count-only partitioner swap (`perf/all-work-stealing`): wrap the
  existing depth-2 work-item array in `Partitioner.Create(items, NoBuffering)` inside
  `BitboardNQueenSolver.CountSolutions` so each worker pulls one item at a time instead of
  the default static range partitioning. Per-item cost spans orders of magnitude (centre-row
  first queens vs edge-row), so the dynamic dispatcher recovers tail-imbalance idle time.
  A/B under new `AllCountOnlyParallelScalingBenchmark` (full job, 3 warmups / 15
  iterations): N = 16 -17.0 % (182.0 -> 151.0 ms), N = 18 -24.1 % (9.74 -> 7.39 s), CIs
  non-overlapping at both Ns. Throughput at N = 18 on 28 logical cores: ~68 M -> ~90 M
  solutions/sec. 424 / 424 unit tests green; Unique-mode regression-guard benchmark
  unaffected (Unique path is untouched). Code change: ~5 lines + a comment in
  `BitboardNQueenSolver.cs` plus the new benchmark harness in `AllModeBenchmarks.cs`.
- Event migration (`refactor/event-migration`, PR #13, squash `f75c5ea`): replaced the
  `BitmaskSolver` `event` surface (`QueenPlaced` / `SolutionFound` / `ProgressValueChanged` +
  `SetSimulationToken` + `IsSolverCanceled`) with per-call push sinks on `SimulationContext` —
  `IProgress<ProgressInfo>` (progress), `IProgress<SolutionFoundInfo>` (solutions, synchronous
  via `SynchronousProgress<T>`), `ChannelWriter<QueenPlacedInfo>` (animation, conflating
  bounded channel with `DropOldest`), and a real `CancellationToken`. Stages 0–6 + the §1a
  pre-work leak audit (preventive finding, no live leak) + the Stage 4 follow-up Visualize
  bug fixes (build-up-halt, All-mode-no-animate, list-selection-wrong-board) + the
  `EnumerateAllVisualizeAdaptive`/`EnumerateUniqueVisualizeAdaptive` consolidation into a
  single `EnumerateVisualizeAdaptive(bool isUnique)` + the post-migration docs sweep all
  ship in this PR. Net diff +900 / -447 across 44 files.
- GUI cleanup (`refactor/gui`): appearance-neutral XAML magic-constant purge — every literal
  colour and caption `FontSize` across the seven view XAMLs routed through new `AppStyles.xaml`
  brushes (`SurfaceBrush`, `TextPrimaryBrush`, `TextMutedBrush`, `TextSubtleBrush`,
  `SelectionForegroundBrush`, error trio) and a `CaptionFontSize` token; plus a dead-code purge
  (5 unused converter/utility types, the build-excluded `Messaging/` + `MessagePruning/` folders,
  the dead `App.xaml` converter resource, and the unused `PanelStackGap` token).
- GUI refactor (`refactor/gui`): `MainWindow` wrapped in a `Viewbox` for a user-resizable,
  uniformly-scaling window (chessboard stays square); monitor-fit `user32` P/Invoke removed
  (code-behind 227 → ~107 lines); Per-Monitor V2 DPI awareness added via new `app.manifest`;
  4px-grid spacing-token system in `AppStyles.xaml`; solution-list "height jump" and Simulate
  "phantom resize" fixes; control column narrowed 400 → 300 with panel value columns switched
  to `Auto`. (Merged to `main` via PR #10, squash `8f41b7a`.)
- Kernel performance: `TZCNT` intrinsic, `SearchState` struct, `EnsureMinThreads` one-shot guard.
- Kernel performance: depth-2 work-item parallelisation of `CountUniqueFastHalfBoard`
  (~180 fine-grained (col-0, col-1) items at N = 20 vs ~10 coarse root-row ranges),
  giving 1.4–1.65× wall-clock on N = 16–18 with provably identical counts.
- Kernel correctness: two-phase `EnumerateUniqueVisualizeAdaptive` (~2× fewer nodes for Unique Visualize).
- Kernel correctness: fixed a Unique-mode count under-report at N >= 16
  (`CountUniqueFastHalfBoard` returned 692 857 instead of 1 846 955 at N = 16); the
  shared forward-prefix prune `ShouldPrunePrefixFull` is now reflection-only after
  removing an unsound rotate-180 minimality test.
- Kernel correctness: fixed `GenerateConstructiveSolution` emitting invalid placements
  for `n % 6 ∈ {2, 3}` (e.g. N = 15, 20 placed two queens on a shared anti-diagonal);
  rewritten to the canonical `n mod 6` closed-form construction.
- Kernel refactor: `BitmaskSolver.cs` further split into `BitmaskSolver.CountUnique.cs` and `BitmaskSolver.Materialize.cs` (710 → 268 lines in the root file).
- Test coverage: dedicated tests for `BitmaskSolver.CountUnique.cs` (14 tests),
  `BitmaskSolver.Single.cs` (17 tests), `BitmaskSolver.All.cs` (17 tests —
  12 declarations + 5 Theory expansions), `BitmaskSolver.Unique.cs`
  (15 tests — 11 declarations + 4 Theory expansions), and
  `BitmaskSolver.Materialize.cs` (7 tests — 5 declarations + 2 Theory expansions).
- GUI: `MainWindow.xaml` clipping fix; `ListOfSolutionsUserControl.xaml` height cap.
- Console: solver config aligned with GUI (pruning on, adaptive depth, half-board for All ≥ 15).
- Benchmarks: 14 files consolidated to 7; new `ConsolePruningImpactBenchmarks`.
- Docs: `README.md` rewritten from a placeholder into a full project overview.

---

## Test Organization & Trait Convention

Tests are organized by **behavior**, not by the production file they happen to
exercise. Each `Tests/` subfolder is a behavior area and its name matches the
file-scoped namespace (`NQueen.<Project>.Tests.<Folder>`).

**Folder taxonomy**

| Project | Folder | Contains |
|---|---|---|
| `NQueen.UnitTests` | `Solver/` | Direct `BitmaskSolver` / `BitboardNQueenSolver` behavior (all modes, config, parallel consistency, invariants) |
| `NQueen.UnitTests` | `Counts/` | Solution-count correctness across board sizes (small, large, high-board) |
| `NQueen.UnitTests` | `Symmetry/` | Symmetry pruning, canonicalization, `Memory<int>` comparers |
| `NQueen.UnitTests` | `Domain/` | Pure domain types (settings, context, models, formatter, utilities) |
| `NQueen.UnitTests` | `Shared/` | Cross-cutting helpers (parsing, numerics) |
| `NQueen.UnitTests` | `Registration/` | DI / service-registration (Console runner) |
| `NQueen.ViewModelTests` | `Main/`, `Commands/`, `Converters/`, `Validation/`, `Services/`, `Solver/` | MVVM front-end behavior |

**Trait axes** — two orthogonal `[Trait]` axes, applied at class level:

- `Category` (behavior): `Solver`, `Counts`, `Symmetry`, `Domain`, `Shared`,
  `Registration`, `ViewModel`, `Validation`, `Converters`.
- `Speed` (cost): omit for fast tests (the default inner-loop set); `Slow` for
  multi-second enumerations; `Heavy` for env-gated exhaustive runs.

`SkipInCI` is retained as an independent gate on tests that must not run in CI.

**Filtering examples**

```
dotnet test --filter "Speed!=Slow&Speed!=Heavy&SkipInCI!=true"   # fast CI subset
dotnet test --filter "Category=Solver"                           # one behavior area
```

Rule: reorganizing or renaming test files must **never** change the test count —
move/rename files and update namespaces, but do not delete or merge away any
`[Fact]`/`[Theory]`/`[InlineData]`/`[MemberData]` case.

---

## Active Track — Kernel Test Coverage

Goal: bring every `BitmaskSolver.*.cs` partial up to a dedicated test class so future
refactors don't silently regress branch coverage. Each entry below is one PR-sized
unit of work.

| Partial file | Dedicated test class | Status | Baseline line / branch coverage |
|---|---|---|---|
| `BitmaskSolver.cs` (root) | covered indirectly by existing suite | n/a | 23.16 % / 16.50 % |
| `BitmaskSolver.Single.cs` | `BitmaskSolverSingleModeTests` (17 tests) | **shipped** | 40.90 % / 39.68 % |
| `BitmaskSolver.CountUnique.cs` | `BitmaskSolverCountUniqueTests` (14 tests) | **shipped** | (not instrumented separately) † |
| `BitmaskSolver.All.cs` | `BitmaskSolverAllModeTests` (17 tests) | **shipped** | 53.27 % / 31.66 % |
| `BitmaskSolver.Unique.cs` | `BitmaskSolverUniqueTests` (15 tests) | **shipped** | 37.33 % / 31.57 % |
| `BitmaskSolver.Materialize.cs` | `BitmaskSolverMaterializeTests` (7 tests) | **shipped** | (not instrumented separately) † |

† `CountUnique.cs` and `Materialize.cs` are not reported separately by coverlet —
their methods may be inlined or merged into other compilation units during instrumentation.
The dedicated test classes exist and execute successfully (14 and 7 tests respectively).

Every `BitmaskSolver.*.cs` partial now has a dedicated test class — the track is
complete. Coverage refreshed 2026-10-02: Kernel 93.5 % line / 83.1 % branch (overall 88.0 % / 76.0 %; see Current State).

---

## Next Track — GUI Coverage (complete)

Phase 2 shipped (`test/gui-coverage-phase2`): `VisualizationTimerTests` run Visualize on the
`WpfTestHost` dispatcher so the `DispatcherTimer` drain/render path ticks. GUI 83.7 / 65.4 % ->
**91.2 / 75.4 %**; `MainViewModel` 81.8 -> 90.8 %. `App` host wiring left uncovered (an
`[ExcludeFromCodeCoverage]` attempt had no effect on MTP coverage and was dropped).

Phase 1 shipped (PR #67): DI, view smoke, WpfDispatcher, SaveFileDialog seam, MainWindow smoke.
Measured 2026-10-06: GUI 71.7 / 59.4 % -> **83.7 / 65.4 %** line / branch. Views, `WpfDispatcher`,
`SaveFileDialogService`, DI extensions now 100 %. Phase 2 (new branch): `MainViewModel` 81.7 %,
`SquareViewModel` 84.6 %, `MainWindow` 86.2 % branches; decide on `App` (53.8 %) exclusion.

Goal: lift `NQueen.GUI` from 71.7 % line / 59.4 % branch to >= 85 % / 75 % without
UI-automation flakiness. Uncovered today: `App.xaml.cs`, `MainWindow.xaml.cs` (115 lines),
six thin `*.xaml.cs` views, `WpfDispatcher`, `SaveFileDialogService`,
`GuiServiceCollectionExtensions`, plus `MainViewModel` (78.6 %) / `SquareViewModel` (76.9 %)
branches. One branch (`test/gui-coverage`), one PR.

1. **DI registration tests** — `GuiServiceCollectionExtensions`: resolve every registered
   service/ViewModel from a built provider (pure, no WPF thread).
2. **STA view smoke tests** — xUnit STA helper that instantiates each view/`MainWindow`
   with its DataContext (no `Show()`), asserting `InitializeComponent` and bindings load.
3. **`WpfDispatcher` tests** — run on an STA thread with a `Dispatcher`; verify
   `Invoke`/`BeginInvoke` marshal and execute.
4. **`SaveFileDialogService` seam** — extract the `SaveFileDialog` call behind a small
   factory so the service is testable without showing a dialog; test accept/cancel paths.
5. **`MainWindow.xaml.cs` logic** — move non-trivial code-behind into the ViewModel or a
   helper where possible; test remaining handlers through the STA harness.
6. **ViewModel branch gaps** — target the uncovered `MainViewModel`/`SquareViewModel`
   branches reported by `reportgenerator` (error paths, mode/size edge cases).
7. **Measure and record** — rerun coverage, update the Current State row and `CHANGELOG.md`.

Out of scope: pixel/visual tests and FlaUI/WinAppDriver automation (flaky on CI).
`App.xaml.cs` startup may stay excluded via `[ExcludeFromCodeCoverage]` if it only wires the host.

Follow-up resolved: the `BitmaskParallelEngine.RunUnique` N>=18 `IdentityPrefixMinimal` prune
path was unreachable (only caller uses N < 8) and returned 0 when forced on at N=8/10/12, so it
was removed instead of covered.

---

## Backlog — Kernel Performance

Consolidated from `docs/ignored/Archive/Code Analysis - 02-02.2026.txt` and
`docs/ignored/Archive/Potential All Mode Improvements.txt`. Items are listed roughly by
effort × expected impact.

### Small wins, low risk

- _(none currently — the Unique-mode count throttle previously listed here was for
  the deleted `IsSolverCanceled` field; the equivalent throttle on the cancellation-token
  poll is already in place: the `(col & 0xF) == 0` gate on `IsCancellationRequested` in
  `BitmaskSolver.CountUnique.cs::CountCanonicalDFS` keeps the read off the hottest path.)_

### Larger wins, scoped risk

> _All three original Candidate-queue items are resolved (**Depth-based work-stealing
> queue (All mode)** shipped on `perf/all-work-stealing` / PR #15; both **Iterative core
> for the Unique hot path** and **Cached shifted diagonal masks** abandoned as
> profile-first negative findings). The cross-listed **`ArrayPool<T>` for column /
> diagonal / row stacks** is likewise resolved (abandoned on `perf/all-mode-arraypool`
> as the third profile-first negative finding in a row). The list-level
> **Symmetry reduction in All count-only path** is also resolved (abandoned on
> `perf/all-mode-symmetry-reduction` as the fourth profile-first negative finding;
> structural argument from code reading — see *Recently shipped* and
> `CHANGELOG.md [Unreleased] → Docs`). The **MRV heuristic** is also resolved
> (abandoned on `perf/all-mode-mrv-heuristic` as the fifth profile-first negative
> finding; line-level evidence — see *Recently shipped*). The list below is the wider
> perf inventory for the next picker._

- ~~**`Span<Frame>.get_Item` bounds-check elision in iterative `Search`**~~ _Abandoned
  2026-06-15 on `perf/all-mode-iterative-search-bounds-elision` — see *Recently shipped*
  and the `[Unreleased] → Docs` CHANGELOG entry for the disassembly + same-session
  measurement evidence. Variant A (`MemoryMarshal.GetReference(stack)` + `Unsafe.Add(ref
  head, row - startRow)`) successfully removed both bounds-check sequences (`Search`
  body 410 → 383 bytes, `CORINFO_HELP_RNGCHKFAIL` cold path eliminated, verified via
  `DOTNET_JitDisasm=Search`) but produced no measurable wall-clock movement at N = 18
  (Δ −0.62 %, overlapping 99.9 % CIs) — the `cmp/jae` bounds-check pair is essentially
  free on this microarchitecture due to correctly-predicted never-taken branches +
  front-end µop fusion + execution-port-parallel issue with the surrounding 4×qword
  frame loads. The 66.36 % Self the profiler attributed to `Span<Frame>.get_Item` was
  the frame-load itself, folded into the indexer's symbol by line-attribution. **Sixth
  profile-first negative finding in a row on this code path.** Candidate-evaluation
  bar now permanently requires disassembly or µarch evidence of *dynamic* cost
  difference, not symbol-level Self alone._
- ~~**MRV heuristic** for next-column branch ordering~~ _Abandoned 2026-06-15 on
  `perf/all-mode-mrv-heuristic` — see *Recently shipped* and the `[Unreleased] → Docs`
  CHANGELOG entry for the line-level CPU attribution evidence. The per-row
  `available = ~(cols | d1 | d2) & mask` line did not surface as its own ≥ 2–3 % Self
  band (folded into the iterative `Search` body's combined 25.48 % Self across all
  eight inline ops, identical pattern to the cached-diagonal-shifts negative on
  PR #16); MRV would add per-level popcount work onto an already-small bit-mask body
  while leaving the dominant 66.36 % `Span<Frame>.get_Item` cost untouched. Fifth
  profile-first negative finding in a row on this code path._
- ~~**Symmetry reduction in All count-only path** beyond the existing half-board
  restriction (enumerate fundamental representatives and expand by symmetry factor).~~
  _Abandoned 2026-06-12 on `perf/all-mode-symmetry-reduction` — see *Recently shipped*
  and the `[Unreleased] → Docs` CHANGELOG entry for the structural argument. The
  half-board restriction `row0 ∈ [0, N/2)` on even N already exhausts the row-reflection
  prune (`ShouldPrunePrefixFull`'s loop breaks at `i = 0` for every node at the
  benchmark sizes N = 16 / 18); the remaining D4 factor of up to 4× lives in rotation
  symmetries that are not column-preserving and require leaf-level canonical-form
  checking — pure overhead on a 99.99 %-Self register-tight path._
- ~~**`ArrayPool<T>`** for column / diagonal / row stacks to reduce GC pressure at N ≥ 18.~~
  _Abandoned 2026-06-11 on `perf/all-mode-arraypool` — see *Recently shipped* and the
  `[Unreleased] → Docs` CHANGELOG entry for the three-measurement trace evidence. The
  All-mode materialize hot path is `BitboardNQueenSolver.Search`, an explicitly
  allocation-free static DFS (99.99 % Self in the supplementary CPU trace); the
  `int[]` / `Frame[]` candidates for pooling are reached only on a millisecond-scale
  phase-1 sample DFS that is invisible against `Search`._
- ~~**Iterative core for All mode** — port Unique's allocation-free iterative DFS.~~
  _Shipped 2026-06-09 on `perf/all-mode-iterative-core` — see *Recently shipped* and the
  `[Unreleased] → Performance` CHANGELOG entry. **First positive profile-driven finding
  after four consecutive negatives** (-3.0 % at N = 18, -3.1 % at N = 16, both with
  non-overlapping 99.9 % CIs)._
- ~~**Cached shifted diagonal masks** per row to remove repeated `(d1|bit)<<1` /
  `(d2|bit)>>1` in the hottest loop.~~ _Abandoned 2026-06-10 on `perf/cached-diagonal-shifts`
  — see Candidate queue #2 entry above for trace evidence._

### Investigations
- **GPU offload, first prototype (closed, not pursued).** The earlier ILGPU/CUDA symmetry-class experiment split to depth 7 and used 64-bit diagonals; its Unique counts were correct at N=16–18 but 2.4–3.7x slower than CPU, due to warp divergence and per-thread stack/local-memory costs. An earlier All CountOnly spike at N=14–18 was mostly slower and had incorrect counts. No production dependency was added.
- **GPU All CountOnly follow-up (shipped in #113).** The RTX 4060 counter uses symmetry-reduced corner/side prefixes and weighted symmetry-class leaves. Canonical All counts validate N=4–20. Alternating-order N=20 runs measured 72.74/72.70 s GPU plus 0.14/0.18 s device initialization versus 188.97/193.14 s CPU. Static CPU/GPU task splits were slower than GPU-only at N=18–20. Cancellation is cooperative between batches and device failures are reported. See `NQueen.GpuSpike/README.md` and the `[Unreleased]` changelog.

- ~~**Solver-mode parity performance pass**~~ _Complete (PRs #52–#60): Console and GUI share
  `BitmaskSolverRunConfigurator` -> `BitmaskSolver`; Single/All/Unique/Materialize brought to
  the same evidence-driven standard._
- **New kernel performance work (deferred, low value).** Remaining ideas — a fully iterative
  DFS for the remaining recursive paths and SIMD/vectorized bitboard steps — are expected to
  give **< 10 %**. Per the profile-first rule (six consecutive negative findings above), each
  candidate needs **disassembly or µarch evidence of a dynamic cost difference** before any
  implementation. Only pick up after the GUI coverage track, and only with a fresh
  BenchmarkDotNet baseline + `DOTNET_JitDisasm` capture of the target method.
  _Evidence pass (`perf/unique-disasm-evidence`): Unique CountOnly half-board N=16/17/18 =
  61.3 / 423.7 / 3,013.6 ms (StdDev <0.3 %). x86-64-v3 disasm of `SymmetryClassCounter`
  already uses BMI (`blsr`/`tzcnt`/`andn`); the only residual overhead is bounds checks on
  `_board[y]` in `Backtrack2` and leaf-only `Check()`. SIMD: no lane parallelism in the
  serial bit-scan DFS. Candidate left: `_board` -> `InlineArray`/unchecked refs in
  `Backtrack2` (estimated low single-digit %); iterative DFS not justified._
  _Iterative A/B: explicit-stack `Backtrack2` prototype (tests green) measured 62.4 / 423.2 /
  3,020.0 ms vs recursive 61.3 / 423.7 / 3,013.6 ms - within noise; reverted. Closed as negative._
  _GPU spike (`perf/gpu-spike`, ILGPU 1.5.1 / CUDA, RTX 4060): symmetry-class counter split to
  depth 7 (1.2-4.4 M tasks), iterative per-thread DFS. Counts correct; N=16/17/18 = 225 / 1,134 /
  7,324 ms vs CPU 61 / 424 / 3,014 ms (2.4-3.7x slower). Causes: warp divergence, 64-bit integer
  ops, local-memory stacks. Closed as negative; spike code kept in commit `9a07987` only._
- ~~**Unique CountOnly vs Materialize gap** at N = 17–19 — historical data shows a
  ~5–6× difference. Two-phase split in `EnumerateUniqueVisualizeAdaptive` closed
  part of the gap but there is likely more to find.~~ _Closed 2026-06-17 on
  `investigate/unique-materialize-gap` — fresh baseline measurement at N = 16–19
  (ShortRun, 3 iterations) shows CountOnly/Materialize ratios of 0.99–1.01×
  (within noise). The historical gap was fully eliminated by the two-phase split
  shipped earlier (CHANGELOG.md lines 696–710). No further action required._

---

## Backlog — Code Quality

### Small wins, low risk

- ~~**`.editorconfig` consolidation — delete dead `.editconfig` and merge its rules.**~~
  _Shipped on `chore/editorconfig-consolidation`. See `CHANGELOG.md [Unreleased] → Chore`._

---

## Backlog — CI & Tooling

Non-perf infrastructure work. Items are listed roughly by effort × expected value.

### Small wins, low risk

- ~~**Coverage measurement in CI (GitHub Actions).**~~ _Shipped on `ci/coverage-badge-ratchet`.
  `codecov/codecov-action@v5` upload wired into the existing non-blocking `coverage` job;
  `.github/codecov.yml` added with no-regression ratchet (`target: auto`, 1 % threshold)
  and informational patch gate. Badge added to `README.md`. One manual step after merge:
  add `CODECOV_TOKEN` to repo Actions secrets. See `CHANGELOG.md [Unreleased] → CI`._

### Platform upgrades

- **Move BenchmarkDotNet to a stable .NET 11-compatible release** when available; 0.16.0-preview.2 is needed for .NET 11 support.

---

## How to keep this document honest

When a tracked item ships, in the **same commit**:

1. Move the item out of this file (delete the row / bullet, or flip "in progress" → remove).
2. Add a corresponding entry to `CHANGELOG.md` under `[Unreleased]`.
3. If the change shifts the "Current State" table (test count, coverage, branch name,
   build status), update those numbers here.
