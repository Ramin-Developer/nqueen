namespace NQueen.Domain.Context;

/// <summary>Progress notification payload pushed through the
/// <see cref="SimulationContext.OnProgress"/> sink. Consumers must account for
/// callbacks queued before a simulation is canceled.</summary>
public readonly record struct ProgressInfo(double Percent);
