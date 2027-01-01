using SentenceStudio.Native;

namespace SentenceStudio.Native.Tests;

/// <summary>
/// Choose My Own activity columns: the source col-6 col-md-4 col-lg-3 widths at the
/// default text size, and fewer columns as text grows (AF-D11 follow-up: iPad at the
/// largest accessibility size kept four columns and broke labels mid-word).
/// </summary>
public sealed class NativeAdaptiveLayoutTests
{
    [Theory]
    // Default text: the source breakpoints, never one column.
    [InlineData(320, 1.0, 2)]
    [InlineData(402, 1.0, 2)]
    [InlineData(767, 1.0, 2)]
    [InlineData(768, 1.0, 3)]
    [InlineData(991, 1.0, 3)]
    [InlineData(992, 1.0, 4)]
    [InlineData(1366, 1.0, 4)]
    // Smaller text never adds columns.
    [InlineData(700, 0.85, 2)]
    [InlineData(900, 0.85, 3)]
    // iPad portrait (1032 pt): xxLarge (21/17), xxxLarge (23/17), AX1 (28/17), AX5 (53/17).
    [InlineData(1032, 21.0 / 17, 3)]
    [InlineData(1032, 23.0 / 17, 2)]
    [InlineData(1032, 28.0 / 17, 2)]
    [InlineData(1032, 53.0 / 17, 2)]
    // iPad mini portrait (744 pt) at AX5.
    [InlineData(744, 53.0 / 17, 1)]
    // iPhone (402 pt): xxLarge keeps two columns, xxxLarge and larger use one.
    [InlineData(402, 21.0 / 17, 2)]
    [InlineData(402, 23.0 / 17, 1)]
    // The app's 150% text size on an iPad landscape window.
    [InlineData(1366, 1.5, 3)]
    // Android: a Pixel tablet at 200% system font scale.
    [InlineData(1280, 2.0, 2)]
    public void ColumnsFollowWidthAndTextScale(double width, double textScale, int columns) =>
        Assert.Equal(columns, NativeAdaptiveLayout.ActivityColumns(width, textScale));

    [Theory]
    [InlineData(double.NaN)]
    [InlineData(double.PositiveInfinity)]
    [InlineData(0)]
    [InlineData(-2)]
    public void InvalidScalesCountAsTheDefaultTextSize(double textScale)
    {
        Assert.Equal(4, NativeAdaptiveLayout.ActivityColumns(1032, textScale));
        Assert.Equal(1032, NativeAdaptiveLayout.EffectiveWidth(1032, textScale));
    }

    // The Settings scope row (All languages | Korean | Spanish) on a phone: the window less
    // the page and card padding (64). Widths observed on the session emulator (411 dp wide).
    [Theory]
    // A 411 dp phone at the default text size: the English row fits, as measured (110 of 116).
    [InlineData(347, 1.0, true, "All languages", "Korean", "Spanish")]
    // A 393 dp phone: "All languages" with its check mark is wider than a third of the row.
    [InlineData(329, 1.0, false, "All languages", "Korean", "Spanish")]
    // Larger text cuts "All languages" (seen at 150%: "All lang...").
    [InlineData(347, 1.15, false, "All languages", "Korean", "Spanish")]
    [InlineData(347, 1.5, false, "All languages", "Korean", "Spanish")]
    // Korean labels are shorter: whole at 150%, not at 200%.
    [InlineData(347, 1.5, true, "모든 언어", "한국어", "스페인어")]
    [InlineData(347, 2.0, false, "모든 언어", "한국어", "스페인어")]
    // The tablet's 360 dp list pane.
    [InlineData(296, 1.0, false, "All languages", "Korean", "Spanish")]
    [InlineData(296, 1.0, true, "모든 언어", "한국어", "스페인어")]
    // More languages make narrower segments.
    [InlineData(347, 1.0, false, "All languages", "Korean", "Spanish", "Japanese")]
    // Smaller text is measured smaller.
    [InlineData(329, 0.85, true, "All languages", "Korean", "Spanish")]
    public void SegmentsAreUsedOnlyWhenEveryLabelFitsWhole(double rowWidth, double textScale, bool fits,
        params string[] labels) =>
        Assert.Equal(fits, NativeAdaptiveLayout.SegmentLabelsFit(rowWidth, textScale, labels));

    [Theory]
    [InlineData(0, 1.0)]
    [InlineData(-1, 1.0)]
    [InlineData(double.NaN, 1.0)]
    public void ARowWithoutAWidthNeverFits(double rowWidth, double textScale) =>
        Assert.False(NativeAdaptiveLayout.SegmentLabelsFit(rowWidth, textScale, ["Korean"]));

    [Fact]
    public void NoLabelsNeverFit() =>
        Assert.False(NativeAdaptiveLayout.SegmentLabelsFit(347, 1, []));

    [Fact]
    public void AnUnusableTextScaleCountsAsTheDefault() =>
        Assert.Equal(NativeAdaptiveLayout.SegmentLabelsFit(347, 1, ["All languages", "Korean", "Spanish"]),
            NativeAdaptiveLayout.SegmentLabelsFit(347, double.NaN, ["All languages", "Korean", "Spanish"]));

    // The Study board: the focus column beside the Activities card from 700 (iOS
    // StudyBoardComponent.SideBySideWidth), stacked below it.
    [Theory]
    [InlineData(699, false)]
    [InlineData(700, true)]
    [InlineData(1280, true)]
    public void TheStudyFocusColumnSitsBesideTheActivitiesFrom700(double width, bool beside) =>
        Assert.Equal(beside, NativeAdaptiveLayout.StudyBoardSideBySide(width));

    // Today's pill goes under the language where the row is narrower than 700 at the text size.
    [Theory]
    [InlineData(411, 1.0, true)]
    [InlineData(800, 1.0, false)]
    [InlineData(800, 1.3, true)]
    [InlineData(1280, 1.5, false)]
    public void TodaysPillGoesUnderTheLanguageOnANarrowRow(double width, double textScale, bool stacked) =>
        Assert.Equal(stacked, NativeAdaptiveLayout.StudyHeaderStacked(width, textScale));

    // Tiles per row, as iOS StudyBoardComponent.Columns: five beside the focus column on a
    // wide window, four on an opened Duo on its side, fewer on a phone and at large text.
    [Theory]
    [InlineData(411, 1.0, 2)]
    [InlineData(360, 1.0, 2)]
    [InlineData(411, 2.0, 1)]
    [InlineData(1280, 1.0, 5)]
    [InlineData(867, 1.0, 4)]
    [InlineData(756, 1.0, 3)]
    [InlineData(1280, 1.5, 5)]
    [InlineData(1280, 2.0, 5)]
    [InlineData(756, 3.1, 1)]
    [InlineData(600, 0.85, 4)]
    public void StudyTilesTakeTheirColumnsFromTheWidthAndTheTextSize(double width, double textScale, int columns) =>
        Assert.Equal(columns, NativeAdaptiveLayout.StudyTileColumns(width, textScale));

    [Theory]
    [InlineData(358, 1.0, 2, false)]
    [InlineData(248, 1.0, 2, true)]
    [InlineData(358, 1.35, 2, true)]
    [InlineData(358, 1.65, 1, false)]
    [InlineData(248, 1.35, 1, false)]
    [InlineData(358, 3.1, 1, true)]
    public void QuickAdd_TakesItsColumnsFromTheListsWidthAndTheTextSize(double width, double textScale, int columns, bool wraps)
    {
        Assert.Equal(columns, NativeAdaptiveLayout.QuickAddColumns(width, textScale));
        Assert.Equal(wraps, NativeAdaptiveLayout.QuickAddLabelsWrap(width, textScale));
    }

    [Theory]
    // Phones upright, and a small tablet or an unfolded foldable narrower than two columns need.
    [InlineData(412, 915, 1, NativeActivityLayout.Column)]
    [InlineData(699, 951, 1, NativeActivityLayout.Column)]
    [InlineData(700, 951, 1, NativeActivityLayout.SideBySide)]
    [InlineData(1280, 800, 1, NativeActivityLayout.SideBySide)]
    [InlineData(915, 412, 1, NativeActivityLayout.SideBySide)]
    // Half a window no longer holds a word at a very large text size.
    [InlineData(1280, 800, 1.6, NativeActivityLayout.SideBySide)]
    [InlineData(1280, 800, 1.7, NativeActivityLayout.Column)]
    [InlineData(1280, 800, 0, NativeActivityLayout.SideBySide)]
    public void ActivityLayout_FollowsWidthAndTextSize(double width, double height, double scale, NativeActivityLayout expected) =>
        Assert.Equal(expected, NativeAdaptiveLayout.ActivityLayout(new(width, height, Math.Min(width, height)), scale));

    [Theory]
    [InlineData(NativeHingeOrientation.Vertical)]
    [InlineData(NativeHingeOrientation.Horizontal)]
    public void ActivityLayout_PartlyFolded_IsTwoEqualHalvesAtTheHinge(NativeHingeOrientation hinge)
    {
        var bounds = hinge == NativeHingeOrientation.Vertical
            ? new NativeWindowRect(330, 0, 330, 900) : new NativeWindowRect(0, 450, 660, 450);
        // Narrower than two columns need, and at any text size: nothing may sit on the hinge.
        var folded = new NativeWindowPosture(660, 900, 660, NativeFoldState.HalfOpen, hinge, bounds);
        Assert.Equal(NativeActivityLayout.Halves, NativeAdaptiveLayout.ActivityLayout(folded, 1));
        Assert.Equal(NativeActivityLayout.Halves, NativeAdaptiveLayout.ActivityLayout(folded, 2));
        var length = hinge == NativeHingeOrientation.Vertical ? 660 : 900;
        var split = NativeAdaptiveLayout.HalfSplit(folded, 0, length)!.Value;
        Assert.Equal(split.FirstDp, length - split.FirstDp - split.GapDp);
        Assert.Equal(NativeActivityLayout.Column,
            NativeAdaptiveLayout.ActivityLayout(folded with { Fold = NativeFoldState.Flat }, 1));
    }

    [Fact]
    public void Activity_TypesInTheHalfThatStandsUp_OnATabletopOnly()
    {
        var tabletop = new NativeWindowPosture(660, 900, 660, NativeFoldState.HalfOpen, NativeHingeOrientation.Horizontal, new(0, 450, 660, 450));
        Assert.True(NativeAdaptiveLayout.ActivityTypesAboveHinge(tabletop, types: true));
        Assert.False(NativeAdaptiveLayout.ActivityTypesAboveHinge(tabletop, types: false));
        Assert.False(NativeAdaptiveLayout.ActivityTypesAboveHinge(tabletop with { Hinge = NativeHingeOrientation.Vertical }, types: true));
        Assert.False(NativeAdaptiveLayout.ActivityTypesAboveHinge(tabletop with { Fold = NativeFoldState.Flat }, types: true));
    }

    [Fact]
    public void Activity_OnAPhoneOnItsSide_TheFieldComesBeforeTheBar()
    {
        Assert.True(NativeAdaptiveLayout.ActivityIsShort(411, 1));
        Assert.False(NativeAdaptiveLayout.ActivityIsShort(640, 1));
        Assert.True(NativeAdaptiveLayout.ActivityHidesBar(200, types: true));
        Assert.False(NativeAdaptiveLayout.ActivityHidesBar(200, types: false));
        // The keyboard down again, or a small phone upright with it up.
        Assert.False(NativeAdaptiveLayout.ActivityHidesBar(363, types: true));
        Assert.False(NativeAdaptiveLayout.ActivityHidesBar(320, types: true));
    }

    [Fact]
    public void Todays_mountain_takes_only_what_the_cards_leave_and_stands_at_the_bottom()
    {
        // The open Duo: a page of 590, the header and the cards take 430 of it.
        Assert.Equal((300, 144), NativeAdaptiveLayout.StudyMountainUnderCards(300, 590, 430));
        // Never higher than a mountain so wide can be.
        Assert.Equal(300 * 0.866, NativeAdaptiveLayout.StudyMountainUnderCards(300, 1200, 430)!.Value.Height, 3);
        Assert.NotNull(NativeAdaptiveLayout.StudyMountainUnderCards(300, 506, 430));
        Assert.Null(NativeAdaptiveLayout.StudyMountainUnderCards(300, 505, 430));
        Assert.Null(NativeAdaptiveLayout.StudyMountainUnderCards(300, 400, 430));
        Assert.Null(NativeAdaptiveLayout.StudyMountainUnderCards(300, double.NaN, 430));
    }

    [Fact]
    public void Todays_mountain_stands_beside_a_phones_header_and_gives_way_to_large_text()
    {
        var (width, height) = NativeAdaptiveLayout.StudyMountainBesideHeader(361, 190, 70, 1)!.Value;
        Assert.Equal(70, height);
        Assert.InRange(width, 113, 361 - 190 - 16);
        Assert.NotNull(NativeAdaptiveLayout.StudyMountainBesideHeader(361, 190, 70, 1.3));
        Assert.Null(NativeAdaptiveLayout.StudyMountainBesideHeader(361, 190, 90, 1.31));
        Assert.Null(NativeAdaptiveLayout.StudyMountainBesideHeader(361, 290, 70, 1));
        Assert.Null(NativeAdaptiveLayout.StudyMountainBesideHeader(361, 190, 59, 1));
    }
}
