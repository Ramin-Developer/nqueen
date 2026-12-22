namespace NQueen.GpuSpike.OneLaunchControl;

internal interface IOneLaunchBackend : IDisposable
{
    AdapterIdentityObservation ObserveAdapter();
    void SelectDevice();
    SelectedCudaIdentity ReadSelectedIdentity();
    void Prepare();
    void LaunchAndSynchronize();
    uint[] Readback();
}

internal sealed class OneLaunchOrchestrator(IOneLaunchBackend backend)
{
    private int _started;

    internal uint[] Run(CancellationToken cancellation = default)
    {
        if (Interlocked.Exchange(ref _started, 1) != 0)
            throw new InvalidOperationException("The diagnostic host is single-use.");

        using (backend)
        {
            cancellation.ThrowIfCancellationRequested();
            AdapterIdentityObservation before = backend.ObserveAdapter();
            cancellation.ThrowIfCancellationRequested();
            backend.SelectDevice();
            cancellation.ThrowIfCancellationRequested();
            SelectedCudaIdentity selectedBefore = backend.ReadSelectedIdentity();
            cancellation.ThrowIfCancellationRequested();
            AdapterIdentityComparison.Verify(before, selectedBefore, selectedBefore, before);
            cancellation.ThrowIfCancellationRequested();
            backend.Prepare();
            cancellation.ThrowIfCancellationRequested();
            backend.LaunchAndSynchronize();
            cancellation.ThrowIfCancellationRequested();
            uint[] values = backend.Readback();
            cancellation.ThrowIfCancellationRequested();
            CpuOneLaunchHost.VerifyReadback(values);
            cancellation.ThrowIfCancellationRequested();
            SelectedCudaIdentity selectedAfter = backend.ReadSelectedIdentity();
            cancellation.ThrowIfCancellationRequested();
            AdapterIdentityObservation after = backend.ObserveAdapter();
            cancellation.ThrowIfCancellationRequested();
            AdapterIdentityComparison.Verify(before, selectedBefore, selectedAfter, after);
            cancellation.ThrowIfCancellationRequested();
            return values;
        }
    }
}
