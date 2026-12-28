using SentenceStudio.Shared.Services;

namespace SentenceStudio.Native.Tests;

/// <summary>The shared section and loop rules every Shadowing client uses.</summary>
public sealed class ShadowingSectionRulesTests
{
    [Fact]
    public void Begin_PutsAAtThePlayheadAndBAtTheEndOrAAtTheStartNearTheEnd()
    {
        Assert.Equal((0.25, 1.0), ShadowingSectionRules.Begin(0.25, 4));
        // 0.2 s before the end of a 4 s clip is within 0.3 s of it.
        Assert.Equal((0.0, 1.0), ShadowingSectionRules.Begin(0.95, 4));
    }

    [Fact]
    public void Markers_NeverCrossOrComeCloserThanTheMinimum()
    {
        // 0.3 s of a 3 s clip is 0.1.
        Assert.Equal(0.4, ShadowingSectionRules.ClampStart(0.45, 0.5, 3), 6);
        Assert.Equal(0.6, ShadowingSectionRules.ClampEnd(0.55, 0.5, 3), 6);
        Assert.Equal(0, ShadowingSectionRules.ClampStart(-1, 0.5, 3));
        Assert.Equal(1, ShadowingSectionRules.ClampEnd(2, 0.5, 3));
    }

    [Theory]
    [InlineData(0.1, ShadowingWaveformTapKind.MoveStart)]
    [InlineData(0.5, ShadowingWaveformTapKind.Seek)]
    [InlineData(0.9, ShadowingWaveformTapKind.MoveEnd)]
    public void Tap_InsideSeeksAndOutsideMovesTheNearerMarker(double fraction, ShadowingWaveformTapKind kind) =>
        Assert.Equal(kind, ShadowingSectionRules.Tap(fraction, 0.3, 0.7).Kind);

    [Fact]
    public void PlayFrom_StartsAtAOutsideTheSectionOrAtItsEnd()
    {
        Assert.Equal(0.3, ShadowingSectionRules.PlayFrom(0.1, 0.3, 0.7, 4));
        Assert.Equal(0.5, ShadowingSectionRules.PlayFrom(0.5, 0.3, 0.7, 4));
        Assert.Equal(0.3, ShadowingSectionRules.PlayFrom(0.7, 0.3, 0.7, 4));
        Assert.Equal(0.3, ShadowingSectionRules.PlayFrom(0.9, 0.3, 0.7, 4));
    }

    [Fact]
    public void NextPause_CyclesThroughTheSteps()
    {
        Assert.Equal(1.5, ShadowingSectionRules.NextPause(1));
        Assert.Equal(0, ShadowingSectionRules.NextPause(2));
        Assert.Equal(0.5, ShadowingSectionRules.NextPause(0));
    }

    [Fact]
    public void ClipsShorterThanTheSectionMinimum_AllowOnlyLoop()
    {
        Assert.False(ShadowingSectionRules.AllowsSection(0.5));
        Assert.True(ShadowingSectionRules.AllowsSection(0.6));
    }

    [Fact]
    public void PlayedBars_WithoutASectionFollowTheSourceRule()
    {
        for (var bar = 0; bar < NativeShadowingWaveform.BarCount; bar++)
            foreach (var position in new[] { 0, 0.25, 0.5, 1 })
                Assert.Equal(NativeShadowingWaveform.IsPlayed(bar, position),
                    ShadowingSectionRules.IsBarPlayed(bar, NativeShadowingWaveform.BarCount, 0, position));
        // With a section, bars before A are not played.
        Assert.False(ShadowingSectionRules.IsBarPlayed(10, 80, 0.5, 0.75));
        Assert.True(ShadowingSectionRules.IsBarPlayed(45, 80, 0.5, 0.75));
    }

    [Fact]
    public void NormalizeBars_ScalesToTheLoudestAndRefusesSilence()
    {
        Assert.Equal([1f, 0.5f, 0f], ShadowingSectionRules.NormalizeBars([0.4f, 0.2f, 0f]));
        Assert.Null(ShadowingSectionRules.NormalizeBars([0f, 0f]));
    }

    // "인터넷에는 나쁜 말을 하는 사람들이 참 많아요." spoken one character per 100 ms over 2.6 s.
    private const string Sentence = "인터넷에는 나쁜 말을 하는 사람들이 참 많아요.";
    private const double Clip = 2.6;

    private static IReadOnlyList<ShadowingWord> SentenceWords() =>
        ShadowingSectionRules.Words(Sentence, Timed(Sentence), Clip);

    private static (string, double, double)[] Timed(string text) =>
        [.. text.Select((c, i) => (c.ToString(), i * 100.0, (i + 1) * 100.0))];

    private static int Find(IReadOnlyList<ShadowingWord> words, string text) =>
        words.ToList().FindIndex(word => word.Text.StartsWith(text, StringComparison.Ordinal));

    [Fact]
    public void Words_SplitOnSpacesKeepPunctuationAndTakeTheirCharactersTimes()
    {
        var words = SentenceWords();

        Assert.Equal(["인터넷에는", "나쁜", "말을", "하는", "사람들이", "참", "많아요."], words.Select(w => w.Text));
        // "나쁜" is characters 6 and 7: 0.6 s to 0.8 s.
        Assert.Equal(0.6 / Clip, words[1].Start, 6);
        Assert.Equal(0.8 / Clip, words[1].End, 6);
    }

    [Fact]
    public void Words_ALoneMarkJoinsTheNextWord()
    {
        const string text = "”  이런 생각이";
        var words = ShadowingSectionRules.Words(text, Timed(text), 1.3);

        Assert.Equal(["”이런", "생각이"], words.Select(w => w.Text));
        Assert.Equal(0, words[0].Start, 6);
    }

    [Fact]
    public void Words_AreEmptyForAnotherTextsTimingsOrNoTimings()
    {
        Assert.Empty(ShadowingSectionRules.Words(Sentence, Timed("다른 문장입니다."), Clip));
        Assert.Empty(ShadowingSectionRules.Words(Sentence, [], Clip));
        Assert.Empty(ShadowingSectionRules.Words(Sentence, Timed(Sentence), 0));
    }

    [Fact]
    public void Words_ToleratesWhitespaceTheProviderChanged()
    {
        // A trailing space in the sentence that the provider's characters leave out.
        var words = ShadowingSectionRules.Words(Sentence + " ", Timed(Sentence), Clip);

        Assert.Equal(7, words.Count);
        Assert.True(ShadowingSectionRules.TimingsMatch("참 많아요.\n", ["참", " ", "많", "아", "요", "."]));
        Assert.False(ShadowingSectionRules.TimingsMatch("참 많아요.", ["참", " ", "많", "아"]));
    }

    [Fact]
    public void WordSeek_GoesFiftyMillisecondsBeforeTheWord()
    {
        var words = SentenceWords();

        Assert.Equal((0.6 - 0.05) / Clip, ShadowingSectionRules.WordSeek(words[1], Clip), 6);
        Assert.Equal(0, ShadowingSectionRules.WordSeek(words[0], Clip));
    }

    [Fact]
    public void WordSection_SpansBothWordsInEitherOrder()
    {
        var words = SentenceWords();
        var cham = words[Find(words, "참")];
        var many = words[Find(words, "많아요")];
        var haneun = words[Find(words, "하는")];

        // "참" then "많아요" selects "참 많아요".
        var (start, end) = ShadowingSectionRules.WordSection(cham, many, Clip);
        Assert.Equal(cham.Start - 0.05 / Clip, start, 6);
        Assert.Equal(Math.Min(1, many.End + 0.04 / Clip), end, 6);

        // "많아요" then "하는" selects "하는 사람들이 참 많아요".
        (start, end) = ShadowingSectionRules.WordSection(many, haneun, Clip);
        Assert.Equal(haneun.Start - 0.05 / Clip, start, 6);
        var inside = words.Where(w => ShadowingSectionRules.IsWordInSection(w, start, end)).Select(w => w.Text);
        Assert.Equal(["하는", "사람들이", "참", "많아요."], inside);
    }

    [Fact]
    public void WordSection_OfAShortWordKeepsTheMinimumLength()
    {
        var words = SentenceWords();
        var cham = words[Find(words, "참")];

        var (start, end) = ShadowingSectionRules.WordSection(cham, cham, Clip);

        Assert.True((end - start) * Clip >= ShadowingSectionRules.MinimumSeconds - 1e-9);
    }

    [Fact]
    public void Snap_LandsOnAWordEdgeWithinSeventyMillisecondsAndNotFurther()
    {
        var words = SentenceWords();
        var edge = ShadowingSectionRules.WordSeek(words[1], Clip);

        Assert.Equal(edge, ShadowingSectionRules.Snap(edge + 0.06 / Clip, words, start: true, Clip), 9);
        var far = edge + 0.09 / Clip;
        Assert.Equal(far, ShadowingSectionRules.Snap(far, words, start: true, Clip), 9);
        Assert.Equal(0.42, ShadowingSectionRules.Snap(0.42, [], start: false, Clip));
    }

    [Fact]
    public void StepToWord_MovesToTheNextEdgeOrNothingPastTheLast()
    {
        var words = SentenceWords();
        var first = ShadowingSectionRules.WordSeek(words[1], Clip);
        var second = ShadowingSectionRules.WordSeek(words[2], Clip);

        Assert.Equal(second, ShadowingSectionRules.StepToWord(first, words, start: true, later: true, Clip)!.Value, 9);
        Assert.Equal(first, ShadowingSectionRules.StepToWord(second, words, start: true, later: false, Clip)!.Value, 9);
        Assert.Null(ShadowingSectionRules.StepToWord(1, words, start: true, later: true, Clip));
        Assert.Null(ShadowingSectionRules.StepToWord(0.5, [], start: true, later: true, Clip));
    }

    [Fact]
    public void SpokenWord_IsTheWordUnderThePlayheadAndStaysLitUntilTheNextWord()
    {
        var words = SentenceWords();

        Assert.Equal(1, ShadowingSectionRules.SpokenWord(words, 0.65 / Clip));
        // 0.55 s is the space after the first word: it stays the spoken word.
        Assert.Equal(0, ShadowingSectionRules.SpokenWord(words, 0.55 / Clip));
        Assert.Equal(-1, ShadowingSectionRules.SpokenWord(words, 1.0));
    }
}
