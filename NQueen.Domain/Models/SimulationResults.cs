namespace NQueen.Domain.Models;

public class SimulationResults
{
    // Preferred constructor: pass the real totalSolutions even if 'solutions' is truncated.
    public SimulationResults(IEnumerable<Solution> solutions,
        ulong totalSolutions, double ElapsedTimeInSec)
        : this(solutions, (ulong?)totalSolutions, ElapsedTimeInSec)
    { }

    // Legacy constructor (kept): total inferred from the (possibly truncated) solutions list.
    public SimulationResults(IEnumerable<Solution> solutions, double ElapsedTimeInSec)
        : this(solutions, null, ElapsedTimeInSec)
    { }

    /// <summary>A read-only snapshot of the retained solution references.</summary>
    public IReadOnlyList<Solution> Solutions { get; }

    public ulong SolutionsCount { get; }

    /// <summary>Whether the count was inferred from retained solutions rather than supplied as a total.</summary>
    public bool IsTotalInferred { get; }

    public double ElapsedTimeInSec { get; }

    public bool IsTruncated => SolutionsCount > (ulong)Solutions.Count;

    private SimulationResults(IEnumerable<Solution> solutions,
        ulong? totalSolutions, double ElapsedTimeInSec)
    {
        var list = solutions.ToList();
        Solutions = list.AsReadOnly();
        SolutionsCount = totalSolutions ?? (ulong)list.Count;
        this.ElapsedTimeInSec = ElapsedTimeInSec;
        IsTotalInferred = !totalSolutions.HasValue;
    }
}
