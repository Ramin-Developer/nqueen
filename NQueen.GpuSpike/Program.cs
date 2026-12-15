using ILGPU;
using ILGPU.Runtime.Cuda;
using NQueen.Domain.Enums;
using NQueen.Domain.Interfaces;
using NQueen.Domain.Models;
using NQueen.Domain.Settings;
using NQueen.Gpu;
using NQueen.Kernel.Solvers;
using System.Diagnostics;

int splitDepth = args
    .Where(argument => argument.StartsWith("--depth=", StringComparison.Ordinal))
    .Select(argument => int.Parse(argument[8..]))
    .DefaultIfEmpty(6)
    .Single();
int gpuPercent = args
    .Where(argument => argument.StartsWith("--gpu-percent=", StringComparison.Ordinal))
    .Select(argument => int.Parse(argument[14..]))
    .DefaultIfEmpty(100)
    .Single();
int batchSize = args
    .Where(argument => argument.StartsWith("--batch-size=", StringComparison.Ordinal))
    .Select(argument => int.Parse(argument[13..]))
    .DefaultIfEmpty(GpuSymmetryCounter.DefaultBatchSize)
    .Single();
bool skipCpuBaseline = args.Contains("--skip-cpu-baseline", StringComparer.Ordinal);
bool cpuFirst = args.Contains("--cpu-first", StringComparer.Ordinal);
bool verifySolver = args.Contains("--verify-solver", StringComparer.Ordinal);
bool unique = args.Contains("--unique", StringComparer.Ordinal);
long[] expectedAll =
[
    0, 1, 0, 0, 2, 10, 4, 40, 92, 352, 724, 2680, 14200, 73712, 365596,
    2279184, 14772512, 95815104, 666090624, 4968057848, 39029188884, 314666222712
];
long[] expectedUnique =
[
    0, 1, 0, 0, 1, 2, 1, 6, 12, 46, 92, 341, 1787, 9233, 45752,
    285053, 1846955, 11977939, 83263591, 621012754, 4878666808, 39333324973
];
long[] expected = unique ? expectedUnique : expectedAll;
int[] sizes = [.. args
    .Where(argument => !argument.StartsWith("--depth=", StringComparison.Ordinal) &&
                       !argument.StartsWith("--gpu-percent=", StringComparison.Ordinal) &&
                       !argument.StartsWith("--batch-size=", StringComparison.Ordinal) &&
                       argument != "--skip-cpu-baseline" && argument != "--cpu-first" &&
                       argument != "--verify-solver" && argument != "--unique")
    .Select(int.Parse)];
if (sizes.Length == 0)
    sizes = [16, 17, 18];

if (sizes.Any(n => n is < 4 or > BoardSettings.MaxGpuCountBoardSize))
    throw new ArgumentOutOfRangeException(nameof(args), $"Prototype supports board sizes 4 through {BoardSettings.MaxGpuCountBoardSize}.");
if (splitDepth is < 2 or > 19)
    throw new ArgumentOutOfRangeException(nameof(args), "Split depth must be between 2 and 19.");
if (gpuPercent is < 0 or > 100)
    throw new ArgumentOutOfRangeException(nameof(args), "GPU task share must be between 0 and 100.");
if (batchSize <= 0)
    throw new ArgumentOutOfRangeException(nameof(args), "Batch size must be positive.");
if (verifySolver && args.Any(argument => argument.StartsWith("--batch-size=", StringComparison.Ordinal)))
    throw new ArgumentException("--batch-size cannot be combined with --verify-solver; the application uses its default batch size.");
if (cpuFirst && skipCpuBaseline)
    throw new ArgumentException("--cpu-first cannot be combined with --skip-cpu-baseline.");

if (verifySolver)
{
    foreach (int n in sizes)
    {
        using var solver = new BitmaskSolver(n, unique ? SolutionMode.Unique : SolutionMode.All, DisplayMode.Hide, new NoopFormatter())
        {
            UseGpuCountOnly = true,
            UseCountOnlyAllMode = true,
            UseCountOnlyUniqueMode = true,
            GpuAllCounter = new CudaAllCounter(),
            GpuUniqueCounter = new CudaUniqueCounter()
        };
        var watch = Stopwatch.StartNew();
        ulong count = solver.Solve().SolutionsCount;
        watch.Stop();
        Console.WriteLine($"N={n}: GPU solver={count:N0}, expected={expected[n]:N0}, elapsed={watch.Elapsed.TotalMilliseconds:N0} ms (includes initialization)");
        if (count != (ulong)expected[n])
            throw new InvalidOperationException($"GPU solver count validation failed at N={n}.");
    }
    return;
}

var initializationWatch = Stopwatch.StartNew();
using var context = Context.Create(builder => builder.Cuda());
var device = context.GetPreferredDevice(preferCPU: false);
using var accelerator = device.CreateAccelerator(context);
initializationWatch.Stop();
Console.WriteLine($"GPU: {accelerator.Name} ({accelerator.AcceleratorType}); initialization={initializationWatch.Elapsed.TotalMilliseconds:N0} ms");
Console.WriteLine($"Approach: {(unique ? "Unique" : "All")}, symmetry-reduced prefixes at depth {splitDepth}; GPU task share {gpuPercent}%, CPU task share {100 - gpuPercent}%.");

foreach (int n in sizes)
{
    (long Count, TimeSpan Elapsed)? cpuResult = cpuFirst ? RunCpu(n, unique) : null;
    int batchCount = 0;
    TimeSpan batchTotal = TimeSpan.Zero;
    TimeSpan maxBatch = TimeSpan.Zero;
    var gpuWatch = Stopwatch.StartNew();
    var (Count, TaskCount, PrefixGenerationTime) = GpuSymmetryCounter.Count(
        accelerator, n, splitDepth, gpuPercent, unique: unique, batchSize: batchSize,
        reportBatchTime: duration =>
        {
            batchCount++;
            batchTotal += duration;
            if (duration > maxBatch) maxBatch = duration;
        });
    gpuWatch.Stop();
    long gpuCount = Count;
    bool gpuOk = gpuCount == expected[n];
    Console.WriteLine(
        $"N={n}: result={gpuCount:N0} [{(gpuOk ? "OK" : "MISMATCH")}] tasks={TaskCount:N0} " +
        $"prefix={PrefixGenerationTime.TotalMilliseconds:N0} ms end-to-end={gpuWatch.Elapsed.TotalMilliseconds:N0} ms");
    Console.WriteLine($"    batch-size={batchSize:N0} batches={batchCount:N0} synchronized-total={batchTotal.TotalMilliseconds:N0} ms max-batch={maxBatch.TotalMilliseconds:N1} ms");

    if (!skipCpuBaseline)
    {
        cpuResult ??= RunCpu(n, unique);
        var (cpuCount, cpuElapsed) = cpuResult.Value;
        bool cpuOk = cpuCount == expected[n];
        if (n >= SimulationSettings.LookupThresholdN)
            Console.WriteLine($"    CPU lookup={cpuCount:N0} [{(cpuOk ? "OK" : "MISMATCH")}] {cpuElapsed.TotalMilliseconds:N0} ms (not an enumeration benchmark)");
        else
            Console.WriteLine(
                $"    CPU all-core={cpuCount:N0} [{(cpuOk ? "OK" : "MISMATCH")}] {cpuElapsed.TotalMilliseconds:N0} ms " +
                $"speedup={cpuElapsed.TotalMilliseconds / gpuWatch.Elapsed.TotalMilliseconds:N2}x " +
                $"order={(cpuFirst ? "CPU-first" : "GPU-first")}");

        if (!gpuOk || !cpuOk || gpuCount != cpuCount)
            throw new InvalidOperationException($"Count validation failed at N={n}.");
    }
    else if (!gpuOk)
    {
        throw new InvalidOperationException($"Count validation failed at N={n}.");
    }
}

static (long Count, TimeSpan Elapsed) RunCpu(int n, bool unique)
{
    var cpuWatch = Stopwatch.StartNew();
    using var cpuSolver = new BitmaskSolver(n, unique ? SolutionMode.Unique : SolutionMode.All, DisplayMode.Hide, new NoopFormatter())
    {
        EnableEvents = false,
        UseParallel = true,
        UseCountOnlyAllMode = true,
        UseCountOnlyUniqueMode = true,
        EnableHalfBoardRestriction = n >= 15,
        ParallelRootSplitDepth = 3,
        UseAdaptiveDepth = true
    };
    long cpuCount = (long)cpuSolver.Solve().SolutionsCount;
    cpuWatch.Stop();
    return (cpuCount, cpuWatch.Elapsed);
}

internal sealed class NoopFormatter : ISolutionFormatter
{
    public string FormatSolutions(IReadOnlyList<Position> positions, IndexingType indexingType, int noOfQueensPerLine) => string.Empty;
}
