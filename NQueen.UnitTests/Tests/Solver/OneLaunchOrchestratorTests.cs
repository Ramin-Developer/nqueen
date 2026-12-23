using System.Text.Json;
using NQueen.GpuSpike.OneLaunchControl;

namespace NQueen.UnitTests.Tests.Solver;

[Trait("Category", "Solver")]
public class OneLaunchOrchestratorTests
{
    private static readonly string[] s_steps =
        ["observe", "select", "identity", "prepare", "identity", "observe", "launch", "sync", "readback", "identity", "observe"];
    private static readonly Guid s_uuid = Guid.Parse("00112233-4455-6677-8899-aabbccddeeff");
    private static readonly AdapterIdentityObservation s_adapter = new(s_uuid, 123, "pci", 0);
    private static readonly SelectedCudaIdentity s_identity = new(s_uuid, 123, 1);

    [Fact]
    public void Run_OrdersOperationsVerifiesOutputAndRejectsReuse()
    {
        var fake = new FakeBackend();
        var host = new OneLaunchOrchestrator(fake);

        host.Run().ShouldBe(Values());
        fake.Calls.ShouldBe([.. s_steps, "dispose"]);
        Assert.Throws<InvalidOperationException>(() => host.Run());
        fake.Calls.ShouldBe([.. s_steps, "dispose"]);
    }

    [Fact]
    public void Run_RecordsDistinctHostPhaseBoundaries()
    {
        var clock = new FakeClock();
        var host = new OneLaunchOrchestrator(new FakeBackend(), clock);

        host.Run().ShouldBe(Values());
        PhaseEvent[] events = host.Events;
        events.Select(e => (e.Phase, e.Boundary)).ShouldBe(new[]
        {
            (DiagnosticPhase.Preparation, PhaseBoundary.Started),
            (DiagnosticPhase.Preparation, PhaseBoundary.Completed),
            (DiagnosticPhase.Launch, PhaseBoundary.Started),
            (DiagnosticPhase.Launch, PhaseBoundary.Completed),
            (DiagnosticPhase.Synchronization, PhaseBoundary.Started),
            (DiagnosticPhase.Synchronization, PhaseBoundary.Completed),
            (DiagnosticPhase.Readback, PhaseBoundary.Started),
            (DiagnosticPhase.Readback, PhaseBoundary.Completed),
            (DiagnosticPhase.ReadbackValidation, PhaseBoundary.Started),
            (DiagnosticPhase.ReadbackValidation, PhaseBoundary.Completed),
            (DiagnosticPhase.FinalIdentityValidation, PhaseBoundary.Started),
            (DiagnosticPhase.FinalIdentityValidation, PhaseBoundary.Completed)
        });
        events.Select(e => e.Timestamp).ShouldBe(Enumerable.Range(1, 12).Select(i => (long)i));
        events.ShouldAllBe(e => e.Utc == FakeClock.Utc);
        host.TimestampFrequency.ShouldBe(1_000);
        events[0] = default;
        host.Events[0].Phase.ShouldBe(DiagnosticPhase.Preparation);
    }

    [Theory]
    [InlineData(3, (int)DiagnosticPhase.Preparation)]
    [InlineData(6, (int)DiagnosticPhase.Launch)]
    [InlineData(7, (int)DiagnosticPhase.Synchronization)]
    [InlineData(8, (int)DiagnosticPhase.Readback)]
    public void Run_FailedPhaseRetainsStartWithoutCompletion(int index, int phase)
    {
        var host = new OneLaunchOrchestrator(new FakeBackend { FailAt = index }, new FakeClock());
        Assert.Throws<InvalidOperationException>(() => host.Run()).Message.ShouldBe("injected failure");
        PhaseEvent[] events = host.Events;
        events.Length.ShouldBe(index == 3 ? 1 : (index - 5) * 2 + 1);
        events[^1].Phase.ShouldBe((DiagnosticPhase)phase);
        events[^1].Boundary.ShouldBe(PhaseBoundary.Started);
    }

    [Theory]
    [InlineData(0, 12, "FinalIdentityValidation", "Completed")]
    [InlineData(1, 3, "Launch", "Started")]
    [InlineData(2, 9, "ReadbackValidation", "Started")]
    [InlineData(3, 11, "FinalIdentityValidation", "Started")]
    public void EvidenceWriter_PersistsFakeHostSnapshotWithoutOverwriting(
        int scenario, int expectedCount, string expectedPhase, string expectedBoundary)
    {
        var fake = new FakeBackend
        {
            FailAt = scenario == 1 ? 6 : -1,
            Result = scenario == 2 ? new uint[31] : Values(),
            AfterIdentity = scenario == 3 ? s_identity with { NodeMask = 2 } : s_identity
        };
        var host = new OneLaunchOrchestrator(fake, new FakeClock());
        if (scenario == 0)
            host.Run().ShouldBe(Values());
        else
            Assert.Throws<InvalidOperationException>(() => host.Run());

        string path = Path.Combine(Path.GetTempPath(), $"nqueen-phase-{Guid.NewGuid():N}.json");
        bool created = false;
        try
        {
            PhaseEvidenceWriter.WriteNew(path, host);
            created = true;
            byte[] written = File.ReadAllBytes(path);
            using var document = JsonDocument.Parse(written);
            JsonElement root = document.RootElement;
            root.GetProperty("kind").GetString().ShouldBe("HOST_PHASE_SNAPSHOT");
            root.GetProperty("assessment").GetString().ShouldBe("INCONCLUSIVE");
            root.GetProperty("authorization").GetString().ShouldBe("NOT_AUTHORIZED");
            root.GetProperty("timestampFrequency").GetInt64().ShouldBe(1_000);
            JsonElement events = root.GetProperty("events");
            events.GetArrayLength().ShouldBe(expectedCount);
            events[0].GetProperty("phase").GetString().ShouldBe("Preparation");
            events[0].GetProperty("utc").GetDateTimeOffset().ShouldBe(FakeClock.Utc);
            events[0].GetProperty("timestamp").GetInt64().ShouldBe(1);
            events[events.GetArrayLength() - 1].GetProperty("phase").GetString().ShouldBe(expectedPhase);
            events[events.GetArrayLength() - 1].GetProperty("boundary").GetString().ShouldBe(expectedBoundary);
            Assert.Throws<IOException>(() => PhaseEvidenceWriter.WriteNew(path, host));
            File.ReadAllBytes(path).ShouldBe(written);
        }
        finally
        {
            if (created) File.Delete(path);
        }
    }

    [Fact]
    public void EvidenceWriter_ReportsMissingDirectory()
    {
        string path = Path.Combine(Path.GetTempPath(), $"nqueen-missing-{Guid.NewGuid():N}", "evidence.json");
        Assert.Throws<DirectoryNotFoundException>(() => PhaseEvidenceWriter.WriteNew(path,
            new OneLaunchOrchestrator(new FakeBackend(), new FakeClock())));
    }

    [Theory]
    [InlineData(0, "RETURNED", null, 12)]
    [InlineData(1, "THREW", "System.InvalidOperationException", 3)]
    [InlineData(2, "THREW", "System.OperationCanceledException", 0)]
    [InlineData(3, "THREW", "System.InvalidOperationException", 0)]
    [InlineData(4, "THREW", "System.InvalidOperationException", 9)]
    [InlineData(5, "THREW", "System.InvalidOperationException", 9)]
    [InlineData(6, "THREW", "System.InvalidOperationException", 0)]
    [InlineData(7, "THREW", "System.InvalidOperationException", 11)]
    public void EvidenceRunner_RecordsOutcomeWithoutAuthorizing(int scenario, string outcome, string? errorType, int eventCount)
    {
        uint[] readback = scenario switch { 4 => new uint[31], 5 => new uint[33], _ => Values() };
        var fake = new FakeBackend
        {
            FailAt = scenario == 1 ? 6 : -1,
            Result = readback,
            BeforeIdentity = scenario == 6 ? s_identity with { Luid = 999 } : s_identity,
            AfterIdentity = scenario == 7 ? s_identity with { NodeMask = 2 } : s_identity
        };
        var runner = new DiagnosticEvidenceRunner(() => scenario == 3
            ? throw new InvalidOperationException("private failure detail") : fake, new FakeClock());
        using var cancellation = new CancellationTokenSource();
        if (scenario == 2) cancellation.Cancel();
        string path = Path.Combine(Path.GetTempPath(), $"nqueen-outcome-{Guid.NewGuid():N}.json");
        try
        {
            if (scenario == 0)
                runner.Run(path, cancellation.Token).ShouldBe(Values());
            else if (scenario == 2)
                Assert.Throws<OperationCanceledException>(() => runner.Run(path, cancellation.Token));
            else
                Assert.Throws<InvalidOperationException>(() => runner.Run(path, cancellation.Token));

            using var document = JsonDocument.Parse(File.ReadAllBytes(path));
            JsonElement root = document.RootElement;
            root.GetProperty("kind").GetString().ShouldBe("HOST_OUTCOME_SNAPSHOT");
            root.GetProperty("assessment").GetString().ShouldBe("INCONCLUSIVE");
            root.GetProperty("authorization").GetString().ShouldBe("NOT_AUTHORIZED");
            root.GetProperty("outcome").GetString().ShouldBe(outcome);
            root.GetProperty("errorType").GetString().ShouldBe(errorType);
            root.GetProperty("events").GetArrayLength().ShouldBe(eventCount);
            root.GetProperty("values").ValueKind.ShouldBe(scenario == 0 ? JsonValueKind.Array : JsonValueKind.Null);
            if (scenario == 0)
                root.GetProperty("values").EnumerateArray().Select(v => v.GetUInt32()).ShouldBe(Values());
            if (scenario is 0 or 4 or 5 or 7)
            {
                root.GetProperty("readbackLength").GetInt32().ShouldBe(readback.Length);
                root.GetProperty("readbackValues").EnumerateArray().Select(v => v.GetUInt32())
                    .ShouldBe(readback.Take(32));
            }
            else
            {
                root.GetProperty("readbackLength").ValueKind.ShouldBe(JsonValueKind.Null);
                root.GetProperty("readbackValues").ValueKind.ShouldBe(JsonValueKind.Null);
            }
            if (scenario is 2 or 3)
            {
                root.GetProperty("adapterBefore").ValueKind.ShouldBe(JsonValueKind.Null);
                root.GetProperty("selectedBefore").ValueKind.ShouldBe(JsonValueKind.Null);
            }
            else
            {
                root.GetProperty("adapterBefore").GetProperty("NvidiaUuid").GetGuid().ShouldBe(s_uuid);
                root.GetProperty("selectedBefore").GetProperty("Luid").GetUInt64().ShouldBe(scenario == 6 ? 999UL : 123UL);
            }
            if (scenario is 0 or 7)
            {
                root.GetProperty("selectedAfter").GetProperty("NodeMask").GetUInt32().ShouldBe(scenario == 7 ? 2U : 1U);
                root.GetProperty("adapterAfter").GetProperty("DxgiLuid").GetUInt64().ShouldBe(123UL);
            }
            else
            {
                root.GetProperty("selectedAfter").ValueKind.ShouldBe(JsonValueKind.Null);
                root.GetProperty("adapterAfter").ValueKind.ShouldBe(JsonValueKind.Null);
            }
            root.TryGetProperty("errorMessage", out _).ShouldBeFalse();
            Assert.Throws<InvalidOperationException>(() => runner.Run(path));
            if (scenario is 2 or 3) fake.Calls.ShouldBeEmpty();
            else fake.Calls.Last().ShouldBe("dispose");
        }
        finally
        {
            if (File.Exists(path)) File.Delete(path);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void EvidenceRunner_UnavailablePathStopsBeforeCreatingBackend(bool existingFile)
    {
        string path = Path.Combine(Path.GetTempPath(), $"nqueen-outcome-{Guid.NewGuid():N}");
        if (!existingFile) path = Path.Combine(path, "evidence.json");
        bool created = false;
        int calls = 0;
        var runner = new DiagnosticEvidenceRunner(() => { calls++; return new FakeBackend(); });
        try
        {
            if (existingFile)
            {
                using var file = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None);
                created = true;
            }
            Assert.ThrowsAny<IOException>(() => runner.Run(path));
            calls.ShouldBe(0);
            Assert.Throws<InvalidOperationException>(() => runner.Run(path));
        }
        finally
        {
            if (created) File.Delete(path);
        }
    }

    [Fact]
    public async Task Run_ConcurrentAttemptCannotLaunch()
    {
        using var entered = new ManualResetEventSlim();
        using var release = new ManualResetEventSlim();
        var fake = new FakeBackend { OnLaunch = () => { entered.Set(); release.Wait(TimeSpan.FromSeconds(10)).ShouldBeTrue(); } };
        var host = new OneLaunchOrchestrator(fake);
        Task<uint[]> first = Task.Run(() => host.Run());
        try
        {
            entered.Wait(TimeSpan.FromSeconds(10)).ShouldBeTrue();
            Assert.Throws<InvalidOperationException>(() => host.Run());
        }
        finally { release.Set(); }
        (await first).ShouldBe(Values());
        fake.Calls.ShouldBe([.. s_steps, "dispose"]);
    }

    [Theory]
    [InlineData(0)] [InlineData(1)] [InlineData(2)] [InlineData(3)]
    [InlineData(4)] [InlineData(5)] [InlineData(6)] [InlineData(7)] [InlineData(8)] [InlineData(9)] [InlineData(10)]
    public void Run_FailureStopsSubsequentOperationsAndPreventsRetry(int index)
    {
        var fake = new FakeBackend { FailAt = index };
        var host = new OneLaunchOrchestrator(fake);

        Assert.Throws<InvalidOperationException>(() => host.Run()).Message.ShouldBe("injected failure");
        fake.Calls.ShouldBe([.. s_steps.Take(index + 1), "dispose"]);
        Assert.Throws<InvalidOperationException>(() => host.Run());
        fake.Calls.ShouldBe([.. s_steps.Take(index + 1), "dispose"]);
    }

    [Theory]
    [InlineData(0)] [InlineData(1)] [InlineData(2)] [InlineData(3)]
    [InlineData(4)] [InlineData(5)] [InlineData(6)] [InlineData(7)] [InlineData(8)] [InlineData(9)] [InlineData(10)]
    public void Run_CancellationStopsAtEveryOperationBoundary(int index)
    {
        using var cancellation = new CancellationTokenSource();
        var fake = new FakeBackend { CancelAt = index, Cancellation = cancellation };
        var host = new OneLaunchOrchestrator(fake);

        Assert.Throws<OperationCanceledException>(() => host.Run(cancellation.Token));
        int completedSteps = index == 6 ? 8 : index + 1;
        fake.Calls.ShouldBe([.. s_steps.Take(completedSteps), "dispose"]);
        Assert.Throws<InvalidOperationException>(() => host.Run());
        fake.Calls.ShouldBe([.. s_steps.Take(completedSteps), "dispose"]);
    }

    [Fact]
    public void Run_PreCancelledStillDisposesAndCannotRetry()
    {
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();
        var fake = new FakeBackend();
        var host = new OneLaunchOrchestrator(fake);

        Assert.Throws<OperationCanceledException>(() => host.Run(cancellation.Token));
        fake.Calls.ShouldBe(["dispose"]);
        Assert.Throws<InvalidOperationException>(() => host.Run());
    }

    [Theory]
    [InlineData(false)] [InlineData(true)]
    public void Run_InitialIdentityMismatchStopsBeforePreparationOrLaunch(bool uuid)
    {
        var fake = new FakeBackend { BeforeIdentity = uuid ? s_identity with { Uuid = Guid.NewGuid() } : s_identity with { Luid = 999 } };
        Assert.Throws<InvalidOperationException>(() => new OneLaunchOrchestrator(fake).Run());
        fake.Calls.ShouldBe(["observe", "select", "identity", "dispose"]);
    }

    [Theory]
    [InlineData(false)] [InlineData(true)]
    public void Run_ReadbackMismatchStopsBeforeFinalIdentityChecks(bool wrongLength)
    {
        uint[] values = wrongLength ? new uint[31] : Values();
        if (!wrongLength) values[7] = OneLaunchKernel.Sentinel;
        var fake = new FakeBackend { Result = values };
        var host = new OneLaunchOrchestrator(fake);
        Assert.Throws<InvalidOperationException>(() => host.Run());
        fake.Calls.ShouldBe([.. s_steps.Take(9), "dispose"]);
        host.Events[^1].Phase.ShouldBe(DiagnosticPhase.ReadbackValidation);
        host.Events[^1].Boundary.ShouldBe(PhaseBoundary.Started);
        host.Events.ShouldNotContain(e => e.Phase == DiagnosticPhase.FinalIdentityValidation);
    }

    [Theory]
    [InlineData(false)] [InlineData(true)]
    public void Run_ChangedFinalIdentityIsRejected(bool selected)
    {
        var fake = new FakeBackend
        {
            AfterIdentity = selected ? s_identity with { NodeMask = 2 } : s_identity,
            AfterAdapter = selected ? s_adapter : s_adapter with { Pci = "changed" }
        };
        var host = new OneLaunchOrchestrator(fake);
        Assert.Throws<InvalidOperationException>(() => host.Run());
        fake.Calls.ShouldBe([.. s_steps, "dispose"]);
        host.Events[^1].Phase.ShouldBe(DiagnosticPhase.FinalIdentityValidation);
        host.Events[^1].Boundary.ShouldBe(PhaseBoundary.Started);
        host.Events.ShouldContain(e => e.Phase == DiagnosticPhase.ReadbackValidation && e.Boundary == PhaseBoundary.Completed);
    }

    private static uint[] Values() => [.. Enumerable.Range(0, 32).Select(lane => (uint)(3 * lane + 7))];

    private sealed class FakeClock : TimeProvider
    {
        internal static readonly DateTimeOffset Utc = new(2026, 12, 22, 16, 0, 0, TimeSpan.Zero);
        private long _timestamp;
        public override long TimestampFrequency => 1_000;
        public override DateTimeOffset GetUtcNow() => Utc;
        public override long GetTimestamp() => ++_timestamp;
    }

    private sealed class FakeBackend : IOneLaunchBackend
    {
        private int _step;
        private int _observations;
        private int _identities;
        public List<string> Calls { get; } = [];
        public int FailAt { get; init; } = -1;
        public int CancelAt { get; init; } = -1;
        public CancellationTokenSource? Cancellation { get; init; }
        public AdapterIdentityObservation AfterAdapter { get; init; } = s_adapter;
        public SelectedCudaIdentity BeforeIdentity { get; init; } = s_identity;
        public SelectedCudaIdentity AfterIdentity { get; init; } = s_identity;
        public uint[] Result { get; init; } = Values();
        public Action? OnLaunch { get; init; }

        private void Step(string name)
        {
            Calls.Add(name);
            int current = _step++;
            if (current == FailAt) throw new InvalidOperationException("injected failure");
            if (current == CancelAt) Cancellation!.Cancel();
        }

        public AdapterIdentityObservation ObserveAdapter() { Step("observe"); return _observations++ < 2 ? s_adapter : AfterAdapter; }
        public void SelectDevice() => Step("select");
        public SelectedCudaIdentity ReadSelectedIdentity() { Step("identity"); return _identities++ < 2 ? BeforeIdentity : AfterIdentity; }
        public void Prepare() => Step("prepare");
        public void Launch() { Step("launch"); OnLaunch?.Invoke(); }
        public void Synchronize() => Step("sync");
        public uint[] Readback() { Step("readback"); return Result; }
        public void Dispose() => Calls.Add("dispose");
    }
}
