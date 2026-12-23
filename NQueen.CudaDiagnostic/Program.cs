using NQueen.GpuSpike.OneLaunchControl;

if (args.Length != 0)
{
    Console.Error.WriteLine("CUDA diagnostic rejected: no arguments are accepted.");
    return 2;
}

if (Environment.GetEnvironmentVariable(NQueen.CudaDiagnostic.CudaProtocolBootstrap.EnvironmentKey) is string configuration)
{
    // Opted-in failures of any kind end here; they never fall back to the default path.
    try
    {
        NQueen.CudaDiagnostic.CudaProtocolBootstrap.Run(configuration);
    }
    catch (Exception error)
    {
        Console.Error.WriteLine($"CUDA protocol failed: {error.GetType().Name}: {error.Message}");
    }
    return 1;
}

try
{
    _ = new CudaOneLaunchHost().Run();
    Console.Error.WriteLine("CUDA diagnostic rejected: the host returned unexpectedly.");
}
catch (InvalidOperationException error)
{
    Console.Error.WriteLine($"CUDA diagnostic rejected: {error.Message}");
    NQueen.CudaDiagnostic.LockedTelemetryHold.AfterRejection();
}

return 1;
