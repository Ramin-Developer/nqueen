using System.Text.Json;
using NQueen.GpuSpike.OneLaunchControl;

Guid uuid = Guid.Parse("05e61069-8e06-35a1-13c0-e7fc0516e217");
var identity = new SelectedCudaIdentity(uuid, 123, 1);
var adapter = new AdapterIdentityObservation(uuid, 123, "00000000:01:00.0", 0);
PilotEvidence.VerifyIdentity(identity, identity, uuid);
PilotAdapterIdentity.VerifyMatch(adapter, identity);
PilotAdapterIdentity.Verify(adapter, identity, identity, adapter);
Reject(() => PilotAdapterIdentity.VerifyMatch(adapter, identity with { Uuid = Guid.NewGuid() }));
Reject(() => PilotAdapterIdentity.VerifyMatch(adapter, identity with { Luid = 124 }));
Reject(() => PilotAdapterIdentity.Verify(adapter, identity, identity, adapter with { Pci = "00000000:02:00.0" }));
Reject(() => PilotEvidence.VerifyIdentity(identity, identity with { Uuid = Guid.NewGuid() }, uuid));
Reject(() => PilotEvidence.VerifyIdentity(identity, identity with { Luid = 124 }, uuid));
Reject(() => PilotEvidence.VerifyIdentity(identity, identity with { NodeMask = 2 }, uuid));
Reject(() => PilotEvidence.VerifyIdentity(identity with { Luid = 0 }, identity with { Luid = 0 }, uuid));
Reject(() => PilotEvidence.VerifyIdentity(identity with { NodeMask = 0 }, identity with { NodeMask = 0 }, uuid));
Reject(() => PilotEvidence.VerifyIdentity(identity, identity, Guid.NewGuid()));

string directory = Path.Combine(Path.GetTempPath(), "nqueen-evidence-" + Guid.NewGuid().ToString("N"));
Directory.CreateDirectory(directory);
try
{
    PilotEvidence.WriteIdentity(directory, identity);
    using var doc = JsonDocument.Parse(File.ReadAllText(Path.Combine(directory, "selected-device.json")));
    if (doc.RootElement.GetProperty("Uuid").GetGuid() != uuid || doc.RootElement.GetProperty("Luid").GetUInt64() != 123)
        throw new Exception("Identity evidence mismatch.");
    Reject(() => PilotEvidence.WriteIdentity(directory, identity));
    PilotAdapterIdentity.Write(directory, "before", adapter);
    using var adapterDoc = JsonDocument.Parse(File.ReadAllText(Path.Combine(directory, "adapter-before.json")));
    var savedAdapter = adapterDoc.RootElement.GetProperty("observation");
    if (savedAdapter.GetProperty("NvidiaUuid").GetGuid() != uuid ||
        savedAdapter.GetProperty("DxgiLuid").GetUInt64() != 123 ||
        adapterDoc.RootElement.GetProperty("monotonicTimestamp").GetInt64() <= 0 ||
        adapterDoc.RootElement.GetProperty("timestampFrequency").GetInt64() <= 0)
        throw new Exception("Adapter evidence mismatch.");
    Reject(() => PilotAdapterIdentity.Write(directory, "before", adapter));
    Reject(() => PilotAdapterIdentity.Write(directory, "invalid", adapter));
    PilotEvidence.Capture(directory, "device-map", new[] { 1, 2 }, new[] { 1, 2 });
    if (!File.ReadAllBytes(Path.Combine(directory, "device-map.bin")).AsSpan().SequenceEqual(new byte[] { 1, 0, 0, 0, 2, 0, 0, 0 }))
        throw new Exception("Readback evidence mismatch.");
    Reject(() => PilotEvidence.Capture(directory, "device-map", new[] { 1 }, new[] { 1 }));
    Reject(() => PilotEvidence.Capture(directory, "mismatch", new[] { 1 }, new[] { 2 }));
    Reject(() => PilotEvidence.Capture(directory, "length", new[] { 1 }, Array.Empty<int>()));
}
finally
{
    Directory.Delete(directory, recursive: true);
}
Console.WriteLine("PASS: CPU-only identity and readback checks");

static void Reject(Action action)
{
    try { action(); }
    catch (InvalidOperationException) { return; }
    catch (ArgumentException) { return; }
    catch (IOException) { return; }
    throw new Exception("Invalid input was accepted.");
}
