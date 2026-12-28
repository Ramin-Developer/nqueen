using System.Diagnostics;
using System.Text.Json;
using NQueen.GpuSpike.OneLaunchControl;

internal static class PilotAdapterIdentity
{
    private static readonly TimeSpan ObservationTimeout = TimeSpan.FromSeconds(8);

    internal static AdapterIdentityObservation Observe()
    {
        string script = Path.Combine(AppContext.BaseDirectory, "ObserveAdapter.ps1");
        if (!File.Exists(script))
            throw new FileNotFoundException("Independent adapter observer script is missing.", script);

        var startInfo = new ProcessStartInfo("pwsh.exe")
        {
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true
        };
        startInfo.ArgumentList.Add("-NoLogo");
        startInfo.ArgumentList.Add("-NoProfile");
        startInfo.ArgumentList.Add("-NonInteractive");
        startInfo.ArgumentList.Add("-File");
        startInfo.ArgumentList.Add(script);

        using var process = Process.Start(startInfo) ??
            throw new InvalidOperationException("Could not start the independent adapter observer.");
        Task<string> stdout = process.StandardOutput.ReadToEndAsync();
        Task<string> stderr = process.StandardError.ReadToEndAsync();
        if (!process.WaitForExit((int)ObservationTimeout.TotalMilliseconds))
        {
            process.Kill(entireProcessTree: true);
            process.WaitForExit();
            throw new TimeoutException("Independent adapter observation exceeded its 8-second budget.");
        }

        Task.WaitAll(stdout, stderr);
        if (stdout.Result.Length > 16 * 1024 || stderr.Result.Length > 16 * 1024)
            throw new InvalidOperationException("Independent adapter observer output exceeded its size limit.");
        if (process.ExitCode != 0)
            throw new InvalidOperationException($"Independent adapter observer exited with code {process.ExitCode}: {stderr.Result.Trim()}");
        if (!string.IsNullOrWhiteSpace(stderr.Result))
            throw new InvalidOperationException("Independent adapter observer wrote to standard error: " + stderr.Result.Trim());

        return AdapterIdentityComparison.Parse(stdout.Result);
    }

    internal static void Verify(AdapterIdentityObservation before, SelectedCudaIdentity selectedBefore,
        SelectedCudaIdentity selectedAfter, AdapterIdentityObservation after) =>
        AdapterIdentityComparison.Verify(before, selectedBefore, selectedAfter, after);

    internal static void VerifyMatch(AdapterIdentityObservation observation, SelectedCudaIdentity selected) =>
        AdapterIdentityComparison.Verify(observation, selected, selected, observation);

    internal static void Write(string directory, string phase, AdapterIdentityObservation observation)
    {
        if (phase is not ("before" or "prepared" or "prelaunch" or "after"))
            throw new ArgumentOutOfRangeException(nameof(phase));
        string path = Path.Combine(directory, "adapter-" + phase + ".json");
        using var stream = new FileStream(path, FileMode.CreateNew, FileAccess.Write);
        JsonSerializer.Serialize(stream, new
        {
            observation,
            observedUtc = DateTimeOffset.UtcNow,
            monotonicTimestamp = Stopwatch.GetTimestamp(),
            timestampFrequency = Stopwatch.Frequency
        });
    }
}
