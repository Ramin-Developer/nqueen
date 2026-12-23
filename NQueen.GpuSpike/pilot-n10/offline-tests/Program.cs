using System.Text.Json;
using NQueen.GpuSpike.OneLaunchControl;

Guid uuid = Guid.Parse("05e61069-8e06-35a1-13c0-e7fc0516e217");
var identity = new SelectedCudaIdentity(uuid, 123, 1);
PilotEvidence.VerifyIdentity(identity, identity, uuid);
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
    catch (IOException) { return; }
    throw new Exception("Invalid input was accepted.");
}
