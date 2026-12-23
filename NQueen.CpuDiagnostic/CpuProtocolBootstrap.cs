using System.ComponentModel;
using System.Diagnostics;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Text.Json;
using Microsoft.Win32.SafeHandles;
using NQueen.GpuSpike.OneLaunchControl;

namespace NQueen.CpuDiagnostic;

// This bootstrap is compiled only into the CPU diagnostic. It cannot instantiate
// the CUDA backend; its device identity and arithmetic backend are synthetic.
internal static class CpuProtocolBootstrap
{
    internal const string EnvironmentKey = "NQUEEN_CPU_PROTOCOL";
    private sealed record Settings(Guid RunId, string Pipe, string Directory, int SupervisorPid);
    private static readonly Guid s_uuid = Guid.Parse("00112233-4455-6677-8899-aabbccddeeff");
    private static readonly AdapterIdentityObservation s_adapter = new(s_uuid, 123, "00000000:01:00.0", 0);
    private static readonly SelectedCudaIdentity s_selected = new(s_uuid, 123, 1);

    internal static void Run(string configuration)
    {
        Settings settings = JsonSerializer.Deserialize<Settings>(configuration, new JsonSerializerOptions
        {
            RespectRequiredConstructorParameters = true,
            UnmappedMemberHandling = System.Text.Json.Serialization.JsonUnmappedMemberHandling.Disallow
        }) ?? throw new InvalidOperationException("Missing CPU protocol settings.");
        if (settings.RunId == Guid.Empty || settings.Pipe != "NQueen.CpuProtocol." + settings.RunId.ToString("N") ||
            !Path.IsPathFullyQualified(settings.Directory) || !Directory.Exists(settings.Directory) ||
            settings.SupervisorPid <= 0)
            throw new InvalidOperationException("Invalid CPU protocol settings.");

        using var parent = Process.GetProcessById(settings.SupervisorPid);
        _ = parent.SafeHandle;
        using var pipe = new NamedPipeClientStream(".", settings.Pipe, PipeDirection.InOut, PipeOptions.Asynchronous);
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        pipe.ConnectAsync(deadline.Token).GetAwaiter().GetResult();
        if (parent.HasExited || !GetNamedPipeServerProcessId(pipe.SafePipeHandle, out uint serverPid))
            throw new Win32Exception(Marshal.GetLastWin32Error(), "Cannot verify CPU protocol supervisor.");
        if (serverPid != settings.SupervisorPid || parent.HasExited)
            throw new InvalidOperationException("Pipe server does not match retained supervisor process.");

        using var self = Process.GetCurrentProcess();
        var owner = new DiagnosticOwner(self.Id, self.StartTime.ToUniversalTime().ToFileTimeUtc());
        using var journal = new CoordinationJournal(Path.Combine(settings.Directory, "worker.jsonl"), settings.RunId, "cpu-worker", claimReservation: true);
        journal.Write("cpu-bootstrap", new { owner, supervisorPid = serverPid, identity = "SYNTHETIC_NO_CUDA" });
        using var coordination = new DiagnosticWorkerCoordination(pipe, settings.RunId, owner, journal, TimeSpan.FromSeconds(12));
        new DiagnosticEvidenceRunner(() => new ArithmeticBackend(), coordination: coordination, reservedRunId: settings.RunId)
            .Run(Path.Combine(settings.Directory, "outcome.json"), deadline.Token);
        // Separate CPU-only hold acknowledgement gives the existing supervisor
        // a still-live owner to terminate and verify. It is not a GPU phase.
        byte[] hold = JsonSerializer.SerializeToUtf8Bytes(new
        {
            RunId = settings.RunId,
            Sequence = 4,
            Kind = "cpu-hold-ready",
            Payload = new WorkerIdentity(owner, s_adapter, s_selected)
        });
        byte[] size = new byte[4];
        System.Buffers.Binary.BinaryPrimitives.WriteInt32LittleEndian(size, hold.Length);
        Hold(journal, () =>
        {
            pipe.WriteAsync(size, deadline.Token).AsTask().GetAwaiter().GetResult();
            pipe.WriteAsync(hold, deadline.Token).AsTask().GetAwaiter().GetResult();
            pipe.FlushAsync(deadline.Token).GetAwaiter().GetResult();
        }, () => Task.Delay(TimeSpan.FromSeconds(15), deadline.Token).GetAwaiter().GetResult());
    }

    internal static void Hold(CoordinationJournal journal, Action send, Action wait)
    {
        try
        {
            journal.Write("send:cpu-hold-ready");
            send();
            journal.Write("cpu-hold-entered");
            wait();
            throw new InvalidOperationException("CPU protocol supervisor failed to terminate its held worker.");
        }
        catch (Exception error)
        {
            try { journal.Write("cpu-hold-failed", new { errorType = error.GetType().FullName }); }
            catch (Exception evidenceError)
            {
                throw new AggregateException("CPU hold and failure evidence both failed.", error, evidenceError);
            }
            throw;
        }
    }

    private sealed class ArithmeticBackend : IOneLaunchBackend
    {
        private uint[]? _values;
        public AdapterIdentityObservation ObserveAdapter() => s_adapter;
        public void SelectDevice() { }
        public SelectedCudaIdentity ReadSelectedIdentity() => s_selected;
        public void Prepare() { }
        public void Launch() => _values = Enumerable.Range(0, 32).Select(lane => (uint)(3 * lane + 7)).ToArray();
        public void Synchronize() { }
        public uint[] Readback() => _values ?? throw new InvalidOperationException("CPU arithmetic operation was not released.");
        public void Dispose() { }
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetNamedPipeServerProcessId(SafePipeHandle pipe, out uint serverPid);
}
