using FluentAssertions;
using SentenceStudio.Services.Progress;

namespace SentenceStudio.UnitTests.Services.Progress;

public sealed class MountainLayoutTests
{
    [Theory]
    [InlineData(1), InlineData(2), InlineData(11), InlineData(12), InlineData(39), InlineData(40), InlineData(41), InlineData(1284), InlineData(1285), InlineData(4466), InlineData(20000)]
    public void EveryWordHasItsOwnPlaceInTheRoom(int words)
    {
        var layout = MountainLayout.For(words, 500, 396, 60);

        layout.Points.Should().HaveCount(words);
        layout.Points.Should().OnlyContain(point => point.X >= layout.Radius - 0.01 && point.X <= 500 - layout.Radius + 0.01
            && point.Y >= layout.Radius - 0.01 && point.Y <= 396 - layout.Radius + 0.01);
        for (var at = 0; at < words; at++)
            layout.Nearest(layout.Points[at].X, layout.Points[at].Y, 24).Should().Be(at);
    }

    [Theory]
    [InlineData(12), InlineData(11), InlineData(41), InlineData(47), InlineData(1285)]
    public void ARowAlwaysLiesInTheGapsOfTheOneUnderIt(int words)
    {
        var layout = MountainLayout.For(words, 500, 396, 60);
        var rows = layout.Points.GroupBy(point => Math.Round(point.Y, 3)).OrderByDescending(row => row.Key).Select(row => row.ToList()).ToList();

        for (var at = 1; at < rows.Count; at++)
        {
            var offset = Math.Abs(rows[at][0].X - rows[at - 1][0].X) / layout.Spacing;
            (offset % 1).Should().BeApproximately(0.5, 0.001);
            rows[at].Count.Should().BeLessThan(rows[at - 1].Count);
        }
    }

    [Fact]
    public void TwelveWordsStandInRowsOfFiveFourAndThree() =>
        MountainLayout.For(12, 500, 396, 60).Points.GroupBy(point => Math.Round(point.Y, 3)).Select(row => row.Count()).Should().Equal(5, 4, 3);

    [Fact]
    public void WithoutWordsOrRoomThereIsNothing()
    {
        MountainLayout.For(0, 500, 396, 60).Points.Should().BeEmpty();
        MountainLayout.For(12, 0, 396, 60).Points.Should().BeEmpty();
        MountainLayout.For(12, 500, 396, 60).Nearest(5, 5, 24).Should().Be(-1);
    }
}
