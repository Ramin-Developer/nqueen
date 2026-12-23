using NQueen.GpuSpike.OneLaunchControl;

if (args.Length != 0)
{
    Console.Error.WriteLine("CUDA diagnostic rejected: no arguments are accepted.");
    return 2;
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
