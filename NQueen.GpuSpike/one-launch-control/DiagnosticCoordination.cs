using System.Diagnostics;
using System.Text.Json;

namespace NQueen.GpuSpike.OneLaunchControl;

internal readonly record struct DiagnosticOwner(int Pid, long CreationTicks);
internal sealed record WorkerIdentity(DiagnosticOwner Owner, AdapterIdentityObservation Adapter, SelectedCudaIdentity Selected);
internal sealed record CollectorBaseline(WorkerIdentity Identity, long FirstTimestamp, long LastTimestamp,
    long TimestampFrequency, DateTimeOffset ObservedUtc, int ValidSamples);
internal sealed record WorkerCompletion(WorkerIdentity Identity, uint[] Values);

internal interface ILaunchCoordination
{
    Guid RunId { get; }
    void IdentityReady(AdapterIdentityObservation adapter, SelectedCudaIdentity selected, CancellationToken cancellation);
    void WaitForRelease(CancellationToken cancellation);
    void Phase(PhaseEvent phase);
    void Complete(AdapterIdentityObservation adapter, SelectedCudaIdentity selected, uint[] values, CancellationToken cancellation);
    void Abort(Exception error);
}

// The collector must remain active between these calls. Baseline is a claim by
// its implementation, not evidence that native GPU counters have been validated.
internal interface IDiagnosticCollector : IAsyncDisposable
{
    Task<CollectorBaseline> StartAsync(WorkerIdentity identity, CancellationToken cancellation);
    Task<CollectorBaseline> FinishAsync(WorkerCompletion completion, CancellationToken cancellation);
}

internal static class ChildEvidenceReservation
{
    internal static FileStream Claim(string path, Guid runId, string kind)
    {
        var file = new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
        try
        {
            if (runId == Guid.Empty || file.Length is <= 0 or > 512)
                throw new InvalidOperationException("Invalid child evidence reservation.");
            using var document = JsonDocument.Parse(file);
            JsonElement root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object || root.EnumerateObject().Count() != 2 ||
                !root.TryGetProperty("reservationRunId", out var reservedRun) || reservedRun.GetGuid() != runId ||
                !root.TryGetProperty("kind", out var reservedKind) || reservedKind.GetString() != kind)
                throw new InvalidOperationException("Child evidence reservation does not match this run and destination.");
            file.Position = 0;
            file.SetLength(0);
            file.Flush(flushToDisk: true);
            return file;
        }
        catch
        {
            file.Dispose();
            throw;
        }
    }
}

internal sealed class CoordinationJournal : IDisposable
{
    private readonly FileStream _file;
    private readonly Guid _runId;
    private readonly string _role;
    private int _sequence;

    internal CoordinationJournal(string path, Guid runId, string role, bool claimReservation = false)
    {
        if (runId == Guid.Empty) throw new ArgumentException("A nonempty run identity is required.", nameof(runId));
        ArgumentException.ThrowIfNullOrWhiteSpace(role);
        _file = claimReservation ? ChildEvidenceReservation.Claim(path, runId, "worker") :
            new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.Read);
        _runId = runId;
        _role = role;
    }

    internal void Write(string kind, object? payload = null)
    {
        byte[] record = JsonSerializer.SerializeToUtf8Bytes(new
        {
            runId = _runId,
            role = _role,
            sequence = ++_sequence,
            kind,
            utc = DateTimeOffset.UtcNow,
            timestamp = Stopwatch.GetTimestamp(),
            timestampFrequency = Stopwatch.Frequency,
            authorization = "NOT_AUTHORIZED",
            payload
        });
        _file.Write(record);
        _file.WriteByte((byte)'\n');
        _file.Flush(flushToDisk: true);
    }

    public void Dispose() => _file.Dispose();
}

// Length-prefixed bounded frames avoid an unbounded line read from a bad peer.
internal sealed class CoordinationWire(Stream transport, Guid runId, CoordinationJournal journal) : IDisposable
{
    private const int MaxFrame = 16 * 1024;
    private int _sent, _received;
    private bool _failed;
    private sealed record Frame(Guid RunId, int Sequence, string Kind, JsonElement Payload);

    internal async Task SendAsync<T>(string kind, T payload, CancellationToken cancellation)
    {
        cancellation.ThrowIfCancellationRequested();
        if (_failed) throw new InvalidOperationException("Coordination transport has failed.");
        byte[] bytes = JsonSerializer.SerializeToUtf8Bytes(new Frame(runId, ++_sent, kind,
            JsonSerializer.SerializeToElement(payload)));
        if (bytes.Length > MaxFrame) throw new InvalidOperationException("Coordination frame exceeds its cap.");
        journal.Write("send:" + kind, payload);
        byte[] prefix = new byte[4];
        System.Buffers.Binary.BinaryPrimitives.WriteInt32LittleEndian(prefix, bytes.Length);
        await transport.WriteAsync(prefix, cancellation);
        await transport.WriteAsync(bytes, cancellation);
        await transport.FlushAsync(cancellation);
    }

    internal async Task<T> ReceiveAsync<T>(string expected, CancellationToken cancellation)
    {
        cancellation.ThrowIfCancellationRequested();
        if (_failed) throw new InvalidOperationException("Coordination transport has failed.");
        byte[] prefix = new byte[4];
        await transport.ReadExactlyAsync(prefix, cancellation);
        int size = System.Buffers.Binary.BinaryPrimitives.ReadInt32LittleEndian(prefix);
        if (size is <= 0 or > MaxFrame) throw new InvalidOperationException("Invalid coordination frame length.");
        byte[] data = new byte[size];
        await transport.ReadExactlyAsync(data, cancellation);
        using var document = JsonDocument.Parse(data);
        RejectDuplicateKeys(document.RootElement);
        Frame message = document.RootElement.Deserialize<Frame>(new JsonSerializerOptions
        {
            UnmappedMemberHandling = System.Text.Json.Serialization.JsonUnmappedMemberHandling.Disallow,
            RespectRequiredConstructorParameters = true
        }) ?? throw new InvalidOperationException("Missing coordination frame.");
        if (message.RunId == Guid.Empty || message.RunId != runId || message.Sequence != ++_received || message.Kind != expected)
            throw new InvalidOperationException("Unexpected coordination run, sequence or message kind.");
        T payload = message.Payload.Deserialize<T>(new JsonSerializerOptions
        {
            UnmappedMemberHandling = System.Text.Json.Serialization.JsonUnmappedMemberHandling.Disallow,
            RespectRequiredConstructorParameters = true
        }) ?? throw new InvalidOperationException("Missing coordination payload.");
        journal.Write("receive:" + expected, payload);
        return payload;
    }

    private static void RejectDuplicateKeys(JsonElement element)
    {
        if (element.ValueKind == JsonValueKind.Object)
        {
            var names = new HashSet<string>(StringComparer.Ordinal);
            foreach (var property in element.EnumerateObject())
            {
                if (!names.Add(property.Name)) throw new InvalidOperationException("Duplicate coordination field.");
                RejectDuplicateKeys(property.Value);
            }
        }
        else if (element.ValueKind == JsonValueKind.Array)
            foreach (var item in element.EnumerateArray()) RejectDuplicateKeys(item);
    }

    internal void Abort(Exception error)
    {
        _failed = true;
        // Break the peer's pending read even if durable failure reporting fails.
        try { transport.Dispose(); }
        finally { journal.Write("failed", new { errorType = error.GetType().FullName }); }
    }

    public void Dispose() => transport.Dispose();
}

internal static class CoordinationValidation
{
    internal static void Identity(WorkerIdentity identity, WorkerIdentity expected)
    {
        if (identity.Owner.Pid <= 0 || identity.Owner.CreationTicks <= 0 || identity != expected)
            throw new InvalidOperationException("Worker identity does not match retained owner and adapter.");
        AdapterIdentityComparison.Verify(identity.Adapter, identity.Selected, expected.Selected, expected.Adapter);
    }

    internal static void Baseline(CollectorBaseline baseline, WorkerIdentity expected) =>
        Snapshot(baseline, expected, TimeSpan.FromSeconds(10));

    internal static void Final(CollectorBaseline final, CollectorBaseline baseline, WorkerIdentity expected,
        TimeSpan maximumInterval)
    {
        Snapshot(final, expected, maximumInterval);
        if (final.TimestampFrequency != baseline.TimestampFrequency || final.FirstTimestamp != baseline.FirstTimestamp ||
            final.LastTimestamp <= baseline.LastTimestamp || final.ValidSamples <= baseline.ValidSamples)
            throw new InvalidOperationException("Collection did not continue beyond its baseline.");
    }

    private static void Snapshot(CollectorBaseline snapshot, WorkerIdentity expected, TimeSpan maximumInterval)
    {
        Identity(snapshot.Identity, expected);
        if (snapshot.ValidSamples < 2 || snapshot.TimestampFrequency <= 0 || snapshot.FirstTimestamp <= 0 ||
            snapshot.LastTimestamp <= snapshot.FirstTimestamp ||
            (snapshot.LastTimestamp - snapshot.FirstTimestamp) / (double)snapshot.TimestampFrequency is < 0.5 ||
            (snapshot.LastTimestamp - snapshot.FirstTimestamp) / (double)snapshot.TimestampFrequency > maximumInterval.TotalSeconds ||
            DateTimeOffset.UtcNow - snapshot.ObservedUtc > TimeSpan.FromSeconds(10) ||
            snapshot.ObservedUtc - DateTimeOffset.UtcNow > TimeSpan.FromSeconds(1))
            throw new InvalidOperationException("Collector did not supply a fresh valid snapshot.");
    }
}

internal sealed class DiagnosticWorkerCoordination : ILaunchCoordination, IDisposable
{
    private readonly CoordinationWire _wire;
    private readonly CoordinationJournal _journal;
    private readonly DiagnosticOwner _owner;
    private readonly CancellationTokenSource _deadline;
    private readonly TimeSpan _timeout;
    private WorkerIdentity? _identity;
    private CollectorBaseline? _baseline;
    private int _state;

    internal DiagnosticWorkerCoordination(Stream transport, Guid runId, DiagnosticOwner owner,
        CoordinationJournal journal, TimeSpan timeout)
    {
        if (runId == Guid.Empty) throw new ArgumentException("A nonempty run identity is required.", nameof(runId));
        if (timeout <= TimeSpan.Zero || timeout > TimeSpan.FromMinutes(1))
            throw new ArgumentOutOfRangeException(nameof(timeout));
        _wire = new CoordinationWire(transport, runId, journal);
        _journal = journal;
        _owner = owner;
        RunId = runId;
        _timeout = timeout;
        _deadline = new CancellationTokenSource(timeout);
    }

    public Guid RunId { get; }

    private CancellationTokenSource Operation(CancellationToken cancellation) =>
        CancellationTokenSource.CreateLinkedTokenSource(cancellation, _deadline.Token);

    public void IdentityReady(AdapterIdentityObservation adapter, SelectedCudaIdentity selected, CancellationToken cancellation)
    {
        if (Interlocked.CompareExchange(ref _state, 1, 0) != 0)
            throw new InvalidOperationException("Identity readiness is single-use.");
        _identity = new WorkerIdentity(_owner, adapter, selected);
        CoordinationValidation.Identity(_identity, _identity);
        using var operation = Operation(cancellation);
        _wire.SendAsync("identity-ready", _identity, operation.Token).GetAwaiter().GetResult();
        var baseline = _wire.ReceiveAsync<CollectorBaseline>("baseline-ready", operation.Token).GetAwaiter().GetResult();
        CoordinationValidation.Baseline(baseline, _identity);
        _baseline = baseline;
        _state = 2;
    }

    public void WaitForRelease(CancellationToken cancellation)
    {
        if (Interlocked.CompareExchange(ref _state, 3, 2) != 2)
            throw new InvalidOperationException("Release requires baseline readiness and is single-use.");
        using var operation = Operation(cancellation);
        _wire.SendAsync("prepared", _identity!, operation.Token).GetAwaiter().GetResult();
        var identity = _wire.ReceiveAsync<WorkerIdentity>("release-once", operation.Token).GetAwaiter().GetResult();
        CoordinationValidation.Identity(identity, _identity!);
        _journal.Write("release-consumed");
        _state = 4;
    }

    public void Phase(PhaseEvent phase)
    {
        _deadline.Token.ThrowIfCancellationRequested();
        _journal.Write("host-phase", phase);
    }

    public void Complete(AdapterIdentityObservation adapter, SelectedCudaIdentity selected, uint[] values, CancellationToken cancellation)
    {
        if (Interlocked.CompareExchange(ref _state, 5, 4) != 4)
            throw new InvalidOperationException("Completion requires one consumed release.");
        using var operation = Operation(cancellation);
        var completion = new WorkerCompletion(new WorkerIdentity(_owner, adapter, selected), values);
        CoordinationValidation.Identity(completion.Identity, _identity!);
        CpuOneLaunchHost.VerifyReadback(values);
        _wire.SendAsync("completed", completion, operation.Token).GetAwaiter().GetResult();
        var final = _wire.ReceiveAsync<CollectorBaseline>("collection-complete", operation.Token).GetAwaiter().GetResult();
        CoordinationValidation.Final(final, _baseline!, _identity!, _timeout);
        _journal.Write("protocol-complete-inconclusive");
        _state = 6;
    }

    internal void SendCompletionHold(CancellationToken cancellation)
    {
        if (Interlocked.CompareExchange(ref _state, 7, 6) != 6)
            throw new InvalidOperationException("Completion hold requires confirmed protocol completion.");
        using var operation = Operation(cancellation);
        _wire.SendAsync("completion-hold-ready", _owner, operation.Token).GetAwaiter().GetResult();
    }

    public void Abort(Exception error)
    {
        _state = -1;
        _wire.Abort(error);
    }

    public void Dispose()
    {
        _wire.Dispose();
        _deadline.Dispose();
    }
}

internal sealed class DiagnosticCollectorCoordination(Stream transport, Guid runId, WorkerIdentity expected,
    CoordinationJournal journal, IDiagnosticCollector collector)
{
    private int _started;

    internal async Task RunAsync(TimeSpan timeout, CancellationToken cancellation = default)
    {
        if (Interlocked.Exchange(ref _started, 1) != 0)
            throw new InvalidOperationException("The collector coordination session is single-use.");
        if (timeout <= TimeSpan.Zero || timeout > TimeSpan.FromMinutes(1))
            throw new ArgumentOutOfRangeException(nameof(timeout));
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
        deadline.CancelAfter(timeout);
        using var wire = new CoordinationWire(transport, runId, journal);
        bool cleanupAttempted = false;
        try
        {
            WorkerIdentity identity = await wire.ReceiveAsync<WorkerIdentity>("identity-ready", deadline.Token);
            CoordinationValidation.Identity(identity, expected);
            CollectorBaseline baseline = await collector.StartAsync(identity, deadline.Token).WaitAsync(deadline.Token);
            CoordinationValidation.Baseline(baseline, expected);
            await wire.SendAsync("baseline-ready", baseline, deadline.Token);
            WorkerIdentity prepared = await wire.ReceiveAsync<WorkerIdentity>("prepared", deadline.Token);
            CoordinationValidation.Identity(prepared, expected);
            await wire.SendAsync("release-once", expected, deadline.Token);
            WorkerCompletion completion = await wire.ReceiveAsync<WorkerCompletion>("completed", deadline.Token);
            CoordinationValidation.Identity(completion.Identity, expected);
            CpuOneLaunchHost.VerifyReadback(completion.Values);
            CollectorBaseline final = await collector.FinishAsync(completion, deadline.Token).WaitAsync(deadline.Token);
            CoordinationValidation.Final(final, baseline, expected, timeout);
            cleanupAttempted = true;
            await collector.DisposeAsync().AsTask().WaitAsync(deadline.Token);
            await wire.SendAsync("collection-complete", final, deadline.Token);
            journal.Write("protocol-complete-inconclusive");
        }
        catch (Exception error)
        {
            var errors = new List<Exception> { error };
            try { deadline.Cancel(); }
            catch (Exception cancellationError) { errors.Add(cancellationError); }
            try { wire.Abort(error); }
            catch (Exception evidenceError) { errors.Add(evidenceError); }
            if (!cleanupAttempted)
            {
                try { await collector.DisposeAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(1)); }
                catch (Exception cleanupError) { errors.Add(cleanupError); }
            }
            if (errors.Count > 1)
                throw new AggregateException("Collector protocol, failure evidence or cleanup failed.", errors);
            throw;
        }
    }
}
