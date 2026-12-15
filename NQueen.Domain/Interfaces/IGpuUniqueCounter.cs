namespace NQueen.Domain.Interfaces;

/// <summary>Counts unique N-Queens solutions using an optional GPU backend.</summary>
public interface IGpuUniqueCounter
{
    ulong Count(int boardSize, Action<double>? reportProgress, CancellationToken cancellation);
}
