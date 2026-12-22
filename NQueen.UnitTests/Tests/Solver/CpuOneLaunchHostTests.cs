using NQueen.GpuSpike.OneLaunchControl;

namespace NQueen.UnitTests.Tests.Solver;

[Trait("Category", "Solver")]
public class CpuOneLaunchHostTests
{
    [Fact]
    public void Run_ExecutesOneCpuGroupAndRejectsReuse()
    {
        var host = new CpuOneLaunchHost();
        uint[] values = host.Run();

        values.ShouldBe([.. Enumerable.Range(0, 32).Select(lane => (uint)(3 * lane + 7))]);
        Assert.Throws<InvalidOperationException>(() => host.Run());
    }

    [Fact]
    public void Run_PreCancelledHostCannotBeRetried()
    {
        var host = new CpuOneLaunchHost();
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();

        Assert.Throws<OperationCanceledException>(() => host.Run(cancellation.Token));
        Assert.Throws<InvalidOperationException>(() => host.Run());
    }

    [Fact]
    public void VerifyReadback_RejectsWrongValueAtEveryLane()
    {
        for (int lane = 0; lane < 32; lane++)
        {
            uint[] values = [.. Enumerable.Range(0, 32).Select(index => (uint)(3 * index + 7))];
            values[lane] = 0xDEADBEEF;

            var error = Assert.Throws<InvalidOperationException>(() => CpuOneLaunchHost.VerifyReadback(values));
            error.Message.ShouldContain($"lane {lane}");
        }
    }

    [Theory]
    [InlineData(0)]
    [InlineData(31)]
    [InlineData(33)]
    public void VerifyReadback_RejectsWrongLength(int length)
    {
        uint[] values = new uint[length];
        Assert.Throws<InvalidOperationException>(() => CpuOneLaunchHost.VerifyReadback(values));
    }
}
