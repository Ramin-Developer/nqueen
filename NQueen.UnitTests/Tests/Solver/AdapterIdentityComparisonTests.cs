using System.Text.Json;
using NQueen.GpuSpike.OneLaunchControl;

namespace NQueen.UnitTests.Tests.Solver;

[Trait("Category", "Solver")]
public class AdapterIdentityComparisonTests
{
    private const string Json = """{"uuid":"GPU-00112233-4455-6677-8899-aabbccddeeff","pci":"00000000:01:00.0","luid":"0x90abcdef_0x12345678","physical":0}""";
    private static readonly Guid s_uuid = Guid.Parse("00112233-4455-6677-8899-aabbccddeeff");
    private static readonly AdapterIdentityObservation s_adapter = new(s_uuid, 0x90abcdef12345678UL, "00000000:01:00.0", 0);
    private static readonly SelectedCudaIdentity s_selected = new(s_uuid, 0x90abcdef12345678UL, 1);

    [Fact]
    public void Parse_ConvertsAdapterProbeOutputAndCase()
    {
        AdapterIdentityComparison.Parse(Json).ShouldBe(s_adapter);
        string upper = Json.Replace("GPU-00112233-4455-6677-8899-aabbccddeeff", "00112233-4455-6677-8899-AABBCCDDEEFF")
            .Replace("0x90abcdef_0x12345678", "0X90ABCDEF_0X12345678");
        AdapterIdentityComparison.Parse(upper).ShouldBe(s_adapter);
    }

    [Theory]
    [InlineData("[]")]
    [InlineData("{}")]
    [InlineData("{\"uuid\":null,\"pci\":\"x\",\"luid\":\"0x00000000_0x00000001\",\"physical\":0}")]
    [InlineData("{\"uuid\":\"GPU-00000000-0000-0000-0000-000000000000\",\"pci\":\"x\",\"luid\":\"0x00000000_0x00000001\",\"physical\":0}")]
    [InlineData("{\"uuid\":\"00112233445566778899aabbccddeeff\",\"pci\":\"x\",\"luid\":\"0x00000000_0x00000001\",\"physical\":0}")]
    [InlineData("{\"uuid\":\" 00112233-4455-6677-8899-aabbccddeeff\",\"pci\":\"x\",\"luid\":\"0x00000000_0x00000001\",\"physical\":0}")]
    [InlineData("{\"uuid\":\"00112233-4455-6677-8899-aabbccddeeff\",\"pci\":\"x\",\"luid\":\"0x00000000_0x00000000\",\"physical\":0}")]
    [InlineData("{\"uuid\":\"00112233-4455-6677-8899-aabbccddeeff\",\"pci\":\"x\",\"luid\":\"0x0000000_0x00000001\",\"physical\":0}")]
    [InlineData("{\"uuid\":\"00112233-4455-6677-8899-aabbccddeeff\",\"pci\":\" \",\"luid\":\"0x00000000_0x00000001\",\"physical\":0}")]
    [InlineData("{\"uuid\":\"00112233-4455-6677-8899-aabbccddeeff\",\"pci\":\"x\",\"luid\":\"0x00000000_0x00000001\",\"physical\":false}")]
    [InlineData("{\"uuid\":\"00112233-4455-6677-8899-aabbccddeeff\",\"pci\":\"x\",\"luid\":\"0x00000000_0x00000001\",\"physical\":1}")]
    [InlineData("{\"uuid\":\"00112233-4455-6677-8899-aabbccddeeff\",\"pci\":\"x\",\"luid\":\"0x00000000_0x00000001\",\"physical\":0,\"physical\":0}")]
    [InlineData("{\"uuid\":\"00112233-4455-6677-8899-aabbccddeeff\",\"pci\":\"x\",\"luid\":\"0x00000000_0x00000001\",\"physical\":0,\"other\":1}")]
    public void Parse_RejectsInvalidOrAmbiguousObservations(string json) =>
        Assert.Throws<InvalidOperationException>(() => AdapterIdentityComparison.Parse(json));

    [Fact]
    public void Parse_RejectsMalformedJson() =>
        Assert.ThrowsAny<JsonException>(() => AdapterIdentityComparison.Parse("{"));

    [Fact]
    public void Verify_AcceptsMatchingSuppliedObservations() =>
        AdapterIdentityComparison.Verify(s_adapter, s_selected, s_selected, s_adapter);

    [Fact]
    public void Verify_ConnectsParsedAdapterToFakeNativeDeviceBytes()
    {
        var adapter = AdapterIdentityComparison.Parse(Json);
        var selected = SelectedCudaIdentityReader.Read(42, new FakeApi());
        AdapterIdentityComparison.Verify(adapter, selected, selected, adapter);
    }

    [Theory]
    [InlineData("uuid")]
    [InlineData("luid")]
    [InlineData("pci")]
    [InlineData("physical")]
    public void Verify_RejectsChangedAdapter(string field)
    {
        var after = field switch
        {
            "uuid" => s_adapter with { NvidiaUuid = Guid.NewGuid() },
            "luid" => s_adapter with { DxgiLuid = 2 },
            "pci" => s_adapter with { Pci = "other" },
            _ => s_adapter with { PhysicalFilter = 1 }
        };
        Assert.Throws<InvalidOperationException>(() => AdapterIdentityComparison.Verify(s_adapter, s_selected, s_selected, after));
    }

    [Theory]
    [InlineData("uuid")]
    [InlineData("luid")]
    [InlineData("mask")]
    public void Verify_RejectsChangedSelectedIdentity(string field)
    {
        var after = field switch
        {
            "uuid" => s_selected with { Uuid = Guid.NewGuid() },
            "luid" => s_selected with { Luid = 2 },
            _ => s_selected with { NodeMask = 2 }
        };
        Assert.Throws<InvalidOperationException>(() => AdapterIdentityComparison.Verify(s_adapter, s_selected, after, s_adapter));
    }

    [Fact]
    public void Verify_RejectsStableMismatchesAndDefaultValues()
    {
        var uuidMismatch = s_selected with { Uuid = Guid.NewGuid() };
        var luidMismatch = s_selected with { Luid = 2 };
        Assert.Throws<InvalidOperationException>(() => AdapterIdentityComparison.Verify(s_adapter, uuidMismatch, uuidMismatch, s_adapter));
        Assert.Throws<InvalidOperationException>(() => AdapterIdentityComparison.Verify(s_adapter, luidMismatch, luidMismatch, s_adapter));
        Assert.Throws<InvalidOperationException>(() => AdapterIdentityComparison.Verify(default, s_selected, s_selected, default));
        Assert.Throws<InvalidOperationException>(() => AdapterIdentityComparison.Verify(s_adapter, default, default, s_adapter));
        var noMask = s_selected with { NodeMask = 0 };
        Assert.Throws<InvalidOperationException>(() => AdapterIdentityComparison.Verify(s_adapter, noMask, noMask, s_adapter));
    }

    private sealed class FakeApi : ICudaIdentityApi
    {
        public int GetDeviceCount(out int count) { count = 1; return 0; }
        public int GetDevice(out int device, int ordinal) { device = 42; return 0; }
        public int GetUuid(byte[] uuid, int device)
        {
            Convert.FromHexString("00112233445566778899aabbccddeeff").CopyTo(uuid, 0);
            return 0;
        }
        public int GetLuid(byte[] luid, out uint nodeMask, int device)
        {
            Convert.FromHexString("78563412efcdab90").CopyTo(luid, 0);
            nodeMask = 1;
            return 0;
        }
    }
}
