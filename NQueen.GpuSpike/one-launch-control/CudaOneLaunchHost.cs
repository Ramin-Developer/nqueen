using ILGPU;
using ILGPU.Runtime;
using ILGPU.Runtime.Cuda;

namespace NQueen.GpuSpike.OneLaunchControl;

// Lets the supervised bootstrap recognise only RunCore's lock, never another failure.
internal sealed class CudaDiagnosticLockedException(string message) : InvalidOperationException(message);

internal sealed class CudaOneLaunchHost
{
    internal uint[] Run() => throw new InvalidOperationException(
        "CUDA diagnostic is locked pending completion, review and explicit risk acceptance.");

    internal static uint[] RunCore(string evidencePath, Func<AdapterIdentityObservation> observeAdapter,
        CancellationToken cancellation, ILaunchCoordination coordination, Guid reservedRunId)
    {
        if (IsLocked())
            throw new CudaDiagnosticLockedException("CUDA diagnostic prototype is locked.");

        ArgumentNullException.ThrowIfNull(coordination);
        return new DiagnosticEvidenceRunner(() => new CudaBackend(observeAdapter), coordination: coordination,
                reservedRunId: reservedRunId)
            .Run(evidencePath, cancellation);
    }

    private static bool IsLocked() => true;

    private sealed class CudaBackend : IOneLaunchBackend
    {
        private readonly Func<AdapterIdentityObservation> _observeAdapter;
        private Context? _context;
        private CudaDevice? _device;
        private Accelerator? _accelerator;
        private IDisposable? _output;
        private Action? _launch;
        private Func<uint[]>? _readback;

        internal CudaBackend(Func<AdapterIdentityObservation> observeAdapter)
        {
            if (IsLocked())
                throw new InvalidOperationException("CUDA diagnostic backend is locked.");
            _observeAdapter = observeAdapter;
        }

        public AdapterIdentityObservation ObserveAdapter() => _observeAdapter();

        public void SelectDevice()
        {
            _context = Context.Create(builder => builder.Cuda());
            if (_context.GetPreferredDevice(preferCPU: false) is not CudaDevice device ||
                !string.Equals(device.Name, "NVIDIA GeForce RTX 4060", StringComparison.Ordinal))
                throw new InvalidOperationException("The selected CUDA device is not the expected RTX 4060.");
            _device = device;
        }

        public SelectedCudaIdentity ReadSelectedIdentity() => SelectedCudaIdentityReader.Read(_device!);

        public void Prepare()
        {
            _accelerator = _device!.CreateAccelerator(_context!);
            uint[] initial = [.. Enumerable.Repeat(OneLaunchKernel.Sentinel, OneLaunchKernel.GroupSize)];
            var output = _accelerator.Allocate1D(initial);
            _output = output;
            var kernel = _accelerator.LoadStreamKernel<ArrayView<uint>>(OneLaunchKernel.Write);
            _launch = () => kernel(new KernelConfig(1, OneLaunchKernel.GroupSize), output.View);
            _readback = () => output.GetAsArray1D();
        }

        public void Launch() => _launch!();

        public void Synchronize() => _accelerator!.Synchronize();

        public uint[] Readback() => _readback!();

        public void Dispose()
        {
            try
            {
                _output?.Dispose();
            }
            finally
            {
                try { _accelerator?.Dispose(); }
                finally { _context?.Dispose(); }
            }
        }
    }
}
