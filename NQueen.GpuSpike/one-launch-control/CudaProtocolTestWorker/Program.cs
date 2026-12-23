using System.Text.Json;
using NQueen.CudaDiagnostic;
using NQueen.GpuSpike.OneLaunchControl;

// Separate test executable: this entry point cannot select a real backend.
if (args.Length != 0 || Environment.GetEnvironmentVariable(CudaProtocolBootstrap.EnvironmentKey) is not string configuration)
    return 2;

try
{
    CudaProtocolBootstrap.Run(configuration,
        (path, cancellation, coordination, runId) =>
            new DiagnosticEvidenceRunner(() => new SyntheticBackend(), coordination: coordination, reservedRunId: runId)
                .Run(path, cancellation),
        () => throw new InvalidOperationException("Unexpected lock rejection."),
        () =>
        {
            using var settings = JsonDocument.Parse(configuration);
            string directory = settings.RootElement.GetProperty("Directory").GetString()!;
            Guid runId = settings.RootElement.GetProperty("RunId").GetGuid();
            using (File.Create(Path.Combine(directory, $"test-hold-entered-{runId:N}"))) { }
            Thread.Sleep(Timeout.Infinite);
        });
}
catch (Exception error)
{
    Console.Error.WriteLine($"Test worker failed: {error.GetType().Name}: {error.Message}");
}
return 1;

internal sealed class SyntheticBackend : IOneLaunchBackend
{
    private static readonly Guid s_uuid = Guid.Parse("00112233-4455-6677-8899-aabbccddeeff");
    public AdapterIdentityObservation ObserveAdapter() => new(s_uuid, 123, "00000000:01:00.0", 0);
    public void SelectDevice() { }
    public SelectedCudaIdentity ReadSelectedIdentity() => new(s_uuid, 123, 1);
    public void Prepare() { }
    public void Launch() { }
    public void Synchronize() { }
    public uint[] Readback() => Enumerable.Range(0, 32).Select(lane => (uint)(3 * lane + 7)).ToArray();
    public void Dispose() { }
}
