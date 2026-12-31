using SentenceStudio.Shared.Models;
using SentenceStudio.Shared.Services;
using Xunit;

namespace SentenceStudio.UnitTests.Services.VocabQuiz;

public sealed class VocabQuizRoundTests
{
    private static VocabularyQuizItem Item(string id, bool correct = false) => new()
    {
        Word = new() { Id = id, TargetLanguageTerm = id, NativeLanguageTerm = id }, LearningMode = LearningMode.LearnerLed, WasCorrectThisSession = correct,
    };

    [Fact]
    public void TheFirstWrongAnswerIsKept_UntilTheNextRoundOrIWasCorrect()
    {
        var word = Item("빌리다", correct: true);
        VocabQuizRound.Miss(word, " 빌다 ", typed: true);
        VocabQuizRound.Miss(word, "비리다", typed: true);
        Assert.Equal(new VocabQuizWrongAnswer("빌다", true), word.WrongAnswer);
        // Right in an earlier round, missed in this one.
        Assert.True(VocabQuizRound.Missed(word));

        word.ApplyOverrideAsCorrect("Text");
        Assert.False(VocabQuizRound.Missed(word));

        VocabQuizRound.Miss(word, "빌다", typed: true);
        VocabQuizRound.Begin([word]);
        Assert.Null(word.WrongAnswer);
    }

    [Theory]
    [InlineData("MultipleChoice", false, true)]
    [InlineData("MultipleChoice", true, false)]
    [InlineData("Text", false, false)]
    [InlineData("Text", true, false)]
    public void OnlyAWrongChoiceWaitsForNext(string mode, bool correct, bool waits) =>
        Assert.Equal(waits, VocabQuizRound.WaitsForNext(mode, correct));

    [Fact]
    public void EveryQuestionHasAMark_AlsoWhenAWordHasLeftTheRound()
    {
        var (right, wrong, here, after) = (Item("a", correct: true), Item("b"), Item("c"), Item("d"));
        VocabularyQuizItem[] started = [right, wrong, here, after];
        // The first one was mastered and is not in the round any more.
        Assert.Equal([VocabQuizMark.Right, VocabQuizMark.Wrong, VocabQuizMark.Current, VocabQuizMark.Ahead], VocabQuizRound.Marks(started, [here, after], answered: false).AsEnumerable());
        here.WasCorrectThisSession = true;
        Assert.Equal([VocabQuizMark.Right, VocabQuizMark.Wrong, VocabQuizMark.Right, VocabQuizMark.Ahead], VocabQuizRound.Marks(started, [here, after], answered: true).AsEnumerable());
    }
}
