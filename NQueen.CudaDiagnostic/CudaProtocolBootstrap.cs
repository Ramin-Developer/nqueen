using System.ComponentModel;
using System.Diagnostics;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Win32.SafeHandles;
using NQueen.GpuSpike.OneLaunchControl;

namespace NQueen.CudaDiagnostic;

// Supervised entry to CudaOneLaunchHost.RunCore. The host's unconditional lock
// rejects every attempt, so this proves process and pipe ownership only.
internal static class CudaProtocolBootstrap
{
    internal const string EnvironmentKey = "NQUEEN_CUDA_PROTOCOL";
    internal const string PipePrefix = "NQueen.CudaProtocol.";
    private static readonly TimeSpan s_holdLimit = TimeSpan.FromSeconds(15);
    private static readonly JsonSerializerOptions s_strict = new()
    {
        AllowDuplicateProperties = false,
        RespectNullableAnnotations = true,
        RespectRequiredConstructorParameters = true,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow
    };

    private sealed record Settings(string RunId, string Pipe, string Directory, int SupervisorPid);

    internal delegate void Launch(string evidencePath, CancellationToken cancellation,
        ILaunchCoordination coordination, Guid runId);

    internal static void Run(string configuration) => Run(configuration,
        (path, cancellation, coordination, runId) =>
            CudaOneLaunchHost.RunCore(path, FixedAdapterObserver.Observe, cancellation, coordination, runId),
        () => Thread.Sleep(s_holdLimit));

    // Never returns normally: a successful hold ends with supervisor termination.
    internal static void Run(string configuration, Launch launch, Action hold)
    {
        if (!OperatingSystem.IsWindows())
            throw new PlatformNotSupportedException("The CUDA protocol requires Windows.");

        Settings settings = JsonSerializer.Deserialize<Settings>(configuration, s_strict)
            ?? throw new InvalidOperationException("Missing CUDA protocol settings.");
        if (!Guid.TryParseExact(settings.RunId, "D", out Guid runId) || runId == Guid.Empty ||
            settings.RunId != runId.ToString("D") || settings.Pipe != PipePrefix + runId.ToString("N") ||
            !Path.IsPathFullyQualified(settings.Directory) || !Directory.Exists(settings.Directory) ||
            settings.SupervisorPid <= 0)
            throw new InvalidOperationException("Invalid CUDA protocol settings.");

        using var journal = new CoordinationJournal(Path.Combine(settings.Directory, "worker.jsonl"), runId,
            "cuda-worker", claimReservation: true);
        string failureKind = "failed";
        try
        {
            using var parent = Process.GetProcessById(settings.SupervisorPid);
            _ = parent.SafeHandle;
            using var pipe = new NamedPipeClientStream(".", settings.Pipe, PipeDirection.InOut, PipeOptions.Asynchronous);
            using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(15));
            pipe.ConnectAsync(deadline.Token).GetAwaiter().GetResult();
            if (!GetNamedPipeServerProcessId(pipe.SafePipeHandle, out uint serverPid))
                throw new Win32Exception(Marshal.GetLastWin32Error(), "Cannot verify CUDA protocol supervisor.");
            if (serverPid != settings.SupervisorPid || parent.HasExited)
                throw new InvalidOperationException("Pipe server does not match retained supervisor process.");

            using var self = Process.GetCurrentProcess();
            var owner = new DiagnosticOwner(self.Id, self.StartTime.ToUniversalTime().ToFileTimeUtc());
            journal.Write("cuda-bootstrap", new { owner, supervisorPid = serverPid });
            using var coordination = new DiagnosticWorkerCoordination(pipe, runId, owner, journal, TimeSpan.FromSeconds(12));

            CudaDiagnosticLockedException? rejection = null;
            try { launch(Path.Combine(settings.Directory, "outcome.json"), deadline.Token, coordination, runId); }
            catch (CudaDiagnosticLockedException error) { rejection = error; }
            if (rejection is null)
                throw new InvalidOperationException("The locked CUDA host returned unexpectedly.");

            journal.Write("locked-rejected", new { errorType = rejection.GetType().FullName, message = rejection.Message });
            using var wire = new CoordinationWire(pipe, runId, journal);
            wire.SendAsync("locked-rejected", owner, deadline.Token).GetAwaiter().GetResult();

            // No journal writes while held, so termination cannot tear a record.
            failureKind = "locked-hold-failed";
            hold();
            throw new TimeoutException("CUDA protocol supervisor failed to terminate its held worker.");
        }
        catch (Exception error)
        {
            try { journal.Write(failureKind, new { errorType = error.GetType().FullName }); }
            catch (Exception evidenceError)
            {
                throw new AggregateException("CUDA protocol and failure evidence both failed.", error, evidenceError);
            }
            throw;
        }
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetNamedPipeServerProcessId(SafePipeHandle pipe, out uint serverPid);
}
