using System.IO.Pipes;
using System.Text.Json;
using NQueen.GpuSpike.OneLaunchControl;

namespace NQueen.UnitTests.Tests.Solver;

[Trait("Category", "Solver")]
public sealed class DiagnosticCoordinationTests
{
    private static readonly Guid s_uuid = Guid.Parse("00112233-4455-6677-8899-aabbccddeeff");
    private static readonly WorkerIdentity s_identity = new(new DiagnosticOwner(42, 123),
        new AdapterIdentityObservation(s_uuid, 123, "00000000:01:00.0", 0), new SelectedCudaIdentity(s_uuid, 123, 1));
    private static uint[] Values() => Enumerable.Range(0, 32).Select(lane => (uint)(3 * lane + 7)).ToArray();

    private sealed class FakeBackend(List<string> calls) : IOneLaunchBackend
    {
        internal Action? OnLaunch { get; init; }
        internal bool BadReadback { get; init; }
        internal bool FailDispose { get; init; }
        internal bool FailPrepare { get; init; }
        internal bool BadIdentity { get; init; }
        internal Action? OnPrepare { get; init; }
        internal string? PreparedFailure { get; init; }
        internal CancellationTokenSource? Cancellation { get; init; }
        private bool _prepared;
        private int _identityReads, _adapterReads;
        public AdapterIdentityObservation ObserveAdapter()
        {
            calls.Add("adapter");
            if (_prepared && ++_adapterReads == 1)
            {
                if (PreparedFailure == "adapter-error") throw new IOException("fake adapter refresh error");
                if (PreparedFailure == "adapter-cancel") Cancellation!.Cancel();
                if (PreparedFailure == "adapter-change") return s_identity.Adapter with { Pci = "changed" };
            }
            return s_identity.Adapter;
        }
        public void SelectDevice() => calls.Add("select-fake");
        public SelectedCudaIdentity ReadSelectedIdentity()
        {
            calls.Add("identity");
            if (_prepared && ++_identityReads == 1)
            {
                if (PreparedFailure == "selected-error") throw new IOException("fake selected refresh error");
                if (PreparedFailure == "selected-cancel") Cancellation!.Cancel();
                if (PreparedFailure == "selected-change") return s_identity.Selected with { NodeMask = 2 };
            }
            return BadIdentity ? s_identity.Selected with { Luid = 999 } : s_identity.Selected;
        }
        public void Prepare()
        {
            calls.Add("prepare");
            if (FailPrepare) throw new InvalidOperationException("fake preparation failed");
            OnPrepare?.Invoke();
            _prepared = true;
        }
        public void Launch() { calls.Add("launch-fake"); OnLaunch?.Invoke(); }
        public void Synchronize() => calls.Add("sync-fake");
        public uint[] Readback() { calls.Add("readback"); return BadReadback ? new uint[32] : Values(); }
        public void Dispose()
        {
            calls.Add("dispose");
            if (FailDispose) throw new InvalidOperationException("fake disposal failure");
        }
    }

    private sealed class FakeCollector(List<string> calls) : IDiagnosticCollector
    {
        internal string? Failure { get; init; }
        internal bool BadBaseline { get; init; }
        internal bool BadFinal { get; init; }
        internal long FinalTimestamp { get; init; } = 300;
        public async Task<CollectorBaseline> StartAsync(WorkerIdentity identity, CancellationToken cancellation)
        {
            calls.ShouldContain("prepare");
            calls.Add("baseline");
            if (Failure == "timeout") await Task.Delay(Timeout.InfiniteTimeSpan, cancellation);
            if (Failure == "baseline") throw new IOException("fake counter failure");
            return Baseline(identity) with { ValidSamples = BadBaseline ? 0 : 2 };
        }
        public Task<CollectorBaseline> FinishAsync(WorkerCompletion completion, CancellationToken cancellation)
        {
            calls.Add("collection-finish");
            if (Failure == "final") throw new IOException("fake final collection failure");
            return Task.FromResult(Baseline(completion.Identity) with
            {
                LastTimestamp = BadFinal ? 200 : FinalTimestamp,
                ValidSamples = BadFinal ? 2 : 3
            });
        }
        public ValueTask DisposeAsync()
        {
            calls.Add("collector-dispose");
            if (Failure == "collector-dispose") throw new IOException("fake collector disposal failure");
            return ValueTask.CompletedTask;
        }
    }

    private static CollectorBaseline Baseline(WorkerIdentity identity) =>
        new(identity, 100, 200, 100, DateTimeOffset.UtcNow, 2);

    [Theory]
    [InlineData(40)]
    [InlineData(110)]
    public void FinalSnapshot_UsesSessionLimitAndRequiresContinuity(int maximumSeconds)
    {
        CollectorBaseline baseline = Baseline(s_identity);
        var final = baseline with { LastTimestamp = 100 + maximumSeconds * 100, ValidSamples = 3 };
        CoordinationValidation.Final(final, baseline, s_identity, TimeSpan.FromSeconds(maximumSeconds));
        Assert.Throws<InvalidOperationException>(() => CoordinationValidation.Baseline(final, s_identity));
        CollectorBaseline[] invalid =
        [
            final with { LastTimestamp = final.LastTimestamp + 1 },
            final with { LastTimestamp = baseline.LastTimestamp },
            final with { FirstTimestamp = final.FirstTimestamp + 1 },
            final with { TimestampFrequency = 200 },
            final with { ValidSamples = baseline.ValidSamples },
            final with { ObservedUtc = DateTimeOffset.UtcNow.AddSeconds(-11) },
            final with { Identity = s_identity with { Owner = new DiagnosticOwner(43, 123) } }
        ];
        foreach (CollectorBaseline snapshot in invalid)
            Assert.Throws<InvalidOperationException>(() =>
                CoordinationValidation.Final(snapshot, baseline, s_identity, TimeSpan.FromSeconds(maximumSeconds)));
    }

    private sealed class Session : IAsyncDisposable
    {
        internal readonly string DirectoryPath;
        internal readonly Guid RunId = Guid.NewGuid();
        internal readonly NamedPipeServerStream Server;
        internal readonly NamedPipeClientStream Client;
        internal readonly CoordinationJournal WorkerJournal;
        internal readonly CoordinationJournal CollectorJournal;
        internal string Outcome => Path.Combine(DirectoryPath, "outcome.json");
        internal string WorkerEvidence => Path.Combine(DirectoryPath, "worker.jsonl");
        internal string CollectorEvidence => Path.Combine(DirectoryPath, "collector.jsonl");

        internal Session()
        {
            var root = new DirectoryInfo(AppContext.BaseDirectory);
            while (root is not null && !File.Exists(Path.Combine(root.FullName, "NQueen.slnx"))) root = root.Parent;
            if (root is null) throw new InvalidOperationException("Repository root not found.");
            DirectoryPath = Path.Combine(root.FullName, "Results", "coordination-test-" + RunId.ToString("N"));
            Directory.CreateDirectory(DirectoryPath);
            string name = "NQueen.Diagnostic.Test." + RunId.ToString("N");
            Server = new NamedPipeServerStream(name, PipeDirection.InOut, 1, PipeTransmissionMode.Byte,
                PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
            Client = new NamedPipeClientStream(".", name, PipeDirection.InOut, PipeOptions.Asynchronous);
            WorkerJournal = new CoordinationJournal(WorkerEvidence, RunId, "worker");
            CollectorJournal = new CoordinationJournal(CollectorEvidence, RunId, "collector");
        }

        internal async Task ConnectAsync()
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
            await Task.WhenAll(Server.WaitForConnectionAsync(timeout.Token), Client.ConnectAsync(timeout.Token));
        }

        public async ValueTask DisposeAsync()
        {
            await Client.DisposeAsync();
            await Server.DisposeAsync();
            WorkerJournal.Dispose();
            CollectorJournal.Dispose();
            Directory.Delete(DirectoryPath, recursive: true);
        }
    }

    [Fact]
    public async Task NamedPipeProtocol_DrivesExistingHostAndPersistsCorrelatedEvidence()
    {
        await using var session = new Session();
        await session.ConnectAsync();
        var calls = new List<string>();
        using var worker = new DiagnosticWorkerCoordination(session.Client, session.RunId, s_identity.Owner,
            session.WorkerJournal, TimeSpan.FromSeconds(15));
        var collector = new DiagnosticCollectorCoordination(session.Server, session.RunId, s_identity,
            session.CollectorJournal, new FakeCollector(calls) { FinalTimestamp = 1250 });
        Task collect = collector.RunAsync(TimeSpan.FromSeconds(15));
        Task<uint[]> run = Task.Run(() => new DiagnosticEvidenceRunner(() => new FakeBackend(calls),
            coordination: worker).Run(session.Outcome));
        await Task.WhenAll(run, collect).WaitAsync(TimeSpan.FromSeconds(20));
        (await run).ShouldBe(Values());
        calls.IndexOf("identity").ShouldBeLessThan(calls.IndexOf("prepare"));
        calls.Take(6).ShouldBe(["adapter", "select-fake", "identity", "prepare", "identity", "adapter"]);
        calls.IndexOf("prepare").ShouldBeLessThan(calls.IndexOf("baseline"));
        calls.IndexOf("baseline").ShouldBeLessThan(calls.IndexOf("launch-fake"));
        calls.Count(call => call == "launch-fake").ShouldBe(1);
        calls.IndexOf("dispose").ShouldBeLessThan(calls.IndexOf("collection-finish"));
        string[] workerEvents = EvidenceKinds(session.WorkerEvidence, session.RunId);
        workerEvents.Take(3).ShouldBe(["host-phase", "host-phase", "send:identity-ready"]);
        workerEvents.Where(kind => kind != "host-phase").ShouldBe(new[]
        {
            "send:identity-ready", "receive:baseline-ready", "send:prepared", "receive:release-once",
            "release-consumed", "send:completed", "receive:collection-complete", "protocol-complete-inconclusive"
        });
        EvidenceKinds(session.CollectorEvidence, session.RunId).ShouldBe(new[]
        {
            "receive:identity-ready", "send:baseline-ready", "receive:prepared", "send:release-once",
            "receive:completed", "send:collection-complete", "protocol-complete-inconclusive"
        });
        Assert.Throws<InvalidOperationException>(() => worker.WaitForRelease(CancellationToken.None));
        await Assert.ThrowsAsync<InvalidOperationException>(() => collector.RunAsync(TimeSpan.FromSeconds(5)));
        using var outcome = JsonDocument.Parse(File.ReadAllBytes(session.Outcome));
        outcome.RootElement.GetProperty("authorization").GetString().ShouldBe("NOT_AUTHORIZED");
        outcome.RootElement.GetProperty("runId").GetGuid().ShouldBe(session.RunId);
    }

    [Theory]
    [InlineData("selected-change", false)]
    [InlineData("adapter-change", false)]
    [InlineData("selected-error", false)]
    [InlineData("adapter-error", false)]
    [InlineData("selected-cancel", false)]
    [InlineData("adapter-cancel", false)]
    [InlineData("prepare", false)]
    [InlineData("cancel-prepare", false)]
    [InlineData("local-identity", false)]
    [InlineData("baseline", false)]
    [InlineData("invalid-baseline", false)]
    [InlineData("timeout", false)]
    [InlineData("identity", false)]
    [InlineData("wrong-run", false)]
    [InlineData("readback", true)]
    [InlineData("dispose", true)]
    [InlineData("final", true)]
    [InlineData("invalid-final", true)]
    [InlineData("collector-dispose", true)]
    public async Task Failures_StopWithoutRetryAndRetainEvidence(string failure, bool launched)
    {
        await using var session = new Session();
        await session.ConnectAsync();
        var calls = new List<string>();
        using var cancellation = new CancellationTokenSource();
        using var worker = new DiagnosticWorkerCoordination(session.Client, session.RunId, s_identity.Owner,
            session.WorkerJournal, TimeSpan.FromSeconds(15));
        WorkerIdentity expected = failure == "identity" ? s_identity with { Owner = new DiagnosticOwner(43, 123) } : s_identity;
        var collector = new DiagnosticCollectorCoordination(session.Server,
            failure == "wrong-run" ? Guid.NewGuid() : session.RunId, expected,
            session.CollectorJournal, new FakeCollector(calls)
            {
                Failure = failure,
                BadBaseline = failure == "invalid-baseline",
                BadFinal = failure == "invalid-final"
            });
        Task collect = collector.RunAsync(failure == "timeout" ? TimeSpan.FromMilliseconds(100) : TimeSpan.FromSeconds(15));
        Task<uint[]> run = Task.Run(() => new DiagnosticEvidenceRunner(() => new FakeBackend(calls)
        {
            BadReadback = failure == "readback",
            FailDispose = failure == "dispose",
            PreparedFailure = failure,
            Cancellation = cancellation,
            FailPrepare = failure == "prepare",
            BadIdentity = failure == "local-identity",
            OnPrepare = failure == "cancel-prepare" ? cancellation.Cancel : null
        }, coordination: worker).Run(session.Outcome, cancellation.Token));
        await Assert.ThrowsAnyAsync<Exception>(() => Task.WhenAll(run, collect).WaitAsync(TimeSpan.FromSeconds(30)));
        run.IsCompleted.ShouldBeTrue();
        collect.IsCompleted.ShouldBeTrue();
        calls.Count(call => call == "launch-fake").ShouldBe(launched ? 1 : 0);
        calls.Count(call => call == "dispose").ShouldBe(1);
        calls.Count(call => call == "collector-dispose").ShouldBe(1);
        EvidenceKinds(session.WorkerEvidence, session.RunId).Last().ShouldBe("failed");
        EvidenceKinds(session.CollectorEvidence, session.RunId).ShouldNotContain("protocol-complete-inconclusive");
        using var outcome = JsonDocument.Parse(File.ReadAllBytes(session.Outcome));
        outcome.RootElement.GetProperty("outcome").GetString().ShouldBe("THREW");
        outcome.RootElement.GetProperty("authorization").GetString().ShouldBe("NOT_AUTHORIZED");
        if (failure == "dispose") calls.ShouldNotContain("collection-finish");
        if (failure is "prepare" or "cancel-prepare" or "local-identity" or
            "selected-change" or "adapter-change" or "selected-error" or "adapter-error" or "selected-cancel" or "adapter-cancel")
        {
            calls.ShouldNotContain("baseline");
            EvidenceKinds(session.WorkerEvidence, session.RunId).ShouldNotContain("send:identity-ready");
            EvidenceKinds(session.CollectorEvidence, session.RunId).ShouldNotContain("send:release-once");
        }
        if (failure is "baseline" or "invalid-baseline" or "timeout")
        {
            calls.ShouldContain("prepare");
            EvidenceKinds(session.CollectorEvidence, session.RunId).ShouldNotContain("send:release-once");
        }
        if (failure.StartsWith("selected-", StringComparison.Ordinal) || failure.StartsWith("adapter-", StringComparison.Ordinal))
        {
            calls.Count(call => call == "identity").ShouldBe(2);
            calls.Count(call => call == "adapter").ShouldBe(failure is "selected-error" or "selected-cancel" ? 1 : 2);
            var selected = outcome.RootElement.GetProperty("selectedPrepared");
            var adapter = outcome.RootElement.GetProperty("adapterPrepared");
            selected.ValueKind.ShouldBe(failure == "selected-error" ? JsonValueKind.Null : JsonValueKind.Object);
            adapter.ValueKind.ShouldBe(failure is "selected-error" or "selected-cancel" or "adapter-error"
                ? JsonValueKind.Null : JsonValueKind.Object);
            if (failure == "selected-change") selected.GetProperty("NodeMask").GetUInt32().ShouldBe(2U);
            if (failure == "adapter-change") adapter.GetProperty("Pci").GetString().ShouldBe("changed");
            outcome.RootElement.GetProperty("errorType").GetString().ShouldBe(
                failure.EndsWith("-cancel", StringComparison.Ordinal) ? "System.OperationCanceledException" :
                failure.EndsWith("-error", StringComparison.Ordinal) ? "System.IO.IOException" : "System.InvalidOperationException");
        }
        if (failure == "local-identity") calls.ShouldNotContain("prepare");
        else calls.Count(call => call == "prepare").ShouldBe(1);
    }

    [Fact]
    public async Task CancellationDuringFakeLaunch_StillSynchronizesBeforeFailing()
    {
        await using var session = new Session();
        await session.ConnectAsync();
        var calls = new List<string>();
        using var cancellation = new CancellationTokenSource();
        using var worker = new DiagnosticWorkerCoordination(session.Client, session.RunId, s_identity.Owner,
            session.WorkerJournal, TimeSpan.FromSeconds(5));
        var collector = new DiagnosticCollectorCoordination(session.Server, session.RunId, s_identity,
            session.CollectorJournal, new FakeCollector(calls));
        Task collect = collector.RunAsync(TimeSpan.FromSeconds(5));
        Task<uint[]> run = Task.Run(() => new DiagnosticEvidenceRunner(() => new FakeBackend(calls)
        {
            OnLaunch = cancellation.Cancel
        }, coordination: worker).Run(session.Outcome, cancellation.Token));
        await Assert.ThrowsAnyAsync<Exception>(() => Task.WhenAll(run, collect).WaitAsync(TimeSpan.FromSeconds(8)));
        calls.Count(call => call == "launch-fake").ShouldBe(1);
        calls.Count(call => call == "sync-fake").ShouldBe(1);
        calls.ShouldNotContain("collection-finish");
    }

    [Fact]
    public async Task PrematureReleaseAndOversizedFramesAreRejectedAfterPreparationWithoutLaunch()
    {
        foreach (bool oversized in new[] { false, true })
        {
            await using var session = new Session();
            await session.ConnectAsync();
            var calls = new List<string>();
            using var worker = new DiagnosticWorkerCoordination(session.Client, session.RunId, s_identity.Owner,
                session.WorkerJournal, TimeSpan.FromSeconds(3));
            Task peer = Task.Run(async () =>
            {
                using var wire = new CoordinationWire(session.Server, session.RunId, session.CollectorJournal);
                await wire.ReceiveAsync<WorkerIdentity>("identity-ready", CancellationToken.None);
                if (oversized)
                {
                    byte[] prefix = new byte[4];
                    System.Buffers.Binary.BinaryPrimitives.WriteInt32LittleEndian(prefix, 16385);
                    await session.Server.WriteAsync(prefix);
                    await session.Server.FlushAsync();
                }
                else await wire.SendAsync("release-once", s_identity, CancellationToken.None);
            });
            Task<uint[]> run = Task.Run(() => new DiagnosticEvidenceRunner(() => new FakeBackend(calls),
                coordination: worker).Run(session.Outcome));
            await Assert.ThrowsAnyAsync<Exception>(() => Task.WhenAll(run, peer).WaitAsync(TimeSpan.FromSeconds(8)));
            calls.Count(call => call == "prepare").ShouldBe(1);
            calls.ShouldNotContain("launch-fake");
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task UnavailableEvidence_ClosesPeerWithoutLaunching(bool existingOutcome)
    {
        await using var session = new Session();
        await session.ConnectAsync();
        var calls = new List<string>();
        using var worker = new DiagnosticWorkerCoordination(session.Client, session.RunId, s_identity.Owner,
            session.WorkerJournal, TimeSpan.FromSeconds(3));
        var collector = new DiagnosticCollectorCoordination(session.Server, session.RunId, s_identity,
            session.CollectorJournal, new FakeCollector(calls));
        if (existingOutcome) File.WriteAllText(session.Outcome, "retain me");
        else session.WorkerJournal.Dispose();
        Task collect = collector.RunAsync(TimeSpan.FromSeconds(3));
        Task<uint[]> run = Task.Run(() => new DiagnosticEvidenceRunner(() => new FakeBackend(calls),
            coordination: worker).Run(session.Outcome));
        await Assert.ThrowsAnyAsync<Exception>(() => Task.WhenAll(run, collect).WaitAsync(TimeSpan.FromSeconds(6)));
        run.IsCompleted.ShouldBeTrue();
        collect.IsCompleted.ShouldBeTrue();
        calls.ShouldNotContain("prepare");
        calls.ShouldNotContain("launch-fake");
        if (existingOutcome) File.ReadAllText(session.Outcome).ShouldBe("retain me");
    }

    [Fact]
    public void ExistingEvidenceOrJournal_PreventsWorkerSetup()
    {
        string path = Path.Combine(Directory.GetCurrentDirectory(), "coordination-existing-" + Guid.NewGuid().ToString("N"));
        try
        {
            File.WriteAllText(path, "prior evidence");
            Assert.Throws<IOException>(() => new CoordinationJournal(path, Guid.NewGuid(), "worker"));
            bool created = false;
            var runner = new DiagnosticEvidenceRunner(() => { created = true; return new FakeBackend([]); });
            Assert.Throws<IOException>(() => runner.Run(path));
            created.ShouldBeFalse();
            File.ReadAllText(path).ShouldBe("prior evidence");
        }
        finally { File.Delete(path); }
    }

    private static string[] EvidenceKinds(string path, Guid runId)
    {
        using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        using var reader = new StreamReader(file);
        return reader.ReadToEnd().Split('\n', StringSplitOptions.RemoveEmptyEntries).Select((line, index) =>
        {
            using var document = JsonDocument.Parse(line);
            var root = document.RootElement;
            root.GetProperty("runId").GetGuid().ShouldBe(runId);
            root.GetProperty("sequence").GetInt32().ShouldBe(index + 1);
            root.GetProperty("authorization").GetString().ShouldBe("NOT_AUTHORIZED");
            return root.GetProperty("kind").GetString()!;
        }).ToArray();
    }
}
