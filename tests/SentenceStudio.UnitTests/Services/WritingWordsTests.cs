using FluentAssertions;
using SentenceStudio.Shared.Models;
using SentenceStudio.Shared.Services;

namespace SentenceStudio.UnitTests.Services;

public sealed class WritingWordsTests
{
    private static readonly DateTime Start = new(2030, 3, 10, 6, 0, 0, DateTimeKind.Utc);

    private static VocabularyWord Word(string id, LexicalUnitType type = LexicalUnitType.Word) =>
        new() { Id = id, TargetLanguageTerm = id, NativeLanguageTerm = "means " + id, LexicalUnitType = type };

    private static VocabularyProgress Progress(string id, double hours, int attempts = 1, VerificationStatus state = VerificationStatus.None) =>
        new() { VocabularyWordId = id, TotalAttempts = attempts, LastPracticedAt = Start.AddHours(hours), VerificationState = state };

    private static WritingWords Choose(string[] offered, string[] reviewed, params VocabularyProgress[] progress)
    {
        var all = progress.Select(of => of.VocabularyWordId).Concat(offered).Concat(reviewed).Distinct().Select(id => Word(id)).Append(Word("phrase", LexicalUnitType.Phrase)).ToList();
        return WritingWords.Choose([.. offered.Select(id => Word(id)), Word("phrase", LexicalUnitType.Phrase)], all,
            progress.ToDictionary(of => of.VocabularyWordId), reviewed, Start, LearningMode.LearnerLed);
    }

    [Fact]
    public void DailyReviewComesFirst_ThenTheRestOfToday_ThenEarlierOnes_ThenThePlansNewWords()
    {
        var words = Choose(["new1", "new2"], ["missed", "picked"], Progress("old", -50), Progress("quiz", 2), Progress("missed", -20), Progress("yesterday", -5),
            Progress("known", 1, state: VerificationStatus.Confirmed), Progress("looked-up", 1, attempts: 0));

        words.Words.Select(word => word.Id).Should().Equal("missed", "picked", "quiz", "yesterday", "old", "new1", "new2");
        words.Today.Should().BeEquivalentTo("missed", "picked", "quiz");
        words.From([.. words.Words.Take(3)], null, plan: true).Should().Be(new WritingWordsFrom(null, 3, 0, Plan: true, Today: true));
        words.From([.. words.Words.Skip(3).Take(4)], null, plan: true).Should().Be(new WritingWordsFrom(null, 4, 2, Plan: true));
    }

    [Fact]
    public void WithNothingPracticed_ThePlansWordsStayInTheirOrder() =>
        Choose(["b", "a", "c"], []).Words.Select(word => word.Id).Should().Equal("b", "a", "c");

    [Fact]
    public void ManyPracticedWords_LeaveANewOneItsTurn() =>
        Choose(["new"], [], [.. Enumerable.Range(0, 50).Select(at => Progress($"w{at}", -at - 1))]).Words.Should().HaveCount(WritingWords.MostPracticed + 1)
            .And.Subject.Last().Id.Should().Be("new");
}
