using ILGPU.Runtime.Cuda;
using NQueen.GpuSpike.OneLaunchControl;

namespace NQueen.UnitTests.Tests.Solver;

[Trait("Category", "Solver")]
public class SelectedCudaIdentityTests
{
    [Fact]
    public void Read_UsesSelectedHandleAndConvertsNativeBytes()
    {
        var api = new FakeApi();
        var identity = SelectedCudaIdentityReader.Read(42, api);

        identity.Uuid.ShouldBe(Guid.Parse("00112233-4455-6677-8899-aabbccddeeff"));
        identity.Luid.ShouldBe(0x90abcdef12345678UL);
        identity.NodeMask.ShouldBe(1u);
        api.Calls.ShouldBe(["count", "device:0", "uuid:42", "luid:42"]);
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(0)]
    [InlineData(2)]
    public void Read_RejectsAmbiguousDeviceCount(int count)
    {
        var api = new FakeApi { Count = count };
        Assert.Throws<InvalidOperationException>(() => SelectedCudaIdentityReader.Read(42, api));
        api.Calls.ShouldBe(["count"]);
    }

    [Fact]
    public void Read_RejectsDifferentSelectedHandleBeforeIdentityQuery()
    {
        var api = new FakeApi { Device = 7 };
        Assert.Throws<InvalidOperationException>(() => SelectedCudaIdentityReader.Read(42, api));
        api.Calls.ShouldBe(["count", "device:0"]);
    }

    [Theory]
    [InlineData("count", 1)]
    [InlineData("device", 2)]
    [InlineData("uuid", 3)]
    [InlineData("luid", 4)]
    public void Read_StopsOnEachNativeError(string failedFunction, int expectedCalls)
    {
        var api = new FakeApi { Failure = failedFunction };
        var error = Assert.Throws<InvalidOperationException>(() => SelectedCudaIdentityReader.Read(42, api));
        error.Message.ShouldContain("status 99");
        api.Calls.Count.ShouldBe(expectedCalls);
    }

    [Theory]
    [InlineData("uuid")]
    [InlineData("luid")]
    [InlineData("node")]
    public void Read_RejectsEmptyIdentityFields(string missing)
    {
        var api = new FakeApi { Empty = missing };
        Assert.Throws<InvalidOperationException>(() => SelectedCudaIdentityReader.Read(42, api));
    }

    [Theory]
    [InlineData("0100000000000000", 1UL)]
    [InlineData("0000000001000000", 0x100000000UL)]
    public void Read_AcceptsEitherNonzeroLuidHalf(string bytes, ulong expected)
    {
        var api = new FakeApi { LuidBytes = Convert.FromHexString(bytes) };
        SelectedCudaIdentityReader.Read(42, api).Luid.ShouldBe(expected);
    }

    [Fact]
    public void Read_RejectsInvalidInputsBeforeCallingApi()
    {
        var api = new FakeApi();
        Assert.Throws<ArgumentOutOfRangeException>(() => SelectedCudaIdentityReader.Read(-1, api));
        Assert.Throws<ArgumentNullException>(() => SelectedCudaIdentityReader.Read(42, null!));
        Assert.Throws<ArgumentNullException>(() => SelectedCudaIdentityReader.Read((CudaDevice)null!));
        api.Calls.ShouldBeEmpty();
    }

    private sealed class FakeApi : ICudaIdentityApi
    {
        public int Count { get; init; } = 1;
        public int Device { get; init; } = 42;
        public string? Failure { get; init; }
        public string? Empty { get; init; }
        public byte[] LuidBytes { get; init; } = Convert.FromHexString("78563412efcdab90");
        public List<string> Calls { get; } = [];

        public int GetDeviceCount(out int count)
        {
            Calls.Add("count");
            count = Count;
            return Failure == "count" ? 99 : 0;
        }

        public int GetDevice(out int device, int ordinal)
        {
            Calls.Add($"device:{ordinal}");
            device = Device;
            return Failure == "device" ? 99 : 0;
        }

        public int GetUuid(byte[] uuid, int device)
        {
            Calls.Add($"uuid:{device}");
            if (Empty != "uuid")
                Convert.FromHexString("00112233445566778899aabbccddeeff").CopyTo(uuid, 0);
            return Failure == "uuid" ? 99 : 0;
        }

        public int GetLuid(byte[] luid, out uint nodeMask, int device)
        {
            Calls.Add($"luid:{device}");
            if (Empty != "luid")
                LuidBytes.CopyTo(luid, 0);
            nodeMask = Empty == "node" ? 0u : 1u;
            return Failure == "luid" ? 99 : 0;
        }
    }
}
