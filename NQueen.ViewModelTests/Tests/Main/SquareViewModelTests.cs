using System.Windows.Media;

namespace NQueen.ViewModelTests.Tests.Main;

[Trait("Category", "ViewModel")]
public class SquareViewModelTests
{
    [Fact]
    public void SquareExposesPositionColorAndDefaultValues()
    {
        var square = new SquareViewModel(new Position(2, 3), Brushes.Brown);

        square.Position.ColumnIndex.ShouldBe(2);
        square.Position.RowIndex.ShouldBe(3);
        square.Color.ShouldBeSameAs(Brushes.Brown);
        square.Width.ShouldBe(12.0);
        square.Height.ShouldBe(12.0);
        square.ImagePath.ShouldBeEmpty();
        square.ToString().ShouldBe("2, 3");
    }

    [Fact]
    public void ChangingSquarePropertiesNotifiesOnlyWhenValuesChange()
    {
        var square = new SquareViewModel(new Position(0, 0), Brushes.Brown);
        var changes = new List<string?>();
        square.PropertyChanged += (_, e) => changes.Add(e.PropertyName);

        square.Width = 20;
        square.Width = 20;
        square.Height = 30;
        square.Height = 30;
        square.ImagePath = "queen.png";
        square.ImagePath = "queen.png";

        square.Width.ShouldBe(20);
        square.Height.ShouldBe(30);
        square.ImagePath.ShouldBe("queen.png");
        changes.ShouldBe([nameof(square.Width), nameof(square.Height), nameof(square.ImagePath)]);
    }
}
