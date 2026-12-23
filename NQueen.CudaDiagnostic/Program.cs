using NQueen.GpuSpike.OneLaunchControl;

if (args.Length != 0)
{
    Console.Error.WriteLine("CUDA diagnostic rejected: no arguments are accepted.");
    return 2;
}

string? solverConfiguration = Environment.GetEnvironmentVariable(NQueen.CudaDiagnostic.CudaSolverProtocolBootstrap.EnvironmentKey);
string? diagnosticConfiguration = Environment.GetEnvironmentVariable(NQueen.CudaDiagnostic.CudaProtocolBootstrap.EnvironmentKey);
if (solverConfiguration is not null || diagnosticConfiguration is not null)
{
    try
    {
        if (solverConfiguration is not null && diagnosticConfiguration is not null)
            throw new InvalidOperationException("Only one CUDA protocol configuration may be supplied.");
        if (solverConfiguration is not null)
            NQueen.CudaDiagnostic.CudaSolverProtocolBootstrap.Run(solverConfiguration);
        else
            NQueen.CudaDiagnostic.CudaProtocolBootstrap.Run(diagnosticConfiguration!);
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
