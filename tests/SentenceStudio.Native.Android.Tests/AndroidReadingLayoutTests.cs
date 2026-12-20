using SentenceStudio.Shared.Reading;
using System.Collections.Immutable;

namespace SentenceStudio.Native.Android.Tests;

/// <summary>
/// The Android Reading redesign's platform-free rules (AndroidReadingLayout): where the word
/// panel goes, which row follows the audio, the word chunks and the folding player.
/// </summary>
public sealed class AndroidReadingLayoutTests
{
    // iOS ReadingComponent: 700 points wide, and on a phone 500 points high as well.
    [Theory]
    [InlineData(411, 914, 411, false)]   // phone upright
    [InlineData(914, 411, 411, false)]   // phone on its side: too short
    [InlineData(699, 1000, 700, false)]  // tablet just under the width
    [InlineData(700, 1000, 700, true)]   // tablet at the width
    [InlineData(1280, 800, 800, true)]   // tablet on its side
    [InlineData(700, 500, 400, true)]    // phone wide and tall enough (unfolded)
    [InlineData(700, 499, 400, false)]
    [InlineData(700, 400, 600, true)]    // tablet: no height rule
    public void TheWordPanelIsBesideTheTextAtTheIosWidthAndPhoneHeight(int width, int height,
        int smallestWidth, bool beside) =>
        Assert.Equal(beside, AndroidReadingLayout.IsSideBySide(width, height, smallestWidth));

    [Theory]
    [InlineData(700, 280)]
    [InlineData(1280, 340)]
    public void ThePanelTakesWhatTheTextLeavesWithinItsLimits(int width, int panel) =>
        Assert.Equal(panel, AndroidReadingLayout.PanelWidthDp(width));

    [Fact]
    public void TheListIsTheHeaderTheNoticeThenOneRowPerBlock()
    {
        var state = Script();
        var rows = AndroidReadingLayout.Rows(state, hasNotice: true);
        Assert.Equal([AndroidReadingLayout.RowKind.Header, AndroidReadingLayout.RowKind.Notice,
            AndroidReadingLayout.RowKind.Block, AndroidReadingLayout.RowKind.Block, AndroidReadingLayout.RowKind.Block],
            rows.Select(row => row.Kind));
        Assert.Equal(["Header", "Notice", "0", "1", "2"], rows.Select(row => row.Key));
        Assert.Equal(4, AndroidReadingLayout.Rows(state, hasNotice: false).Length);
    }

    [Fact]
    public void TheFollowedRowIsTheBlockOfTheCurrentLine()
    {
        var rows = AndroidReadingLayout.Rows(Script(), hasNotice: false);
        Assert.Equal(-1, AndroidReadingLayout.FollowedRow(Script(), rows));
        // Unit 1 is the second speaker's line, block 2, after the header and the section.
        Assert.Equal(3, AndroidReadingLayout.FollowedRow(Script() with { CurrentUnitIndex = 1 }, rows));
        Assert.Equal(2, AndroidReadingLayout.FollowedRow(Script() with { CurrentUnitIndex = 0 },
            AndroidReadingLayout.Rows(Script(), hasNotice: false)));
        Assert.Equal(-1, AndroidReadingLayout.FollowedRow(Script() with { CurrentUnitIndex = 9 }, rows));
    }

    [Fact]
    public void AChosenWordFindsTheRowOfItsBlock()
    {
        var state = Script();
        var rows = AndroidReadingLayout.Rows(state, hasNotice: true);
        Assert.Equal(4, AndroidReadingLayout.RowOfToken(state, rows, 21));
        Assert.Equal(-1, AndroidReadingLayout.RowOfToken(state, rows, -1));
        Assert.Equal(-1, AndroidReadingLayout.RowOfToken(state, rows, 999));
    }

    [Theory]
    // Scrolling on by hand folds it; scrolling back unfolds it.
    [InlineData(false, true, false, true, false, true)]
    [InlineData(true, true, false, false, false, false)]
    // The scroll that follows the audio changes nothing.
    [InlineData(false, true, true, true, false, false)]
    [InlineData(true, true, true, false, false, true)]
    // At rest it stays as it was; at the top it is whole.
    [InlineData(true, false, false, true, false, true)]
    [InlineData(true, false, false, true, true, false)]
    [InlineData(true, true, false, true, true, false)]
    public void ThePlayerFoldsOnlyWhileTheLearnerScrollsOn(bool collapsed, bool scrolling, bool following,
        bool forward, bool atTop, bool expected) =>
        Assert.Equal(expected, AndroidReadingLayout.PlayerCollapsed(collapsed, scrolling, following, forward, atTop));

    [Fact]
    public void AWordCarriesItsPunctuationAndAnOpeningQuoteLeadsTheNextWord()
    {
        var state = Script();
        var chunks = AndroidReadingLayout.Chunks(state, state.Blocks[1]);
        // The speaker's name is the block's label, never a chunk.
        Assert.Equal(["안녕하세요,", "“민수”", "씨."], chunks.Select(chunk => chunk.Text));
        Assert.All(chunks, chunk => Assert.NotNull(chunk.Word));
        Assert.Equal([true, true, true], chunks.Select(chunk => chunk.Space));
        Assert.Equal(11, chunks[0].Word!.Id);
    }

    [Fact]
    public void ASectionHasNoChunks() =>
        Assert.Empty(AndroidReadingLayout.Chunks(Script(), Script().Blocks[0]));

    [Fact]
    public void TheSubtitleNamesTheKindTheScenesWhenWideTheLinesAndTheLearnersWords()
    {
        var state = Script() with { ResourceKind = "Story", VocabularyWordCount = 1 };
        static string Localize(string key) => key switch
        {
            NativeReadingText.SceneCountOne => "1 scene",
            NativeReadingText.LineCount => "{0} lines",
            NativeReadingText.YourWordCountOne => "1 of your words",
            _ => key,
        };
        Assert.Equal("Story · 1 scene · 2 lines · 1 of your words", AndroidReadingLayout.Subtitle(state, true, Localize));
        Assert.Equal("Story · 2 lines · 1 of your words", AndroidReadingLayout.Subtitle(state, false, Localize));
    }

    [Fact]
    public void TheSpeakersColumnFitsTheLongestNameWithinItsLimits()
    {
        Assert.Equal(48, AndroidReadingLayout.SpeakerColumnDp(Script(), 1f));
        var longName = Script() with
        {
            Blocks = [Script().Blocks[1] with { Label = "가나다라마바사아자차" }],
        };
        Assert.Equal(104, AndroidReadingLayout.SpeakerColumnDp(longName, 1f));
        Assert.Equal(208, AndroidReadingLayout.SpeakerColumnDp(longName, 2f));
    }

    [Fact]
    public void TheSpeedHasALabelAndAStableTag()
    {
        Assert.Equal("native.reading.speed.0.75", AndroidReadingLayout.SpeedTag(0.75f));
        Assert.Equal("native.reading.speed.1.0", AndroidReadingLayout.SpeedTag(1.0f));
    }

    /// <summary>"## 카페" then two speakers' lines: section 0, dialogue 1 (unit 0), dialogue 2 (unit 1).</summary>
    private static NativeReadingState Script()
    {
        static NativeReadingToken Word(int id, int sentence, string text) =>
            new(id, sentence, text, IsWord: true, IsVocabulary: false, IsFocusVocabulary: false, VocabularyWordId: null);
        static NativeReadingToken Plain(int id, int sentence, string text, bool marker = false) =>
            new(id, sentence, text, IsWord: false, IsVocabulary: false, IsFocusVocabulary: false,
                VocabularyWordId: null, IsMarker: marker);
        ImmutableArray<NativeReadingSentence> sentences =
        [
            new(0, "안녕하세요, “민수” 씨.",
            [
                Plain(9, 0, "## 카페\n", marker: true), Plain(10, 0, "지영: ", marker: true),
                Word(11, 0, "안녕하세요"), Plain(12, 0, ", “"), Word(13, 0, "민수"), Plain(14, 0, "” "),
                Word(15, 0, "씨"), Plain(16, 0, "."),
            ], BlockIndex: 1, UnitIndex: 0),
            new(1, "네, 안녕하세요.",
            [
                Plain(19, 1, "민수: ", marker: true), Word(20, 1, "네"), Plain(22, 1, ", "),
                Word(21, 1, "안녕하세요"), Plain(23, 1, "."),
            ], BlockIndex: 2, UnitIndex: 1),
        ];
        return new NativeReadingState(NativePhase.Ready,
            Sentences: sentences,
            Blocks:
            [
                new(0, ReadingBlockKind.Section, "카페", 0, 0, 0, 0, IsQuote: false),
                new(1, ReadingBlockKind.Dialogue, "지영", 0, 1, 0, 1, IsQuote: false),
                new(2, ReadingBlockKind.Dialogue, "민수", 1, 1, 1, 1, IsQuote: false),
            ],
            UnitCount: 2);
    }
}
