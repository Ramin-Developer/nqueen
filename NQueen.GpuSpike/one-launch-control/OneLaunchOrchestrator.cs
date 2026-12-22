namespace NQueen.GpuSpike.OneLaunchControl;

internal interface IOneLaunchBackend : IDisposable
{
    AdapterIdentityObservation ObserveAdapter();
    void SelectDevice();
    SelectedCudaIdentity ReadSelectedIdentity();
    void Prepare();
    void Launch();
    void Synchronize();
    uint[] Readback();
}

internal enum DiagnosticPhase { Preparation, Launch, Synchronization, Readback, ReadbackValidation, FinalIdentityValidation }
internal enum PhaseBoundary { Started, Completed }
internal readonly record struct PhaseEvent(DiagnosticPhase Phase, PhaseBoundary Boundary, DateTimeOffset Utc, long Timestamp);

internal sealed class OneLaunchOrchestrator(IOneLaunchBackend backend, TimeProvider? clock = null)
{
    private readonly TimeProvider _clock = clock ?? TimeProvider.System;
    private readonly List<PhaseEvent> _events = [];
    private uint[]? _readback;
    private int? _readbackLength;
    private AdapterIdentityObservation? _adapterBefore, _adapterAfter;
    private SelectedCudaIdentity? _selectedBefore, _selectedAfter;
    private int _started;

    internal PhaseEvent[] Events
    {
        get { lock (_events) return [.. _events]; }
    }

    internal (int? Length, uint[]? Values) ReadbackSnapshot
    {
        get { lock (_events) return (_readbackLength, _readback is null ? null : [.. _readback]); }
    }

    internal (AdapterIdentityObservation? AdapterBefore, SelectedCudaIdentity? SelectedBefore,
        SelectedCudaIdentity? SelectedAfter, AdapterIdentityObservation? AdapterAfter) IdentitySnapshot
    {
        get { lock (_events) return (_adapterBefore, _selectedBefore, _selectedAfter, _adapterAfter); }
    }

    internal long TimestampFrequency => _clock.TimestampFrequency;

    private void Record(DiagnosticPhase phase, PhaseBoundary boundary)
    {
        var entry = new PhaseEvent(phase, boundary, _clock.GetUtcNow(), _clock.GetTimestamp());
        lock (_events) _events.Add(entry);
    }

    internal uint[] Run(CancellationToken cancellation = default)
    {
        if (Interlocked.Exchange(ref _started, 1) != 0)
            throw new InvalidOperationException("The diagnostic host is single-use.");

        using (backend)
        {
            cancellation.ThrowIfCancellationRequested();
            AdapterIdentityObservation before = backend.ObserveAdapter();
            lock (_events) _adapterBefore = before;
            cancellation.ThrowIfCancellationRequested();
            backend.SelectDevice();
            cancellation.ThrowIfCancellationRequested();
            SelectedCudaIdentity selectedBefore = backend.ReadSelectedIdentity();
            lock (_events) _selectedBefore = selectedBefore;
            cancellation.ThrowIfCancellationRequested();
            AdapterIdentityComparison.Verify(before, selectedBefore, selectedBefore, before);
            cancellation.ThrowIfCancellationRequested();
            Record(DiagnosticPhase.Preparation, PhaseBoundary.Started);
            backend.Prepare();
            Record(DiagnosticPhase.Preparation, PhaseBoundary.Completed);
            cancellation.ThrowIfCancellationRequested();
            Record(DiagnosticPhase.Launch, PhaseBoundary.Started);
            backend.Launch();
            Record(DiagnosticPhase.Launch, PhaseBoundary.Completed);
            Record(DiagnosticPhase.Synchronization, PhaseBoundary.Started);
            backend.Synchronize();
            Record(DiagnosticPhase.Synchronization, PhaseBoundary.Completed);
            cancellation.ThrowIfCancellationRequested();
            Record(DiagnosticPhase.Readback, PhaseBoundary.Started);
            uint[] values = backend.Readback();
            lock (_events)
            {
                _readbackLength = values.Length;
                _readback = values.AsSpan(0, Math.Min(values.Length, OneLaunchKernel.GroupSize)).ToArray();
            }
            Record(DiagnosticPhase.Readback, PhaseBoundary.Completed);
            cancellation.ThrowIfCancellationRequested();
            Record(DiagnosticPhase.ReadbackValidation, PhaseBoundary.Started);
            CpuOneLaunchHost.VerifyReadback(values);
            Record(DiagnosticPhase.ReadbackValidation, PhaseBoundary.Completed);
            cancellation.ThrowIfCancellationRequested();
            Record(DiagnosticPhase.FinalIdentityValidation, PhaseBoundary.Started);
            SelectedCudaIdentity selectedAfter = backend.ReadSelectedIdentity();
            lock (_events) _selectedAfter = selectedAfter;
            cancellation.ThrowIfCancellationRequested();
            AdapterIdentityObservation after = backend.ObserveAdapter();
            lock (_events) _adapterAfter = after;
            cancellation.ThrowIfCancellationRequested();
            AdapterIdentityComparison.Verify(before, selectedBefore, selectedAfter, after);
            Record(DiagnosticPhase.FinalIdentityValidation, PhaseBoundary.Completed);
            cancellation.ThrowIfCancellationRequested();
            return values;
        }
    }
}
