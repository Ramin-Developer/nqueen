using System.Text.Json;
using NQueen.GpuSpike.OneLaunchControl;

if (args.Length != 0)
{
    Console.Error.WriteLine("The CPU diagnostic takes no arguments.");
    return 2;
}

if (Environment.GetEnvironmentVariable(NQueen.CpuDiagnostic.CpuProtocolBootstrap.EnvironmentKey) is string configuration)
{
    try
    {
        NQueen.CpuDiagnostic.CpuProtocolBootstrap.Run(configuration);
        throw new InvalidOperationException("CPU protocol returned unexpectedly.");
    }
    catch (Exception error) when (error is IOException or InvalidOperationException or ArgumentException or
        JsonException or OperationCanceledException or System.ComponentModel.Win32Exception)
    {
        Console.Error.WriteLine($"CPU protocol failed: {error.GetType().Name}: {error.Message}");
        return 3;
    }
}

uint[] values = new CpuOneLaunchHost().Run();
Console.WriteLine(JsonSerializer.Serialize(new
{
    kind = "CPU_ONLY",
    assessment = "INCONCLUSIVE",
    authorization = "NOT_AUTHORIZED",
    values
}));
return 0;
