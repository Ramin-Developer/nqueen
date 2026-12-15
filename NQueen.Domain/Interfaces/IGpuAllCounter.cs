namespace NQueen.Domain.Interfaces;

/// <summary>Counts all N-Queens solutions using an optional GPU backend.</summary>
public interface IGpuAllCounter
{
    ulong Count(int boardSize, Action<double>? reportProgress, CancellationToken cancellation);
}
