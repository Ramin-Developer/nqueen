namespace NQueen.GpuSpike.OneLaunchControl;

internal sealed class DiagnosticEvidenceRunner(Func<IOneLaunchBackend> createBackend, TimeProvider? clock = null)
{
    private int _started;

    internal uint[] Run(string path, CancellationToken cancellation = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        ArgumentNullException.ThrowIfNull(createBackend);
        if (Interlocked.Exchange(ref _started, 1) != 0)
            throw new InvalidOperationException("The evidence runner is single-use.");

        using var file = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None);
        OneLaunchOrchestrator? host = null;
        uint[] values;
        try
        {
            cancellation.ThrowIfCancellationRequested();
            IOneLaunchBackend backend = createBackend() ?? throw new InvalidOperationException("The backend factory returned null.");
            host = new OneLaunchOrchestrator(backend, clock);
            values = host.Run(cancellation);
        }
        catch (Exception runError)
        {
            try
            {
                PhaseEvidenceWriter.WriteOutcome(file, host, null, runError);
            }
            catch (Exception evidenceError)
            {
                throw new AggregateException("Diagnostic and evidence writing both failed.", runError, evidenceError);
            }
            throw;
        }

        PhaseEvidenceWriter.WriteOutcome(file, host, values, null);
        return values;
    }
}
