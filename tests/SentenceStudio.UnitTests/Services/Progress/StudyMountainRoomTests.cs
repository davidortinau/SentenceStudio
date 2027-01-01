using FluentAssertions;
using SentenceStudio.Services.Progress;
using Xunit;

namespace SentenceStudio.UnitTests.Services.Progress;

/// <summary>Today's mountain beside a phone's header, where one of the text's lines is long.</summary>
public sealed class StudyMountainRoomTests
{
    private const double Row = 366;
    private const double Height = 99;

    /// <summary>The language, the counts and the accuracy, as a phone of 390 has them in Korean.</summary>
    private static StudyMountainRoom.Line[] Lines(double counts) => [new(86, 8, 36), new(153, 50, 70), new(counts, 50, 70), new(109, 76, 96)];

    [Fact]
    public void ALongLineOfCounts_LeavesRoomOverIt_ClearOfEveryLine()
    {
        var room = StudyMountainRoom.BesideHeader(Row, Height, 1, Lines(318))!;
        (room.Top, room.Height, room.IsLow).Should().Be((0, 46, true));
        room.Width.Should().BeApproximately(46 / 0.866 * 1.5, 0.01);
        room.Free.Should().Be(Row - 86 - StudyMountainRoom.Gap);
        foreach (var line in Lines(318))
            (line.Right + StudyMountainRoom.Gap <= Row - room.Width || line.Top >= room.Top + room.Height || line.Bottom <= room.Top)
                .Should().BeTrue($"the line that ends at {line.Right} is not touched");
    }

    [Fact]
    public void ShortLines_KeepTheWholeHeight()
    {
        var room = StudyMountainRoom.BesideHeader(Row, Height, 1, Lines(228))!;
        (room.Width, room.Height).Should().Be(StudyMountainRoom.BesideHeader(Row, 228, Height, 1)!.Value);
        (room.Top, room.IsLow).Should().Be((0, false));
    }

    /// <summary>The first day: the language and the counts, and no accuracy yet.</summary>
    [Theory]
    [InlineData(366, 58)]
    [InlineData(319, 58)]
    [InlineData(366, 40)]
    public void TwoLines_HaveALowMountainBesideThemAll(double row, double height)
    {
        StudyMountainRoom.Line[] lines = [new(120, 0, 34), new(171, 36, height)];
        var room = StudyMountainRoom.BesideHeader(row, height, 1, lines)!;
        (room.Top, room.Height, room.IsLow).Should().Be((0, height, true));
        room.Width.Should().BeApproximately(height / 0.866 * 1.5, 0.01);
        (171 + StudyMountainRoom.Gap + room.Width).Should().BeLessThanOrEqualTo(row);
        StudyMountainRoom.BesideHeader(row, height, 1.31, lines).Should().BeNull("large text has the whole row");
        StudyMountainRoom.BesideHeader(row, 39, 1, [new(120, 0, 39)]).Should().BeNull("39 are too few");
    }

    [Fact]
    public void NoRoom_OrLargeText_IsNone()
    {
        StudyMountainRoom.BesideHeader(Row, Height, 1.31, Lines(318)).Should().BeNull();
        StudyMountainRoom.BesideHeader(Row, Height, 1, [new(330, 8, 36), new(318, 50, 70)]).Should().BeNull("every line is long");
        StudyMountainRoom.BesideHeader(Row, 70, 1, [new(86, 0, 28), new(318, 32, 54)]).Should().BeNull("28 pixels are too few");
        StudyMountainRoom.BesideHeader(Row, Height, 1, []).Should().BeNull();
    }
}
