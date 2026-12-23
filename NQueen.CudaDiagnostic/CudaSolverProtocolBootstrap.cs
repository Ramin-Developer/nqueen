using System.Diagnostics;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Text.Json.Serialization;
using ILGPU.Runtime;
using ILGPU.Runtime.Cuda;
using Microsoft.Win32.SafeHandles;
using NQueen.Domain.Context;
using NQueen.Domain.Enums;
using NQueen.Domain.Interfaces;
using NQueen.Domain.Models;
using NQueen.Domain.Settings;
using NQueen.Gpu;
using NQueen.GpuSpike.OneLaunchControl;
using NQueen.Kernel.Solvers;

namespace NQueen.CudaDiagnostic;

internal static class CudaSolverProtocolBootstrap
{
    internal const string EnvironmentKey = "NQUEEN_CUDA_SOLVER_PROTOCOL";
    private const string PipePrefix = "NQueen.CudaProtocol.";
    private const ulong ExpectedNineteenCount = 4_968_057_848;
    private static readonly TimeSpan s_holdLimit = TimeSpan.FromSeconds(15);
    private static readonly TimeSpan s_operationLimit = TimeSpan.FromSeconds(120);
    private static readonly TimeSpan s_coordinationLimit = TimeSpan.FromSeconds(110);
    private static readonly JsonSerializerOptions s_strict = new()
    {
        AllowDuplicateProperties = false,
        RespectNullableAnnotations = true,
        RespectRequiredConstructorParameters = true,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow
    };

    private sealed record Settings(string RunId, string Pipe, string Directory, int SupervisorPid);
    private sealed record Completion(WorkerIdentity Identity, int BoardSize, string SolutionMode,
        string DisplayMode, string StorageMode, ulong Count, ulong ExpectedCount, double ElapsedSeconds,
        int TaskCount, int GpuTaskCount, int BatchSize, int BatchCount, long DispatchStartTimestamp,
        long DispatchEndTimestamp, long TimestampFrequency, DateTimeOffset DispatchStartedUtc,
        DateTimeOffset DispatchCompletedUtc);

    internal static void Run(string configuration)
    {
        if (IsLocked())
            throw new InvalidOperationException("Supervised solver workload is unconditionally locked.");
        if (!OperatingSystem.IsWindows())
            throw new PlatformNotSupportedException("The supervised CUDA solver protocol requires Windows.");

        Settings settings = JsonSerializer.Deserialize<Settings>(configuration, s_strict)
            ?? throw new InvalidOperationException("Missing CUDA solver protocol settings.");
        if (!Guid.TryParseExact(settings.RunId, "D", out Guid runId) || runId == Guid.Empty ||
            settings.RunId != runId.ToString("D") || settings.Pipe != PipePrefix + runId.ToString("N") ||
            !Path.IsPathFullyQualified(settings.Directory) || !Directory.Exists(settings.Directory) ||
            settings.SupervisorPid <= 0)
            throw new InvalidOperationException("Invalid CUDA solver protocol settings.");

        using var journal = new CoordinationJournal(Path.Combine(settings.Directory, "worker.jsonl"), runId,
            "cuda-solver-worker", claimReservation: true);
        try
        {
            using var parent = Process.GetProcessById(settings.SupervisorPid);
            _ = parent.SafeHandle;
            using var pipe = new NamedPipeClientStream(".", settings.Pipe, PipeDirection.InOut, PipeOptions.Asynchronous);
            using var deadline = new CancellationTokenSource(s_operationLimit);
            pipe.ConnectAsync(deadline.Token).GetAwaiter().GetResult();
            if (!GetNamedPipeServerProcessId(pipe.SafePipeHandle, out uint serverPid))
                throw new InvalidOperationException("Cannot verify CUDA solver protocol supervisor.");
            if (serverPid != settings.SupervisorPid || parent.HasExited)
                throw new InvalidOperationException("Pipe server does not match retained solver supervisor process.");

            using var process = Process.GetCurrentProcess();
            var owner = new DiagnosticOwner(process.Id, process.StartTime.ToUniversalTime().ToFileTimeUtc());
            journal.Write("cuda-solver-bootstrap", new { owner, supervisorPid = serverPid });
            using var wire = new CoordinationWire(pipe, runId, journal);
            var session = new SolverSession(wire, journal, owner, s_coordinationLimit);
            var gpuCounter = new SupervisedGpuAllCounter(session);
            using var solver = new BitmaskSolver(new SolutionFormatter());
            BitmaskSolverRunConfigurator.Configure(solver, 19, SolutionMode.All, DisplayMode.Hide,
                ResultStorageMode.CountOnly, ResultStorageMode.CountOnly);
            solver.UseGpuCountOnly = true;
            solver.GpuAllCounter = gpuCounter;
            solver.EnableEvents = false;

            Stopwatch elapsed = Stopwatch.StartNew();
            SimulationResults results = solver.GetSimResultsAsync(
                new SimulationContext(19, SolutionMode.All, DisplayMode.Hide, Cancellation: deadline.Token))
                .GetAwaiter().GetResult();
            elapsed.Stop();
            if (results.SolutionsCount != ExpectedNineteenCount || results.Solutions.Count != 0 ||
                results.IsTotalInferred || !session.HasCompleteDispatch ||
                !double.IsFinite(elapsed.Elapsed.TotalSeconds) || elapsed.Elapsed <= TimeSpan.Zero)
                throw new InvalidOperationException("Production solver did not return the canonical N=19 All CountOnly result.");

            Completion completion = session.CreateCompletion(results.SolutionsCount, elapsed.Elapsed.TotalSeconds);
            WriteOutcome(Path.Combine(settings.Directory, "outcome.json"), runId, completion);
            session.Complete(completion, deadline.Token);
            journal.Write("completion-hold-intent", owner);
            session.SendCompletionHold(deadline.Token);
            Thread.Sleep(s_holdLimit);
            throw new TimeoutException("CUDA solver supervisor failed to terminate its held worker.");
        }
        catch (Exception error)
        {
            try
            {
                journal.Write("solver-worker-failed", new { errorType = error.GetType().FullName, error.Message });
            }
            catch (Exception evidenceError)
            {
                throw new AggregateException("CUDA solver protocol and failure evidence both failed.", error, evidenceError);
            }
            throw;
        }
    }

    private static bool IsLocked() => true;

    private static void WriteOutcome(string path, Guid runId, Completion completion)
    {
        using var file = ChildEvidenceReservation.Claim(path, runId, "outcome");
        byte[] json = JsonSerializer.SerializeToUtf8Bytes(new
        {
            kind = "SOLVER_OUTCOME_SNAPSHOT",
            runId,
            assessment = "INCONCLUSIVE",
            authorization = "NOT_AUTHORIZED",
            outcome = "RETURNED",
            errorType = (string?)null,
            completion
        });
        if (json.Length is <= 0 or > 64 * 1024)
            throw new InvalidOperationException("CUDA solver outcome exceeds its evidence cap.");
        file.Write(json);
        file.Flush(flushToDisk: true);
    }

    private sealed class SolverSession(CoordinationWire wire, CoordinationJournal journal,
        DiagnosticOwner owner, TimeSpan coordinationLimit)
    {
        private readonly CancellationTokenSource _deadline = new(coordinationLimit);
        private WorkerIdentity? _identity;
        private CollectorBaseline? _baseline;
        private CudaDevice? _device;
        private int _taskCount, _gpuTaskCount, _batchSize;
        private long _dispatchStartTimestamp, _dispatchEndTimestamp;
        private DateTimeOffset _dispatchStartedUtc, _dispatchCompletedUtc;
        private int _state;

        internal bool HasCompleteDispatch => _state == 3 && _dispatchStartTimestamp > 0 &&
            _dispatchEndTimestamp > _dispatchStartTimestamp;

        internal void ValidateSelectedDevice(CudaDevice device)
        {
            ArgumentNullException.ThrowIfNull(device);
            if (_identity is not null || _device is not null)
                throw new InvalidOperationException("Initial solver device identity is single-use.");
            if (!string.Equals(device.Name, "NVIDIA GeForce RTX 4060", StringComparison.Ordinal))
                throw new InvalidOperationException("The selected solver device is not the expected RTX 4060.");
            _device = device;
            _identity = new WorkerIdentity(owner, FixedAdapterObserver.Observe(),
                SelectedCudaIdentityReader.Read(device));
            CoordinationValidation.Identity(_identity, _identity);
            journal.Write("solver-initial-device-identity-verified", _identity);
        }

        internal void Prepared(CudaDevice device, Accelerator accelerator, int taskCount,
            int gpuTaskCount, int batchSize, CancellationToken cancellation)
        {
            ArgumentNullException.ThrowIfNull(device);
            ArgumentNullException.ThrowIfNull(accelerator);
            if (_state != 0 || !ReferenceEquals(device, _device) || _identity is null)
                throw new InvalidOperationException("Prepared solver device differs from the pre-setup identity.");
            if (taskCount <= 0 || gpuTaskCount != taskCount || batchSize <= 0)
                throw new InvalidOperationException("The production solver did not prepare GPU-only tasks.");

            var preparedIdentity = new WorkerIdentity(owner, FixedAdapterObserver.Observe(),
                SelectedCudaIdentityReader.Read(device));
            CoordinationValidation.Identity(preparedIdentity, _identity);
            _identity = preparedIdentity;
            journal.Write("solver-post-setup-device-identity-verified", _identity);
            _taskCount = taskCount;
            _gpuTaskCount = gpuTaskCount;
            _batchSize = batchSize;

            using var operation = CancellationTokenSource.CreateLinkedTokenSource(cancellation, _deadline.Token);
            wire.SendAsync("identity-ready", _identity, operation.Token).GetAwaiter().GetResult();
            var baseline = wire.ReceiveAsync<CollectorBaseline>("baseline-ready", operation.Token).GetAwaiter().GetResult();
            CoordinationValidation.Baseline(baseline, _identity);
            _baseline = baseline;
            wire.SendAsync("prepared", _identity, operation.Token).GetAwaiter().GetResult();
            var released = wire.ReceiveAsync<WorkerIdentity>("release-once", operation.Token).GetAwaiter().GetResult();
            CoordinationValidation.Identity(released, _identity);
            journal.Write("release-consumed");
            _state = 1;
        }

        internal void DispatchStarted()
        {
            if (_state != 1 || _dispatchStartTimestamp != 0)
                throw new InvalidOperationException("Solver dispatch start is out of order or duplicated.");
            _dispatchStartedUtc = DateTimeOffset.UtcNow;
            _dispatchStartTimestamp = Stopwatch.GetTimestamp();
            journal.Write("solver-dispatch-started", new { timestamp = _dispatchStartTimestamp });
            _state = 2;
        }

        internal void DispatchCompleted()
        {
            if (_state != 2 || _dispatchEndTimestamp != 0)
                throw new InvalidOperationException("Solver dispatch completion is out of order or duplicated.");
            _dispatchEndTimestamp = Stopwatch.GetTimestamp();
            _dispatchCompletedUtc = DateTimeOffset.UtcNow;
            journal.Write("solver-dispatch-completed", new { timestamp = _dispatchEndTimestamp });
            CudaDevice device = _device ?? throw new InvalidOperationException("Prepared CUDA device is missing.");
            WorkerIdentity expected = _identity ?? throw new InvalidOperationException("Prepared worker identity is missing.");
            var refreshed = new WorkerIdentity(owner, FixedAdapterObserver.Observe(),
                SelectedCudaIdentityReader.Read(device));
            CoordinationValidation.Identity(refreshed, expected);
            journal.Write("solver-final-device-identity-verified", refreshed);
            _state = 3;
        }

        internal Completion CreateCompletion(ulong count, double elapsedSeconds)
        {
            if (_state != 3 || _identity is null || _dispatchEndTimestamp <= _dispatchStartTimestamp)
                throw new InvalidOperationException("Solver completion requires a fully observed dispatch window.");
            int batches = checked((_gpuTaskCount + _batchSize - 1) / _batchSize);
            return new Completion(_identity, 19, "All", "Hide", "CountOnly", count,
                ExpectedNineteenCount, elapsedSeconds, _taskCount, _gpuTaskCount, _batchSize, batches,
                _dispatchStartTimestamp, _dispatchEndTimestamp, Stopwatch.Frequency,
                _dispatchStartedUtc, _dispatchCompletedUtc);
        }

        internal void Complete(Completion completion, CancellationToken cancellation)
        {
            if (_state != 3 || _identity is null || completion.Identity != _identity)
                throw new InvalidOperationException("Solver completion is out of order or has changed identity.");
            using var operation = CancellationTokenSource.CreateLinkedTokenSource(cancellation, _deadline.Token);
            wire.SendAsync("solver-completed", completion, operation.Token).GetAwaiter().GetResult();
            var final = wire.ReceiveAsync<CollectorBaseline>("collection-complete", operation.Token).GetAwaiter().GetResult();
            CoordinationValidation.Final(final, _baseline!, _identity, coordinationLimit);
            journal.Write("solver-protocol-complete-inconclusive");
            _state = 4;
        }

        internal void SendCompletionHold(CancellationToken cancellation)
        {
            if (_state != 4)
                throw new InvalidOperationException("Completion hold requires confirmed solver protocol completion.");
            using var operation = CancellationTokenSource.CreateLinkedTokenSource(cancellation, _deadline.Token);
            wire.SendAsync("completion-hold-ready", owner, operation.Token).GetAwaiter().GetResult();
            _state = 5;
        }
    }

    private sealed class SupervisedGpuAllCounter(SolverSession session) : IGpuAllCounter
    {
        public ulong Count(int boardSize, Action<double>? reportProgress, CancellationToken cancellation)
        {
            if (boardSize != 19)
                throw new NotSupportedException("The supervised diagnostic accepts only N=19 All CountOnly.");
            return CudaCounter.CountWithBoundaries(boardSize, reportProgress, unique: false, cancellation,
                session.ValidateSelectedDevice,
                (device, accelerator, taskCount, gpuTaskCount, batchSize) =>
                    session.Prepared(device, accelerator, taskCount, gpuTaskCount, batchSize, cancellation),
                session.DispatchStarted, session.DispatchCompleted);
        }
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetNamedPipeServerProcessId(SafePipeHandle pipe, out uint serverPid);
}
