using System.Text.Json;

namespace NQueen.GpuSpike.OneLaunchControl;

internal static class PhaseEvidenceWriter
{
    internal static void WriteNew(string path, OneLaunchOrchestrator host)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        ArgumentNullException.ThrowIfNull(host);

        PhaseEvent[] events = host.Events;
        var document = new
        {
            kind = "HOST_PHASE_SNAPSHOT",
            assessment = "INCONCLUSIVE",
            authorization = "NOT_AUTHORIZED",
            timestampFrequency = host.TimestampFrequency,
            events = FormatEvents(events)
        };

        using var file = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None);
        JsonSerializer.Serialize(file, document);
        file.Flush(flushToDisk: true);
    }

    internal static void WriteOutcome(FileStream file, OneLaunchOrchestrator? host, uint[]? values, Exception? error)
    {
        var readback = host?.ReadbackSnapshot;
        var identity = host?.IdentitySnapshot;
        var document = new
        {
            kind = "HOST_OUTCOME_SNAPSHOT",
            runId = host?.CoordinationRunId,
            assessment = "INCONCLUSIVE",
            authorization = "NOT_AUTHORIZED",
            outcome = error is null ? "RETURNED" : "THREW",
            errorType = error?.GetType().FullName,
            values,
            readbackLength = readback?.Length,
            readbackValues = readback?.Values,
            adapterBefore = identity?.AdapterBefore,
            selectedBefore = identity?.SelectedBefore,
            selectedPrepared = host?.PreparedIdentitySnapshot.Selected,
            adapterPrepared = host?.PreparedIdentitySnapshot.Adapter,
            selectedAfter = identity?.SelectedAfter,
            adapterAfter = identity?.AdapterAfter,
            timestampFrequency = host?.TimestampFrequency,
            events = FormatEvents(host?.Events ?? [])
        };
        JsonSerializer.Serialize(file, document);
        file.Flush(flushToDisk: true);
    }

    private static object[] FormatEvents(PhaseEvent[] events) => events.Select(entry => (object)new
    {
        phase = entry.Phase.ToString(),
        boundary = entry.Boundary.ToString(),
        utc = entry.Utc,
        timestamp = entry.Timestamp
    }).ToArray();
}
