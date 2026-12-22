using System.Text.Json;
using NQueen.GpuSpike.OneLaunchControl;

if (args.Length != 0)
{
    Console.Error.WriteLine("The CPU diagnostic takes no arguments.");
    return 2;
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
