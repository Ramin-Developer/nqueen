namespace NQueen.ViewModelTests.Tests.Main;

[Trait("Category", "Chessboard")]
public class ChessboardViewModelTests
{
    private static ChessboardViewModel CreateChessboard(double windowSize = 800) => new()
    {
        WindowWidth = windowSize,
        WindowHeight = windowSize,
    };

    [Fact]
    public void ObservableProperties_ShouldInitializeAndNotifyOnlyOnChanges()
    {
        var chessboard = new ChessboardViewModel();
        chessboard.Squares.ShouldBeEmpty();
        chessboard.WindowWidth.ShouldBe(0);
        chessboard.WindowHeight.ShouldBe(0);
        chessboard.BoardDimension.ShouldBe(0);

        var changes = new List<string?>();
        chessboard.PropertyChanged += (_, e) => changes.Add(e.PropertyName);
        var squares = new System.Collections.ObjectModel.ObservableCollection<SquareViewModel>();
        chessboard.Squares = squares;
        chessboard.Squares = squares;
        chessboard.WindowWidth = 640;
        chessboard.WindowWidth = 640;
        chessboard.WindowHeight = 480;
        chessboard.WindowHeight = 480;
        chessboard.BoardDimension = 4;
        chessboard.BoardDimension = 4;

        chessboard.Squares.ShouldBeSameAs(squares);
        changes.ShouldBe([nameof(chessboard.Squares), nameof(chessboard.WindowWidth),
            nameof(chessboard.WindowHeight), nameof(chessboard.BoardDimension)]);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(4)]
    [InlineData(8)]
    [InlineData(10)]
    [InlineData(15)]
    public void CreateSquares_ShouldPopulateBoardSizeSquaredSquares(int boardSize)
    {
        // Arrange
        var chessboard = CreateChessboard();

        // Act
        chessboard.CreateSquares(boardSize);

        // Assert: the layout dimension and the populated squares must always agree,
        // otherwise the UniformGrid would lay squares out against the wrong dimension.
        chessboard.BoardDimension.ShouldBe(boardSize);
        chessboard.Squares.Count.ShouldBe(boardSize * boardSize);
        chessboard.Squares.Count.ShouldBe(chessboard.BoardDimension * chessboard.BoardDimension);
    }

    [Fact]
    public void CreateSquares_ShouldKeepDimensionAndSquaresConsistent_AcrossResizes()
    {
        // Arrange
        var chessboard = CreateChessboard();

        // Act & Assert: rebuilding for different sizes in sequence must always leave the
        // dimension and square count in agreement (guards the distortion regression).
        foreach (var size in new[] { 8, 4, 12, 1, 10 })
        {
            chessboard.CreateSquares(size);

            chessboard.BoardDimension.ShouldBe(size);
            chessboard.Squares.Count.ShouldBe(size * size);
        }
    }

    [Fact]
    public void PlaceQueens_ShouldReplaceAndClearPreviousPositions()
    {
        var chessboard = CreateChessboard();
        chessboard.CreateSquares(4);
        var oldSquare = chessboard.Squares.Single(s => s.Position.ColumnIndex == 0 && s.Position.RowIndex == 1);
        var newSquare = chessboard.Squares.Single(s => s.Position.ColumnIndex == 2 && s.Position.RowIndex == 3);

        chessboard.PlaceQueens([new Position(0, 1)]);
        oldSquare.ImagePath.ShouldBe(chessboard.QueenImagePath);

        chessboard.PlaceQueens([new Position(2, 3)]);
        string.IsNullOrEmpty(oldSquare.ImagePath).ShouldBeTrue();
        newSquare.ImagePath.ShouldBe(chessboard.QueenImagePath);

        chessboard.PlaceQueens([]);
        chessboard.Squares.ShouldAllBe(s => string.IsNullOrEmpty(s.ImagePath));
    }
}
