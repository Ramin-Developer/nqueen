using NQueen.Gpu;
using System.Reflection;

namespace NQueen.UnitTests.Tests.Solver;

internal static class GpuTaskSetTestHelper
{
    public static GpuTaskData CreateTasks(int n, int depth)
    {
        var type = typeof(GpuSymmetryCounter).GetNestedType("TaskSet", BindingFlags.NonPublic)!;
        var instance = Activator.CreateInstance(type, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic,
            null, [n, depth, CancellationToken.None], null)!;
        type.GetMethod("Generate")!.Invoke(instance, null);
        return new GpuTaskData([.. ((List<uint>)type.GetProperty("Metadata")!.GetValue(instance)!)],
            [.. ((List<ulong>)type.GetProperty("States")!.GetValue(instance)!)],
            [.. ((List<uint>)type.GetProperty("Boards")!.GetValue(instance)!)]);
    }
}

internal sealed record GpuTaskData(uint[] Metadata, ulong[] States, uint[] Boards);
