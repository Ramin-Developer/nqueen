using System.Reflection;
using NQueen.GpuSpike.OneLaunchControl;

namespace NQueen.UnitTests.Tests.Solver;

[Trait("Category", "Solver")]
public class CudaOneLaunchHostTests
{
    [Fact]
    public void Run_IsLockedOnEveryAttempt()
    {
        var host = new CudaOneLaunchHost();

        for (int attempt = 0; attempt < 2; attempt++)
        {
            var error = Assert.Throws<InvalidOperationException>(() => host.Run());
            error.Message.ShouldContain("locked");
        }
    }

    [Fact]
    public void PrivatePrototype_IsLockedBeforeAdapterObservation()
    {
        MethodInfo method = typeof(CudaOneLaunchHost).GetMethod("RunCore", BindingFlags.NonPublic | BindingFlags.Static)
            ?? throw new InvalidOperationException("CUDA prototype method was not found.");
        bool observed = false;
        AdapterIdentityObservation Observe()
        {
            observed = true;
            throw new InvalidOperationException("Adapter observation must not run.");
        }

        var error = Assert.Throws<TargetInvocationException>(() =>
            method.Invoke(null, [(Func<AdapterIdentityObservation>)Observe, CancellationToken.None]));
        error.InnerException.ShouldBeOfType<InvalidOperationException>().Message.ShouldContain("locked");
        observed.ShouldBeFalse();
    }
}
