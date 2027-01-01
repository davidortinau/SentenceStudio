using System.Globalization;
using SentenceStudio.Services;
using SentenceStudio.Shared.Models;
using SentenceStudio.Shared.Services;
using Xunit;

namespace SentenceStudio.UnitTests.Services.VocabQuiz;

public sealed class VocabQuizTextTests
{
    private static readonly VocabQuizText English = In("en"), Korean = In("ko");

    private static VocabQuizText In(string culture) => new(key =>
        SentenceStudio.Resources.Strings.AppResources.ResourceManager.GetString(key, CultureInfo.GetCultureInfo(culture))
            ?? throw new InvalidOperationException($"No text {key} in {culture}."));

    private static VocabQuizRoundWord Word(string word, bool missed = false, bool done = false, bool known = false, VocabQuizWrongAnswer? wrong = null) =>
        new(word, word + "!", missed, done, known, wrong);

    [Fact]
    public void ARoundNamesTheMissedWords_AndWhatWasAnswered()
    {
        var said = English.Summary(
        [
            Word("익숙하다"), Word("빌리다", missed: true, wrong: new("빌다", true)),
            Word("날씨", done: true), Word("갈아타다", missed: true, wrong: new("to ride", false)), Word("약속", done: true),
        ], round: 1, comesBack: true);

        Assert.Equal(("Vocabulary Quiz, round 1", "3 of 5 right"), (said.Label, said.Title));
        Assert.Equal("빌리다 and 갈아타다 need another try. They come back in a later round.", said.Body);
        Assert.Equal("If you stop here, they can come back in tomorrow’s Daily Review.", said.Foot);
        Assert.Equal(["You wrote 빌다", "You chose “to ride”"], said.Missed.Select(line => line.Answered));
        Assert.Equal("날씨 and 약속 are done for this quiz.", said.Done);
    }

    [Fact]
    public void WhatIsNotTrueIsLeftOut()
    {
        var perfect = English.Summary([Word("날씨")], 2, comesBack: true);
        Assert.Equal(("1 of 1 right", null, null, null), (perfect.Title, perfect.Body, perfect.Foot, perfect.Done));

        // Saved by an app that does not keep the answer, outside a plan, and leaving the quiz all the same.
        var old = English.Summary([Word("빌리다", missed: true, done: true)], 1, comesBack: false);
        Assert.Equal(("빌리다 needs another try.", null), (old.Body, old.Foot));
        Assert.Null(Assert.Single(old.Missed).Answered);
    }

    [Fact]
    public void AWordMarkedKnownIsNeitherRightNorMissed()
    {
        var said = English.Summary([Word("날씨"), Word("약속", done: true, known: true)], 1, comesBack: false);
        Assert.Equal("1 of 1 right", said.Title);
        Assert.Equal("약속", Assert.Single(said.Known).Word);
        Assert.Null(said.Done);
    }

    [Theory]
    [InlineData(1, "가 needs another try. It comes back in a later round.")]
    [InlineData(3, "가, 나 and 다 need another try. They come back in a later round.")]
    [InlineData(4, "4 words need another try. They come back in a later round.")]
    public void ManyMissedWordsAreCounted(int count, string expected) =>
        Assert.Equal(expected, English.Summary([.. new[] { "가", "나", "다", "라" }.Take(count).Select(word => Word(word, missed: true))], 1, false).Body);

    [Fact]
    public void KoreanSettlesItsParticles() =>
        Assert.StartsWith("빌리다는 한 번 더", Korean.Summary([Word("빌리다", missed: true)], 1, false).Body);

    [Fact]
    public void AWrongChoiceSaysWhatBothAre()
    {
        var meaning = English.Verdict("익숙하다", "to be familiar", asksWord: false, isRight: false, overridden: false, chosen: "어색하다");
        Assert.Equal(("익숙하다 means “to be familiar”", "You chose the meaning of", "어색하다"), (meaning.Title, meaning.Caption, meaning.Detail));
        var word = English.Verdict("빌리다", "to borrow", asksWord: true, isRight: false, overridden: false, chosen: "to pray");
        Assert.Equal(("You chose the word for", "to pray"), (word.Caption, word.Detail));
    }

    [Fact]
    public void AMeaningIsMarkedWhole_AndAWordWhereItDiffers()
    {
        var meaning = VocabQuizText.Compare("to lend", "to borrow", asksWord: false);
        Assert.Equal(("to lend", "to borrow"), (Assert.Single(meaning.Wrote).Text, Assert.Single(meaning.Correct).Text));
        Assert.Equal([false, true, false], VocabQuizText.Compare("빌다", "빌리다", asksWord: true).Correct.Select(cell => cell.Differs));
    }

    [Fact]
    public void EveryQuestionHasItsText_InBothLanguages()
    {
        foreach (var text in new[] { English, Korean })
            foreach (var cue in Enum.GetValues<VocabQuizCue>())
                foreach (var (word, typed) in new[] { (false, false), (false, true), (true, false), (true, true) })
                    Assert.DoesNotContain("{", text.Question(cue, word, typed, "Korean"));
    }

    [Fact]
    public void TheFactsAreInPlainSentences()
    {
        var now = new DateTime(2026, 12, 30, 12, 0, 0, DateTimeKind.Utc);
        var facts = new VocabQuizWordFacts(LearningStatus.Learning, 9, 7, 7f / 9, 2, 0, 2, .4f, now.AddDays(5), 5, 2.5f, false,
            "MultipleChoice", false, "NativeVocabQuiz_ModeBuildingRecognition", 0);
        var said = English.Facts(facts, now);
        // The day is written as the learner's own settings write it.
        Assert.Equal(["7 of 9", "2", "0", now.AddDays(5).ToLocalTime().ToString("M", CultureInfo.CurrentCulture), ""], said.Select(fact => fact.Value));
        Assert.Equal("At 3 you start typing this word", said[1].Note);
        Assert.Equal("A Known word needs at least 2", said[2].Note);
        Assert.Equal("Now", English.Facts(facts with { NextReviewDate = now.AddDays(-1) }, now)[3].Value);
        foreach (var why in new[] { "RecognitionCheck", "KnownConfirmation", "LifetimeStreak", "Mastery", "FocusRecognition" })
            Assert.All(Korean.Facts(facts with { WhyModeKey = "NativeVocabQuiz_Mode" + why }, now), fact => Assert.DoesNotContain("{", fact.Note ?? string.Empty));
        Assert.Contains("Ease factor 2.5", English.Schedule(facts));
    }

    [Fact]
    public void ASentenceShowsWhetherItCounts()
    {
        var grade = new VocabQuizSentenceGrade("이 길이 익숙해요", true, "길 is what is familiar.", 96.4, 90, "", "", "이 길은 이제 익숙해요", "")
        {
            TargetUsedForm = "익숙해요", HasVerifiedTargetUse = true, CorrectedSentence = "이 길이 익숙해요",
        };
        var said = English.Sentence(grade, "익숙하다");
        Assert.Equal((true, "익숙해요 is right", "Accuracy 96%, fluency 90%"), (said.IsRight, said.Title, said.Scores));
        Assert.Equal("이 길은 이제 익숙해요", said.Correction.AnotherWay);
        Assert.Equal("You used 시장 well", English.Sentence(grade with { Sentence = "엄마가 시장를 갔어요", CorrectedSentence = "엄마가 시장에 갔어요", TargetUsedForm = "시장를" }, "시장").Title);
        Assert.Null(English.Sentence(grade with { GradeUnavailable = true }, "익숙하다").IsRight);
        Assert.Equal("익숙하다 wasn't recognized in your sentence", English.Sentence(grade with { UsageCorrect = false, HasVerifiedTargetUse = false }, "익숙하다").Title);
    }
}
