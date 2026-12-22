namespace NQueen.UnitTests.Tests.Domain;

public class SimulationResultsTests
{
    private static readonly ISolutionFormatter s_formatter = new SolutionFormatter();

    private static Solution MakeSolution(int id) => new([0, 1], s_formatter, id: id);

    [Fact]
    public void PreferredConstructor_KeepsExplicitTotal_NotInferred()
    {
        List<Solution> solutions = [MakeSolution(1), MakeSolution(2)];

        var results = new SimulationResults(solutions, totalSolutions: 100UL, ElapsedTimeInSec: 1.5);

        results.SolutionsCount.ShouldBe(100UL);
        results.IsTotalInferred.ShouldBeFalse();
        results.ElapsedTimeInSec.ShouldBe(1.5);
        results.Solutions.Count.ShouldBe(2);
    }

    [Fact]
    public void LegacyConstructor_InfersTotalFromList()
    {
        List<Solution> solutions = [MakeSolution(1), MakeSolution(2), MakeSolution(3)];

        var results = new SimulationResults(solutions, ElapsedTimeInSec: 0.25);

        results.SolutionsCount.ShouldBe(3UL);
        results.IsTotalInferred.ShouldBeTrue();
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Constructor_EnumeratesLazySolutionsOnce(bool inferTotal)
    {
        int enumerations = 0;
        var solution = MakeSolution(1);
        IEnumerable<Solution> LazySolutions()
        {
            enumerations++;
            if (enumerations == 1)
                yield return solution;
        }

        var results = inferTotal
            ? new SimulationResults(LazySolutions(), ElapsedTimeInSec: 0.25)
            : new SimulationResults(LazySolutions(), totalSolutions: 5UL, ElapsedTimeInSec: 0.25);

        enumerations.ShouldBe(1);
        results.Solutions.ShouldHaveSingleItem().ShouldBeSameAs(solution);
        results.SolutionsCount.ShouldBe(inferTotal ? 1UL : 5UL);
        results.IsTotalInferred.ShouldBe(inferTotal);
        results.IsTruncated.ShouldBe(!inferTotal);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Constructor_RetainsReadOnlySnapshot(bool inferTotal)
    {
        var first = MakeSolution(1);
        var second = MakeSolution(2);
        List<Solution> source = [first];
        var results = inferTotal
            ? new SimulationResults(source, ElapsedTimeInSec: 0.25)
            : new SimulationResults(source, totalSolutions: 3UL, ElapsedTimeInSec: 0.25);

        source.Add(second);
        var exposed = results.Solutions.ShouldBeAssignableTo<IList<Solution>>();
        exposed.IsReadOnly.ShouldBeTrue();
        Should.Throw<NotSupportedException>(() => exposed.Add(second));
        Should.Throw<NotSupportedException>(() => exposed.Clear());
        Should.Throw<NotSupportedException>(() => exposed[0] = second);

        results.Solutions.ShouldHaveSingleItem().ShouldBeSameAs(first);
        results.SolutionsCount.ShouldBe(inferTotal ? 1UL : 3UL);
        results.IsTotalInferred.ShouldBe(inferTotal);
        results.IsTruncated.ShouldBe(!inferTotal);
    }

    [Fact]
    public void IsTruncated_True_WhenTotalExceedsMaterializedList()
    {
        List<Solution> solutions = [MakeSolution(1)];

        var results = new SimulationResults(solutions, totalSolutions: 5UL, ElapsedTimeInSec: 0.1);

        results.IsTruncated.ShouldBeTrue();
    }

    [Fact]
    public void IsTruncated_False_WhenTotalMatchesListCount()
    {
        List<Solution> solutions = [MakeSolution(1), MakeSolution(2)];

        var results = new SimulationResults(solutions, totalSolutions: 2UL, ElapsedTimeInSec: 0.1);

        results.IsTruncated.ShouldBeFalse();
    }

    [Fact]
    public void Constructor_EmptySolutions_ProducesEmptyListAndZeroInferredCount()
    {
        var results = new SimulationResults([], ElapsedTimeInSec: 0.0);

        results.Solutions.ShouldBeEmpty();
        results.SolutionsCount.ShouldBe(0UL);
        results.IsTotalInferred.ShouldBeTrue();
    }
}
