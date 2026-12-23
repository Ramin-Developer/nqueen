using System.Diagnostics;
using NQueen.GpuSpike.OneLaunchControl;

namespace NQueen.CudaDiagnostic;

// Runs the existing NVIDIA/DXGI metadata script. The host lock rejects before
// this provider is called, so no adapter query happens while the lock remains.
internal static class FixedAdapterObserver
{
    private const int OutputLimit = 16 * 1024;

    internal static string ScriptPath => Path.GetFullPath(Path.Combine(AppContext.BaseDirectory,
        "..", "..", "..", "..", "NQueen.GpuSpike", "adapter-telemetry", "ObserveAdapter.ps1"));

    internal static AdapterIdentityObservation Observe() =>
        AdapterIdentityComparison.Parse(Capture(ScriptPath, TimeSpan.FromSeconds(8)));

    internal static string Capture(string script, TimeSpan timeout, Func<Process, bool>? waitAfterKill = null)
    {
        if (!File.Exists(script))
            throw new FileNotFoundException("Adapter observation script is missing.", script);

        var start = new ProcessStartInfo("pwsh.exe", ["-NoProfile", "-NonInteractive", "-File", script])
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        };
        start.Environment.Remove(CudaProtocolBootstrap.EnvironmentKey);
        using var process = Process.Start(start)
            ?? throw new InvalidOperationException("Adapter observation did not start.");
        try
        {
            process.StandardInput.Close();
            return CompleteAsync(process, timeout).GetAwaiter().GetResult();
        }
        catch (Exception observationError)
        {
            try
            {
                if (!process.HasExited)
                {
                    process.Kill(entireProcessTree: true);
                    if (!(waitAfterKill?.Invoke(process) ?? process.WaitForExit(TimeSpan.FromSeconds(1))))
                        throw new TimeoutException("Adapter observation process did not exit after termination.");
                }
            }
            catch (Exception cleanupError)
            {
                throw new AggregateException("Adapter observation and cleanup both failed.", observationError, cleanupError);
            }
            throw;
        }
    }

    private static async Task<string> CompleteAsync(Process process, TimeSpan timeout)
    {
        using var deadline = new CancellationTokenSource(timeout);
        Task<string> output = ReadBoundedAsync(process.StandardOutput);
        Task<string> error = ReadBoundedAsync(process.StandardError);
        Task first = await Task.WhenAny(output, error).WaitAsync(deadline.Token);
        await first;
        await Task.WhenAll(output, error).WaitAsync(deadline.Token);
        await process.WaitForExitAsync(deadline.Token);
        string errorText = await error;
        if (process.ExitCode != 0 || !string.IsNullOrWhiteSpace(errorText))
            throw new InvalidOperationException(
                $"Adapter observation failed with code {process.ExitCode}: {errorText.Trim()}");
        return await output;
    }

    private static async Task<string> ReadBoundedAsync(StreamReader reader)
    {
        char[] buffer = new char[OutputLimit + 1];
        int length = await reader.ReadBlockAsync(buffer);
        return length <= OutputLimit ? new string(buffer, 0, length) :
            throw new InvalidOperationException("Adapter observation output exceeds its cap.");
    }
}
