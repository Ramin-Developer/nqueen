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

    private sealed class FakeBackend : IOneLaunchBackend
    {
        private static readonly Guid s_uuid = Guid.Parse("00112233-4455-6677-8899-aabbccddeeff");
        public AdapterIdentityObservation ObserveAdapter() => new(s_uuid, 123, "00000000:01:00.0", 0);
        public void SelectDevice() { }
        public SelectedCudaIdentity ReadSelectedIdentity() => new(s_uuid, 123, 1);
        public void Prepare() { }
        public void Launch() { }
        public void Synchronize() { }
        public uint[] Readback() => Enumerable.Range(0, 32).Select(lane => (uint)(3 * lane + 7)).ToArray();
        public void Dispose() { }
    }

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

    private async Task SendFrameAsync(Stream pipe, int sequence, string kind, object payload,
        CancellationToken cancellation)
    {
        byte[] data = JsonSerializer.SerializeToUtf8Bytes(new { RunId = _runId, Sequence = sequence, Kind = kind, Payload = payload });
        byte[] prefix = new byte[4];
        BinaryPrimitives.WriteInt32LittleEndian(prefix, data.Length);
        await pipe.WriteAsync(prefix, cancellation);
        await pipe.WriteAsync(data, cancellation);
        await pipe.FlushAsync(cancellation);
    }

    private void WriteSuccessfulOutcome()
    {
        uint[] values = Enumerable.Range(0, 32).Select(lane => (uint)(3 * lane + 7)).ToArray();
        string[] phases = ["Preparation:Started", "Preparation:Completed", "Launch:Started", "Launch:Completed",
            "Synchronization:Started", "Synchronization:Completed", "Readback:Started", "Readback:Completed",
            "ReadbackValidation:Started", "ReadbackValidation:Completed", "FinalIdentityValidation:Started",
            "FinalIdentityValidation:Completed"];
        object[] events = phases.Select((phase, index) =>
        {
            string[] parts = phase.Split(':');
            return (object)new { phase = parts[0], boundary = parts[1], utc = DateTimeOffset.UtcNow, timestamp = index + 1 };
        }).ToArray();
        File.WriteAllText(OutcomePath, JsonSerializer.Serialize(new
        {
            kind = "HOST_OUTCOME_SNAPSHOT",
            runId = _runId,
            assessment = "INCONCLUSIVE",
            authorization = "NOT_AUTHORIZED",
            outcome = "RETURNED",
            errorType = (string?)null,
            values,
            readbackLength = values.Length,
            readbackValues = values,
            adapterBefore = new { },
            selectedBefore = new { },
            selectedPrepared = new { },
            adapterPrepared = new { },
            selectedAfter = new { },
            adapterAfter = new { },
            timestampFrequency = Stopwatch.Frequency,
            events
        }));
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
    public async Task SuccessfulHypotheticalRun_SendsCorrelatedCompletionHoldAndStaysHeld()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(12));
        using var releaseHold = new ManualResetEventSlim();
        using var holdEntered = new ManualResetEventSlim();
        await using var server = Server();
        Task run = Task.Run(() => CudaProtocolBootstrap.Run(Configuration(),
            (path, cancellation, coordination, runId) =>
                new DiagnosticEvidenceRunner(() => new FakeBackend(), coordination: coordination, reservedRunId: runId)
                    .Run(path, cancellation),
            () => throw new InvalidOperationException("Locked rejection hold must not run."), () =>
            {
                holdEntered.Set();
                releaseHold.Wait(timeout.Token);
            }));

        await server.WaitForConnectionAsync(timeout.Token);
        JsonElement ready = await ReadFrameAsync(server, timeout.Token);
        ready.GetProperty("Kind").GetString().ShouldBe("identity-ready");
        WorkerIdentity identity = JsonSerializer.Deserialize<WorkerIdentity>(ready.GetProperty("Payload").GetRawText())!;
        long first = Stopwatch.GetTimestamp();
        var baseline = new CollectorBaseline(identity, first, first + Stopwatch.Frequency,
            Stopwatch.Frequency, DateTimeOffset.UtcNow, 2);
        await SendFrameAsync(server, 1, "baseline-ready", baseline, timeout.Token);

        JsonElement prepared = await ReadFrameAsync(server, timeout.Token);
        prepared.GetProperty("Sequence").GetInt32().ShouldBe(2);
        await SendFrameAsync(server, 2, "release-once", identity, timeout.Token);

        JsonElement completed = await ReadFrameAsync(server, timeout.Token);
        completed.GetProperty("Sequence").GetInt32().ShouldBe(3);
        var final = baseline with { LastTimestamp = baseline.LastTimestamp + 11 * Stopwatch.Frequency, ValidSamples = 3 };
        await SendFrameAsync(server, 3, "collection-complete", final, timeout.Token);

        JsonElement hold = await ReadFrameAsync(server, timeout.Token);
        hold.GetProperty("RunId").GetGuid().ShouldBe(_runId);
        hold.GetProperty("Sequence").GetInt32().ShouldBe(4);
        hold.GetProperty("Kind").GetString().ShouldBe("completion-hold-ready");
        hold.GetProperty("Payload").GetProperty("Pid").GetInt32().ShouldBe(identity.Owner.Pid);
        hold.GetProperty("Payload").GetProperty("CreationTicks").GetInt64().ShouldBe(identity.Owner.CreationTicks);
        await Task.Run(() => holdEntered.Wait(timeout.Token), timeout.Token);
        run.IsCompleted.ShouldBeFalse();

        releaseHold.Set();
        await Assert.ThrowsAsync<TimeoutException>(() => run);
        Kinds().ShouldContain("completion-hold-intent");
        Kinds().ShouldContain("send:completion-hold-ready");
        Kinds().ShouldNotContain("completion-hold-entered");
        Kinds().ShouldContain("completion-hold-failed");
    }

    [Fact]
    public async Task InjectedReturnWithForgedOutcome_CannotFakeCoordinationCompletion()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(12));
        await using var server = Server();
        bool held = false;
        Task run = Task.Run(() => CudaProtocolBootstrap.Run(Configuration(), (_, _, _, _) => WriteSuccessfulOutcome(),
            () => held = true, () => held = true));
        await server.WaitForConnectionAsync(timeout.Token);
        (await server.ReadAsync(new byte[1], timeout.Token)).ShouldBe(0);
        await Assert.ThrowsAsync<InvalidOperationException>(() => run);
        held.ShouldBeFalse();
        Kinds().ShouldContain("completion-hold-intent");
        Kinds().ShouldContain("completion-hold-failed");
        Kinds().ShouldNotContain("send:completion-hold-ready");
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
        bool waitCalled = false;
        Assert.ThrowsAny<OperationCanceledException>(() => FixedAdapterObserver.Capture(script, TimeSpan.FromSeconds(1), process =>
        {
            waitCalled = true;
            return process.WaitForExit(TimeSpan.FromSeconds(5));
        }));
        waitCalled.ShouldBeTrue();
        elapsed.Elapsed.ShouldBeLessThan(TimeSpan.FromSeconds(20));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ObserverCapture_CleanupFailurePreservesObservationFailure(bool waitThrows)
    {
        string script = Path.Combine(_directory, "harmless.ps1");
        File.WriteAllText(script, "Start-Sleep -Seconds 60");
        bool waitCalled = false;
        var error = Assert.Throws<AggregateException>(() => FixedAdapterObserver.Capture(script, TimeSpan.FromSeconds(1), process =>
        {
            waitCalled = true;
            process.WaitForExit(TimeSpan.FromSeconds(5)).ShouldBeTrue();
            if (waitThrows) throw new InvalidOperationException("wait failed");
            return false;
        }));
        waitCalled.ShouldBeTrue();
        error.InnerExceptions.Count.ShouldBe(2);
        error.InnerExceptions[0].ShouldBeAssignableTo<OperationCanceledException>();
        if (waitThrows)
            error.InnerExceptions[1].ShouldBeOfType<InvalidOperationException>().Message.ShouldBe("wait failed");
        else
            error.InnerExceptions[1].ShouldBeOfType<TimeoutException>().Message.ShouldContain("did not exit");
    }

    public void Dispose() => Directory.Delete(_directory, recursive: true);
}
