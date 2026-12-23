namespace NQueen.GpuSpike.OneLaunchControl;

internal sealed class DiagnosticEvidenceRunner(Func<IOneLaunchBackend> createBackend, TimeProvider? clock = null,
    ILaunchCoordination? coordination = null, Guid? reservedRunId = null)
{
    private int _started;

    internal uint[] Run(string path, CancellationToken cancellation = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        ArgumentNullException.ThrowIfNull(createBackend);
        if (Interlocked.Exchange(ref _started, 1) != 0)
            throw new InvalidOperationException("The evidence runner is single-use.");

        FileStream ReserveEvidence()
        {
            try
            {
                return reservedRunId is Guid runId ? ChildEvidenceReservation.Claim(path, runId, "outcome") :
                    new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None);
            }
            catch (Exception error)
            {
                AbortCoordination(error);
                throw;
            }
        }

        using var file = ReserveEvidence();
        OneLaunchOrchestrator? host = null;
        uint[] values;
        try
        {
            cancellation.ThrowIfCancellationRequested();
            IOneLaunchBackend backend = createBackend() ?? throw new InvalidOperationException("The backend factory returned null.");
            host = new OneLaunchOrchestrator(backend, clock, coordination);
            values = host.Run(cancellation);
        }
        catch (Exception runError)
        {
            Exception? coordinationError = null;
            try { coordination?.Abort(runError); }
            catch (Exception abortError) { coordinationError = abortError; }
            try
            {
                PhaseEvidenceWriter.WriteOutcome(file, host, null, runError);
            }
            catch (Exception evidenceError)
            {
                throw new AggregateException("Diagnostic and evidence writing both failed.",
                    coordinationError is null ? [runError, evidenceError] : [runError, coordinationError, evidenceError]);
            }
            if (coordinationError is not null)
                throw new AggregateException("Diagnostic and coordination failure reporting both failed.", runError, coordinationError);
            throw;
        }

        try { PhaseEvidenceWriter.WriteOutcome(file, host, values, null); }
        catch (Exception error)
        {
            AbortCoordination(error);
            throw;
        }
        return values;
    }

    private void AbortCoordination(Exception error)
    {
        try { coordination?.Abort(error); }
        catch (Exception abortError)
        {
            throw new AggregateException("Evidence and coordination failure reporting both failed.", error, abortError);
        }
    }
}
