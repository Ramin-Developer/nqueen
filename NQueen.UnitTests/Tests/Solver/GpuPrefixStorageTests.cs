namespace NQueen.UnitTests.Tests.Solver;

[Trait("Category", "Solver")]
public class GpuPrefixStorageTests
{
    [Theory]
    [InlineData(10, 2)]
    [InlineData(10, 5)]
    [InlineData(10, 9)]
    public void GeneratedBoards_ContainExactlyTheOccupiedPrefixRows(int n, int depth)
    {
        var tasks = GpuTaskSetTestHelper.CreateTasks(n, depth);
        var states = tasks.States;
        var boards = tasks.Boards;
        int count = tasks.Metadata.Length / 5;
        count.ShouldBeGreaterThan(0);
        boards.Length.ShouldBe(count * depth);
        states.Length.ShouldBe(count * 3);
        for (int task = 0; task < count; task++)
        {
            ulong columns = 0, down = 0, up = 0;
            for (int row = 0; row < depth; row++)
            {
                uint bit = boards[task * depth + row];
                (bit != 0 && (bit & (bit - 1)) == 0).ShouldBeTrue();
                columns |= bit;
                down |= (ulong)bit << row;
                up |= (ulong)bit << (n - 1 - row);
            }
            states[task * 3].ShouldBe(columns);
            states[task * 3 + 1].ShouldBe(down);
            states[task * 3 + 2].ShouldBe(up);
        }
    }
}
