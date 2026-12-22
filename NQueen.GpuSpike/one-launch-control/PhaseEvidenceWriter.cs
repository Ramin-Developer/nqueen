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
            events = events.Select(entry => new
            {
                phase = entry.Phase.ToString(),
                boundary = entry.Boundary.ToString(),
                utc = entry.Utc,
                timestamp = entry.Timestamp
            }).ToArray()
        };

        using var file = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None);
        JsonSerializer.Serialize(file, document);
        file.Flush(flushToDisk: true);
    }
}
