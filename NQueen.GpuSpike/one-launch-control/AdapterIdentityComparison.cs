using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace NQueen.GpuSpike.OneLaunchControl;

internal readonly record struct AdapterIdentityObservation(Guid NvidiaUuid, ulong DxgiLuid, string Pci, int PhysicalFilter);

internal static class AdapterIdentityComparison
{
    internal static AdapterIdentityObservation Parse(string json)
    {
        using var document = JsonDocument.Parse(json);
        if (document.RootElement.ValueKind != JsonValueKind.Object)
            throw new InvalidOperationException("Adapter observation must be an object.");

        string? uuid = null, luid = null, pci = null;
        int? physical = null;
        var keys = new HashSet<string>(StringComparer.Ordinal);
        foreach (var property in document.RootElement.EnumerateObject())
        {
            if (!keys.Add(property.Name))
                throw new InvalidOperationException($"Duplicate adapter field: {property.Name}.");
            switch (property.Name)
            {
                case "uuid" when property.Value.ValueKind == JsonValueKind.String:
                    uuid = property.Value.GetString();
                    break;
                case "luid" when property.Value.ValueKind == JsonValueKind.String:
                    luid = property.Value.GetString();
                    break;
                case "pci" when property.Value.ValueKind == JsonValueKind.String:
                    pci = property.Value.GetString();
                    break;
                case "physical" when property.Value.ValueKind == JsonValueKind.Number && property.Value.TryGetInt32(out int value):
                    physical = value;
                    break;
                default:
                    throw new InvalidOperationException($"Unexpected or invalid adapter field: {property.Name}.");
            }
        }

        if (uuid is null || luid is null || string.IsNullOrWhiteSpace(pci) || physical != 0)
            throw new InvalidOperationException("Adapter observation has missing or invalid fields.");
        string uuidText = uuid.StartsWith("GPU-", StringComparison.OrdinalIgnoreCase) ? uuid[4..] : uuid;
        if (!Guid.TryParseExact(uuidText, "D", out Guid parsedUuid) || parsedUuid == Guid.Empty ||
            !string.Equals(uuidText, parsedUuid.ToString("D"), StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("Adapter UUID is invalid or nil.");
        if (!Regex.IsMatch(luid, @"\A0x[0-9a-f]{8}_0x[0-9a-f]{8}\z", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant) ||
            !uint.TryParse(luid.AsSpan(2, 8), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out uint high) ||
            !uint.TryParse(luid.AsSpan(13, 8), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out uint low))
            throw new InvalidOperationException("Adapter LUID is malformed.");
        ulong parsedLuid = ((ulong)high << 32) | low;
        if (parsedLuid == 0)
            throw new InvalidOperationException("Adapter LUID is zero.");
        return new AdapterIdentityObservation(parsedUuid, parsedLuid, pci, physical.Value);
    }

    internal static void Verify(AdapterIdentityObservation before, SelectedCudaIdentity selectedBefore,
        SelectedCudaIdentity selectedAfter, AdapterIdentityObservation after)
    {
        if (before.NvidiaUuid == Guid.Empty || before.DxgiLuid == 0 ||
            string.IsNullOrWhiteSpace(before.Pci) || before.PhysicalFilter != 0 ||
            after.NvidiaUuid == Guid.Empty || after.DxgiLuid == 0 ||
            string.IsNullOrWhiteSpace(after.Pci) || after.PhysicalFilter != 0)
            throw new InvalidOperationException("Adapter observation has missing or invalid fields.");
        if (selectedBefore.Uuid == Guid.Empty || selectedBefore.Luid == 0 || selectedBefore.NodeMask == 0 ||
            selectedAfter.Uuid == Guid.Empty || selectedAfter.Luid == 0 || selectedAfter.NodeMask == 0)
            throw new InvalidOperationException("Selected CUDA identity has missing or invalid fields.");
        if (before != after || selectedBefore != selectedAfter)
            throw new InvalidOperationException("Device identity changed between observations.");
        if (before.NvidiaUuid != selectedBefore.Uuid || before.DxgiLuid != selectedBefore.Luid)
            throw new InvalidOperationException("Selected CUDA identity does not match adapter observation.");
    }
}
