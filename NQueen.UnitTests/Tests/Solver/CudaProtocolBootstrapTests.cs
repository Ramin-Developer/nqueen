using System.Buffers.Binary;
using System.Diagnostics;
using System.IO.Pipes;
using System.Text.Json;
using System.Threading;
using NQueen.CudaDiagnostic;
using NQueen.GpuSpike.OneLaunchControl;

namespace NQueen.UnitTests.Tests.Solver;

[Trait("Category", "Solver")]
public sealed class CudaProtocolBootstrapTests : IDisposable
{
    private readonly string _root;
    private readonly string _directory;
    private readonly Guid _runId = Guid.NewGuid();
    private string WorkerPath => Path.Combine(_directory, "worker.jsonl");
    private string OutcomePath => Path.Combine(_directory, "outcome.json");
    private string PipeName => "NQueen.CudaProtocol." + _runId.ToString("N");

    public CudaProtocolBootstrapTests()
    {
        var root = new DirectoryInfo(AppContext.BaseDirectory);
        while (root is not null && !File.Exists(Path.Combine(root.FullName, "NQueen.slnx"))) root = root.Parent;
        _root = root?.FullName ?? throw new InvalidOperationException("Repository root not found.");
        _directory = Path.Combine(_root, "Results", "cuda-bootstrap-test-" + _runId.ToString("N"));
        Directory.CreateDirectory(_directory);
        File.WriteAllText(WorkerPath, Marker("worker"));
        File.WriteAllText(OutcomePath, Marker("outcome"));
    }

    private string Marker(string kind) => JsonSerializer.Serialize(new { reservationRunId = _runId, kind });

    private string Configuration(int? supervisorPid = null) => JsonSerializer.Serialize(new
    {
        RunId = _runId,
        Pipe = PipeName,
        Directory = _directory,
        SupervisorPid = supervisorPid ?? Environment.ProcessId
    });

    private NamedPipeServerStream Server() => new(PipeName, PipeDirection.InOut, 1, PipeTransmissionMode.Byte,
        PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);

    private static async Task<JsonElement> ReadFrameAsync(Stream pipe, CancellationToken cancellation)
    {
        byte[] prefix = new byte[4];
        await pipe.ReadExactlyAsync(prefix, cancellation);
        int size = BinaryPrimitives.ReadInt32LittleEndian(prefix);
        size.ShouldBeInRange(1, 16 * 1024);
        byte[] data = new byte[size];
        await pipe.ReadExactlyAsync(data, cancellation);
        using var document = JsonDocument.Parse(data);
        return document.RootElement.Clone();
    }

    private void AssertRejection(JsonElement frame, Process owner)
    {
        frame.EnumerateObject().Select(property => property.Name).ShouldBe(["RunId", "Sequence", "Kind", "Payload"]);
        frame.GetProperty("RunId").GetString().ShouldBe(_runId.ToString("D"));
        frame.GetProperty("Sequence").GetInt32().ShouldBe(1);
        frame.GetProperty("Kind").GetString().ShouldBe("locked-rejected");
        JsonElement payload = frame.GetProperty("Payload");
        payload.EnumerateObject().Select(property => property.Name).ShouldBe(["Pid", "CreationTicks"]);
        payload.GetProperty("Pid").GetInt32().ShouldBe(owner.Id);
        payload.GetProperty("CreationTicks").GetInt64().ShouldBe(owner.StartTime.ToUniversalTime().ToFileTimeUtc());
    }

    private string[] Kinds() => File.ReadAllLines(WorkerPath).Select(line =>
    {
        using var document = JsonDocument.Parse(line);
        document.RootElement.GetProperty("runId").GetGuid().ShouldBe(_runId);
        document.RootElement.GetProperty("authorization").GetString().ShouldBe("NOT_AUTHORIZED");
        return document.RootElement.GetProperty("kind").GetString()!;
    }).ToArray();

    private Process StartExecutable(string configuration)
    {
        string layout = Path.GetRelativePath(Path.Combine(_root, "NQueen.UnitTests"), AppContext.BaseDirectory);
        string directory = Path.Combine(_root, "NQueen.CudaDiagnostic", layout);
        if (!Directory.Exists(directory))
            directory = Path.Combine(_root, "NQueen.CudaDiagnostic", layout.Replace("x64" + Path.DirectorySeparatorChar, ""));
        var start = new ProcessStartInfo(Path.Combine(directory, "NQueen.CudaDiagnostic.exe"))
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        };
        start.Environment.Remove("NQUEEN_LOCKED_TELEMETRY");
        start.Environment["NQUEEN_CUDA_PROTOCOL"] = configuration;
        return Process.Start(start) ?? throw new InvalidOperationException("Diagnostic did not start.");
    }

    [Fact]
    public async Task Executable_ProvesPipeOwnershipThenHoldsAtRealLockUntilTerminated()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(12));
        await using var server = Server();
        using var worker = StartExecutable(Configuration());
        try
        {
            await server.WaitForConnectionAsync(timeout.Token);
            AssertRejection(await ReadFrameAsync(server, timeout.Token), worker);
            await server.DisposeAsync();
            await Task.Delay(250, timeout.Token);
            worker.HasExited.ShouldBeFalse();
        }
        finally
        {
            if (!worker.HasExited) worker.Kill();
            await worker.WaitForExitAsync(CancellationToken.None);
        }
        (await worker.StandardOutput.ReadToEndAsync(timeout.Token)).ShouldBeEmpty();
        (await worker.StandardError.ReadToEndAsync(timeout.Token)).ShouldBeEmpty();
        Kinds().ShouldBe(["cuda-bootstrap", "locked-rejected", "send:locked-rejected"]);
        File.ReadAllText(OutcomePath).ShouldBe(Marker("outcome"));
    }

    [Fact]
    public async Task Executable_InvalidOptInFailsWithoutDefaultFallback()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(12));
        using var worker = StartExecutable("{}");
        try { await worker.WaitForExitAsync(timeout.Token); }
        finally { if (!worker.HasExited) worker.Kill(); }
        worker.ExitCode.ShouldBe(1);
        (await worker.StandardOutput.ReadToEndAsync(timeout.Token)).ShouldBeEmpty();
        string error = await worker.StandardError.ReadToEndAsync(timeout.Token);
        error.ShouldStartWith("CUDA protocol failed: JsonException");
        error.ShouldNotContain("locked");
    }

    [Fact]
    public async Task ExpiredHold_RecordsFailureAfterRealLockRejection()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(12));
        await using var server = Server();
        Task run = Task.Run(() => CudaProtocolBootstrap.Run(Configuration(),
            (path, cancellation, coordination, runId) => CudaOneLaunchHost.RunCore(path,
                () => throw new InvalidOperationException("Must not observe."), cancellation, coordination, runId),
            () => { }));
        await server.WaitForConnectionAsync(timeout.Token);
        using var self = Process.GetCurrentProcess();
        AssertRejection(await ReadFrameAsync(server, timeout.Token), self);
        await Assert.ThrowsAsync<TimeoutException>(() => run);
        Kinds().ShouldBe(["cuda-bootstrap", "locked-rejected", "send:locked-rejected", "locked-hold-failed"]);
        File.ReadAllText(OutcomePath).ShouldBe(Marker("outcome"));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task OnlyLockException_CanSendRejection(bool returns)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(12));
        await using var server = Server();
        bool held = false;
        Task run = Task.Run(() => CudaProtocolBootstrap.Run(Configuration(), (_, _, _, _) =>
        {
            if (!returns) throw new InvalidOperationException("CUDA diagnostic prototype is locked.");
        }, () => held = true));
        await server.WaitForConnectionAsync(timeout.Token);
        (await server.ReadAsync(new byte[1], timeout.Token)).ShouldBe(0);
        await Assert.ThrowsAsync<InvalidOperationException>(() => run);
        held.ShouldBeFalse();
        Kinds().ShouldBe(["cuda-bootstrap", "failed"]);
    }

    [Fact]
    public async Task PipeServerOtherThanSupervisor_IsRejectedBeforeHost()
    {
        using var other = Process.Start(new ProcessStartInfo("ping.exe", ["-n", "30", "127.0.0.1"])
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true
        })!;
        try
        {
            await using var server = Server();
            bool launched = false;
            var error = Assert.Throws<InvalidOperationException>(() => CudaProtocolBootstrap.Run(
                Configuration(other.Id), (_, _, _, _) => launched = true, () => { }));
            error.Message.ShouldContain("does not match");
            launched.ShouldBeFalse();
            Kinds().ShouldBe(["failed"]);
        }
        finally
        {
            other.Kill();
            await other.WaitForExitAsync(CancellationToken.None);
        }
    }

    [Theory]
    [InlineData("pipe")]
    [InlineData("run-case")]
    [InlineData("relative")]
    [InlineData("missing-directory")]
    [InlineData("pid")]
    [InlineData("extra")]
    [InlineData("duplicate")]
    [InlineData("null")]
    public void InvalidConfiguration_StopsBeforeClaimOrHost(string scenario)
    {
        var values = new Dictionary<string, object?>
        {
            ["RunId"] = _runId.ToString("D"),
            ["Pipe"] = PipeName,
            ["Directory"] = _directory,
            ["SupervisorPid"] = Environment.ProcessId
        };
        switch (scenario)
        {
            case "pipe": values["Pipe"] = PipeName.Replace("Cuda", "Cpu"); break;
            case "run-case": values["RunId"] = "{" + _runId.ToString("D").ToUpperInvariant() + "}"; break;
            case "relative": values["Directory"] = "Results"; break;
            case "missing-directory": values["Directory"] = Path.Combine(_directory, "absent"); break;
            case "pid": values["SupervisorPid"] = 0; break;
            case "extra": values["Command"] = "no"; break;
            case "null": values["Directory"] = null; break;
        }
        string configuration = JsonSerializer.Serialize(values);
        if (scenario == "duplicate") configuration = configuration[..^1] + ",\"SupervisorPid\":1}";
        bool launched = false;
        var error = Assert.ThrowsAny<Exception>(() =>
            CudaProtocolBootstrap.Run(configuration, (_, _, _, _) => launched = true, () => { }));
        (error is JsonException or InvalidOperationException).ShouldBeTrue(error.ToString());
        launched.ShouldBeFalse();
        File.ReadAllText(WorkerPath).ShouldBe(Marker("worker"));
    }

    [Fact]
    public void MismatchedReservation_IsPreservedAndStopsBeforeConnection()
    {
        const string Prior = "{\"kind\":\"prior-evidence\"}";
        File.WriteAllText(WorkerPath, Prior);
        Assert.Throws<InvalidOperationException>(() => CudaProtocolBootstrap.Run(Configuration()));
        File.ReadAllText(WorkerPath).ShouldBe(Prior);
    }

    [Theory]
    [InlineData("'{\"ok\":1}'", null)]
    [InlineData("[Console]::Error.WriteLine('bad'); exit 0", typeof(InvalidOperationException))]
    [InlineData("exit 7", typeof(InvalidOperationException))]
    [InlineData("'x' * 20000", typeof(InvalidOperationException))]
    public void ObserverCapture_BoundsHarmlessScripts(string body, Type? failure)
    {
        string script = Path.Combine(_directory, "harmless.ps1");
        File.WriteAllText(script, body);
        if (failure is null)
            FixedAdapterObserver.Capture(script, TimeSpan.FromSeconds(20)).Trim().ShouldBe("{\"ok\":1}");
        else
            Assert.Throws(failure, () => FixedAdapterObserver.Capture(script, TimeSpan.FromSeconds(20)));
    }

    [Fact]
    public void ObserverCapture_TimeoutKillsScript()
    {
        string script = Path.Combine(_directory, "harmless.ps1");
        File.WriteAllText(script, "Start-Sleep -Seconds 60");
        var elapsed = Stopwatch.StartNew();
        Assert.ThrowsAny<OperationCanceledException>(() => FixedAdapterObserver.Capture(script, TimeSpan.FromSeconds(1)));
        elapsed.Elapsed.ShouldBeLessThan(TimeSpan.FromSeconds(20));
    }

    public void Dispose() => Directory.Delete(_directory, recursive: true);
}
