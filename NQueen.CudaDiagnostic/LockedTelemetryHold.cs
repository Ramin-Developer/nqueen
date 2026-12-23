namespace NQueen.CudaDiagnostic;

internal static class LockedTelemetryHold
{
    // This opt-in only delays an already rejected process; it cannot reach CUDA.
    internal static void AfterRejection()
    {
        if (Environment.GetEnvironmentVariable("NQUEEN_LOCKED_TELEMETRY") != "1")
            return;

        if (!OperatingSystem.IsWindows())
            throw new PlatformNotSupportedException("Locked telemetry coordination requires Windows.");

        using var ready = new EventWaitHandle(false, EventResetMode.ManualReset,
            $@"Local\NQueen.CudaDiagnostic.LockedTelemetry.{Environment.ProcessId}", out var created);
        if (!created)
            throw new InvalidOperationException("Locked telemetry event already exists.");

        ready.Set();
        Thread.Sleep(TimeSpan.FromSeconds(15));
    }
}
