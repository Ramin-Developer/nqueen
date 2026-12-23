using System.Text.Json;
using NQueen.CpuDiagnostic;
using NQueen.GpuSpike.OneLaunchControl;

namespace NQueen.UnitTests.Tests.Solver;

public sealed class CpuEvidenceReservationTests : IDisposable
{
    private readonly string _directory;

    public CpuEvidenceReservationTests()
    {
        var root = new DirectoryInfo(AppContext.BaseDirectory);
        while (root is not null && !File.Exists(Path.Combine(root.FullName, "NQueen.slnx"))) root = root.Parent;
        if (root is null) throw new InvalidOperationException("Repository root not found.");
        _directory = Path.Combine(root.FullName, "Results", "reservation-test-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_directory);
    }

    [Theory]
    [InlineData("wrong-run")]
    [InlineData("wrong-kind")]
    [InlineData("prior-evidence")]
    [InlineData("empty")]
    [InlineData("duplicate")]
    public void Claim_RejectsStaleOrMismatchedContentWithoutChangingIt(string scenario)
    {
        Guid runId = Guid.NewGuid();
        string path = Path.Combine(_directory, "evidence");
        string text = scenario switch
        {
            "wrong-run" => JsonSerializer.Serialize(new { reservationRunId = Guid.NewGuid(), kind = "worker" }),
            "wrong-kind" => JsonSerializer.Serialize(new { reservationRunId = runId, kind = "outcome" }),
            "prior-evidence" => "{\"kind\":\"prior-outcome\"}",
            "empty" => "",
            _ => $"{{\"reservationRunId\":\"{runId}\",\"kind\":\"worker\",\"kind\":\"worker\"}}"
        };
        File.WriteAllText(path, text);
        Assert.ThrowsAny<Exception>(() => ChildEvidenceReservation.Claim(path, runId, "worker"));
        File.ReadAllText(path).ShouldBe(text);
    }

    [Fact]
    public void Claim_IsExclusiveAndSingleUse()
    {
        Guid runId = Guid.NewGuid();
        string path = Path.Combine(_directory, "worker");
        File.WriteAllText(path, JsonSerializer.Serialize(new { reservationRunId = runId, kind = "worker" }));
        using (var claimed = ChildEvidenceReservation.Claim(path, runId, "worker"))
        {
            claimed.Length.ShouldBe(0);
            Assert.Throws<IOException>(() => ChildEvidenceReservation.Claim(path, runId, "worker"));
        }
        Assert.Throws<InvalidOperationException>(() => ChildEvidenceReservation.Claim(path, runId, "worker"));
    }

    [Theory]
    [InlineData("send")]
    [InlineData("timeout")]
    [InlineData("returned")]
    public void Hold_RecordsAttemptEntryAndFailureWithoutClaimingTermination(string failure)
    {
        string path = Path.Combine(_directory, "worker.jsonl");
        using (var journal = new CoordinationJournal(path, Guid.NewGuid(), "cpu-worker"))
        {
            void Send()
            {
                Kinds(path).ShouldBe(["send:cpu-hold-ready"]);
                if (failure == "send") throw new IOException("fake send failed");
            }
            void Wait()
            {
                Kinds(path).ShouldBe(["send:cpu-hold-ready", "cpu-hold-entered"]);
                if (failure == "timeout") throw new OperationCanceledException("fake deadline");
            }
            var error = Assert.ThrowsAny<Exception>(() => CpuProtocolBootstrap.Hold(journal, Send, Wait));
            if (failure == "send") error.ShouldBeOfType<IOException>();
            else if (failure == "timeout") error.ShouldBeOfType<OperationCanceledException>();
            else error.ShouldBeOfType<InvalidOperationException>();
        }
        Kinds(path).ShouldBe(failure == "send"
            ? ["send:cpu-hold-ready", "cpu-hold-failed"]
            : ["send:cpu-hold-ready", "cpu-hold-entered", "cpu-hold-failed"]);
    }

    [Fact]
    public void InvalidOutcomeReservation_StopsBeforeBackendCreation()
    {
        Guid runId = Guid.NewGuid();
        string path = Path.Combine(_directory, "outcome.json");
        string prior = JsonSerializer.Serialize(new { reservationRunId = Guid.NewGuid(), kind = "outcome" });
        File.WriteAllText(path, prior);
        bool created = false;
        var runner = new DiagnosticEvidenceRunner(() =>
        {
            created = true;
            throw new InvalidOperationException("must not create a backend");
        }, reservedRunId: runId);
        Assert.Throws<InvalidOperationException>(() => runner.Run(path));
        created.ShouldBeFalse();
        File.ReadAllText(path).ShouldBe(prior);
    }

    [Fact]
    public void Hold_UnavailableJournalPreventsAcknowledgementAndWait()
    {
        using var journal = new CoordinationJournal(Path.Combine(_directory, "worker.jsonl"), Guid.NewGuid(), "cpu-worker");
        journal.Dispose();
        bool sent = false, waited = false;
        var error = Assert.Throws<AggregateException>(() => CpuProtocolBootstrap.Hold(journal,
            () => sent = true, () => waited = true));
        sent.ShouldBeFalse();
        waited.ShouldBeFalse();
        error.InnerExceptions.ShouldAllBe(exception => exception is ObjectDisposedException);
    }

    [Fact]
    public void Hold_PreservesSendAndFailureEvidenceErrors()
    {
        using var journal = new CoordinationJournal(Path.Combine(_directory, "worker.jsonl"), Guid.NewGuid(), "cpu-worker");
        var error = Assert.Throws<AggregateException>(() => CpuProtocolBootstrap.Hold(journal, () =>
        {
            journal.Dispose();
            throw new IOException("fake send failure");
        }, () => throw new InvalidOperationException("must not wait")));
        error.InnerExceptions[0].ShouldBeOfType<IOException>();
        error.InnerExceptions[1].ShouldBeOfType<ObjectDisposedException>();
    }

    private static string[] Kinds(string path)
    {
        using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        using var reader = new StreamReader(file);
        return reader.ReadToEnd().Split('\n', StringSplitOptions.RemoveEmptyEntries).Select(line =>
        {
            using var document = JsonDocument.Parse(line);
            document.RootElement.GetProperty("authorization").GetString().ShouldBe("NOT_AUTHORIZED");
            return document.RootElement.GetProperty("kind").GetString()!;
        }).ToArray();
    }

    public void Dispose() => Directory.Delete(_directory, recursive: true);
}
