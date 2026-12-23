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
    private static readonly TimeSpan s_operationLimit = TimeSpan.FromSeconds(45);
    private static readonly TimeSpan s_coordinationLimit = TimeSpan.FromSeconds(40);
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
        () => Thread.Sleep(s_holdLimit), () => Thread.Sleep(s_holdLimit));

    // Never returns normally: a successful hold ends with supervisor job termination.
    internal static void Run(string configuration, Launch launch, Action hold, Action? completionHold = null)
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
            using var deadline = new CancellationTokenSource(s_operationLimit);
            pipe.ConnectAsync(deadline.Token).GetAwaiter().GetResult();
            if (!GetNamedPipeServerProcessId(pipe.SafePipeHandle, out uint serverPid))
                throw new Win32Exception(Marshal.GetLastWin32Error(), "Cannot verify CUDA protocol supervisor.");
            if (serverPid != settings.SupervisorPid || parent.HasExited)
                throw new InvalidOperationException("Pipe server does not match retained supervisor process.");

            using var self = Process.GetCurrentProcess();
            var owner = new DiagnosticOwner(self.Id, self.StartTime.ToUniversalTime().ToFileTimeUtc());
            journal.Write("cuda-bootstrap", new { owner, supervisorPid = serverPid });
            using var coordination = new DiagnosticWorkerCoordination(pipe, runId, owner, journal, s_coordinationLimit);

            CudaDiagnosticLockedException? rejection = null;
            try { launch(Path.Combine(settings.Directory, "outcome.json"), deadline.Token, coordination, runId); }
            catch (CudaDiagnosticLockedException error) { rejection = error; }
            if (rejection is null)
            {
                VerifySuccessfulOutcome(Path.Combine(settings.Directory, "outcome.json"), runId);
                failureKind = "completion-hold-failed";
                journal.Write("completion-hold-intent", owner);
                coordination.SendCompletionHold(deadline.Token);
                (completionHold ?? (() => Thread.Sleep(s_holdLimit)))();
                throw new TimeoutException("CUDA protocol supervisor failed to terminate its held worker.");
            }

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

    private static void VerifySuccessfulOutcome(string path, Guid runId)
    {
        var file = new FileInfo(path);
        if (!file.Exists || file.Length is <= 0 or > 64 * 1024)
            throw new InvalidOperationException("CUDA completion outcome is missing or exceeds its evidence cap.");

        using var document = JsonDocument.Parse(File.ReadAllBytes(path));
        JsonElement root = document.RootElement;
        RejectDuplicateKeys(root);
        string[] fields = ["kind", "runId", "assessment", "authorization", "outcome", "errorType", "values",
            "readbackLength", "readbackValues", "adapterBefore", "selectedBefore", "selectedPrepared",
            "adapterPrepared", "selectedAfter", "adapterAfter", "timestampFrequency", "events"];
        if (root.ValueKind != JsonValueKind.Object || root.EnumerateObject().Count() != fields.Length ||
            !fields.All(field => root.TryGetProperty(field, out _)))
            throw new InvalidOperationException("CUDA completion outcome has an unexpected shape.");
        if (root.GetProperty("kind").GetString() != "HOST_OUTCOME_SNAPSHOT" ||
            root.GetProperty("runId").GetGuid() != runId ||
            root.GetProperty("assessment").GetString() != "INCONCLUSIVE" ||
            root.GetProperty("authorization").GetString() != "NOT_AUTHORIZED" ||
            root.GetProperty("outcome").GetString() != "RETURNED" ||
            root.GetProperty("errorType").ValueKind != JsonValueKind.Null ||
            root.GetProperty("readbackLength").GetInt32() != OneLaunchKernel.GroupSize ||
            root.GetProperty("timestampFrequency").GetInt64() <= 0)
            throw new InvalidOperationException("CUDA completion outcome does not prove a successful inconclusive run.");

        foreach (string field in new[] { "adapterBefore", "selectedBefore", "selectedPrepared", "adapterPrepared", "selectedAfter", "adapterAfter" })
            if (root.GetProperty(field).ValueKind != JsonValueKind.Object)
                throw new InvalidOperationException("CUDA completion outcome is missing identity evidence.");

        VerifyReadback(root.GetProperty("values"));
        VerifyReadback(root.GetProperty("readbackValues"));
        JsonElement events = root.GetProperty("events");
        string[] expected = ["Preparation:Started", "Preparation:Completed", "Launch:Started", "Launch:Completed",
            "Synchronization:Started", "Synchronization:Completed", "Readback:Started", "Readback:Completed",
            "ReadbackValidation:Started", "ReadbackValidation:Completed", "FinalIdentityValidation:Started",
            "FinalIdentityValidation:Completed"];
        if (events.ValueKind != JsonValueKind.Array || events.GetArrayLength() != expected.Length ||
            !events.EnumerateArray().Select(entry =>
                $"{entry.GetProperty("phase").GetString()}:{entry.GetProperty("boundary").GetString()}").SequenceEqual(expected))
            throw new InvalidOperationException("CUDA completion outcome does not contain every completed host phase.");
    }

    private static void VerifyReadback(JsonElement values)
    {
        if (values.ValueKind != JsonValueKind.Array || values.GetArrayLength() != OneLaunchKernel.GroupSize)
            throw new InvalidOperationException("CUDA completion outcome has an invalid readback length.");
        int lane = 0;
        foreach (JsonElement value in values.EnumerateArray())
            if (value.GetUInt32() != (uint)(3 * lane++ + 7))
                throw new InvalidOperationException("CUDA completion outcome readback is not the expected result.");
    }

    private static void RejectDuplicateKeys(JsonElement element)
    {
        if (element.ValueKind == JsonValueKind.Object)
        {
            var names = new HashSet<string>(StringComparer.Ordinal);
            foreach (JsonProperty property in element.EnumerateObject())
            {
                if (!names.Add(property.Name))
                    throw new InvalidOperationException("CUDA completion outcome contains a duplicate field.");
                RejectDuplicateKeys(property.Value);
            }
        }
        else if (element.ValueKind == JsonValueKind.Array)
            foreach (JsonElement item in element.EnumerateArray()) RejectDuplicateKeys(item);
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetNamedPipeServerProcessId(SafePipeHandle pipe, out uint serverPid);
}
