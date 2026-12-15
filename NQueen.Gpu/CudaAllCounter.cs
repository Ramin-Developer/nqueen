using NQueen.Domain.Interfaces;

namespace NQueen.Gpu;

public sealed class CudaAllCounter : IGpuAllCounter
{
    public ulong Count(int boardSize, Action<double>? reportProgress, CancellationToken cancellation) =>
        CudaCounter.Count(boardSize, reportProgress, unique: false, cancellation);
}
