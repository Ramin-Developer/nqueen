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
    public void Prototype_IsLockedBeforeAdapterObservation()
    {
        bool observed = false;
        string evidencePath = Path.Combine(Path.GetTempPath(), $"nqueen-locked-{Guid.NewGuid():N}.json");
        AdapterIdentityObservation Observe()
        {
            observed = true;
            throw new InvalidOperationException("Adapter observation must not run.");
        }

        var error = Assert.Throws<CudaDiagnosticLockedException>(() =>
            CudaOneLaunchHost.RunCore(evidencePath, Observe, CancellationToken.None, null!, Guid.NewGuid()));
        error.Message.ShouldContain("locked");
        observed.ShouldBeFalse();
        File.Exists(evidencePath).ShouldBeFalse();
    }

    [Fact]
    public void RealBackend_ConstructorIsLocked()
    {
        Type backend = typeof(CudaOneLaunchHost).GetNestedType("CudaBackend", BindingFlags.NonPublic)
            ?? throw new InvalidOperationException("CUDA backend was not found.");
        ConstructorInfo constructor = backend.GetConstructors(BindingFlags.Instance | BindingFlags.NonPublic).Single();
        Func<AdapterIdentityObservation> observe = () => throw new InvalidOperationException("Must not observe.");
        var error = Assert.Throws<TargetInvocationException>(() => constructor.Invoke([observe]));
        error.InnerException.ShouldBeOfType<InvalidOperationException>().Message.ShouldContain("locked");
    }
}
